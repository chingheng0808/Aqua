"""Fish Studio HTTP 服務（僅監聽本機）。uvicorn fishstudio.service:main --factory"""
from __future__ import annotations

import os
import secrets
from contextlib import asynccontextmanager

import hashlib
import json
import re
import shutil
import threading
from pathlib import Path

from fastapi import Depends, FastAPI, File, Form, Header, HTTPException, UploadFile
from fastapi.responses import FileResponse
from pydantic import BaseModel, ValidationError

from . import __version__
from .build import BuildError, find_blender
from .config import Settings, load_settings
from .jobs import JobRecord, JobStore, Runner, Step
from .ledger import Ledger
from .prepare import REQUEST_FILE, CreateRequest, create_draft
from .species import sha256_file
from .steps import default_steps


RESTART_EXIT_CODE = 75  # Start Fish Studio.command 看到這個結束碼會自動重新啟動
PACKAGE_DIR = Path(__file__).resolve().parent


def code_fingerprint() -> str:
    """服務程式與設定檔的雜湊；與啟動時不同代表磁碟上的程式已更新，需要重新啟動才會生效。"""
    digest = hashlib.sha256()
    files = sorted(PACKAGE_DIR.rglob("*.py")) + [PACKAGE_DIR.parent / "config" / "service.json"]
    for path in files:
        if path.is_file():
            digest.update(path.relative_to(PACKAGE_DIR.parent).as_posix().encode())
            digest.update(path.read_bytes())
    return digest.hexdigest()


class JobRequest(BaseModel):
    folder: str


class ConfirmRequest(BaseModel):
    # 省略時採用 AI 推定的學名；填寫時以玩家輸入為準。
    scientificName: str | None = None


SCIENTIFIC_NAME = re.compile(r"^[A-Z][a-z]+(?: [a-z][a-z.\-]*){0,3}(?: (?:sp|cf|aff|var)\.? ?[A-Za-z0-9\-']*)?$")


def error(status: int, code: str, message: str) -> HTTPException:
    return HTTPException(status_code=status, detail={"code": code, "message": message})


def create_app(settings: Settings, steps: list[Step] | None = None, services: dict | None = None, start_runner: bool = True,
               exit_process=None) -> FastAPI:
    ledger = Ledger(settings.data_dir / "ledger.jsonl", settings.cost_cap_usd, settings.daily_budget_usd)
    store = JobStore(settings.data_dir / "jobs")
    services = {"settings": settings, **(services or {})}
    runner = Runner(store, ledger, steps if steps is not None else default_steps(), settings.my_fish_root, services)

    @asynccontextmanager
    async def lifespan(_app: FastAPI):
        if start_runner:
            runner.start()
        yield
        if start_runner:
            runner.stop()

    app = FastAPI(title="MyAqua Fish Studio", version=__version__, lifespan=lifespan)
    app.state.settings, app.state.ledger, app.state.store, app.state.runner = settings, ledger, store, runner
    started_fingerprint = code_fingerprint()

    def authorize(authorization: str | None = Header(default=None)) -> None:
        token = (authorization or "").removeprefix("Bearer ").strip()
        if not token or not any(secrets.compare_digest(token, t) for t in settings.devTokens):
            raise error(401, "UNAUTHORIZED", "權杖無效")

    def public(job: JobRecord) -> dict:
        data = job.model_dump()
        data["costTwd"] = round(job.costUsd * settings.usdToTwd, 2)
        data["costCapTwd"] = settings.costCapTwd
        return data

    @app.get("/healthz")
    def healthz() -> dict:
        try:
            blender = find_blender()
        except BuildError:
            blender = None
        return {"ok": blender is not None and bool(os.environ.get("GEMINI_API_KEY")),
                "serviceVersion": __version__, "blender": blender is not None,
                "geminiKey": bool(os.environ.get("GEMINI_API_KEY")), "models": settings.models.model_dump(),
                "pricesCheckedAt": settings.pricesCheckedAt, "costCapTwd": settings.costCapTwd,
                "todaySpentTwd": round(ledger.day_spent() * settings.usdToTwd, 2), "dailyBudgetTwd": settings.dailyBudgetTwd,
                "myFishRoot": settings.my_fish_root.is_dir(), "stale": code_fingerprint() != started_fingerprint}

    @app.post("/v1/restart", status_code=202, dependencies=[Depends(authorize)])
    def restart() -> dict:
        """結束服務並由啟動器重新啟動（載入更新後的程式）；有進行中的工作時拒絕，避免中斷付費步驟。"""
        if any(job.status in ("queued", "running") for job in store.all()):
            raise error(409, "JOB_ACTIVE", "有生成工作進行中，完成後再重新啟動")
        exit_fn = exit_process or (lambda: os._exit(RESTART_EXIT_CODE))
        threading.Timer(0.5, exit_fn).start()  # 先回應，再結束
        return {"restarting": True}

    @app.post("/v1/jobs", status_code=202, dependencies=[Depends(authorize)])
    def create_job(request: JobRequest) -> dict:
        name = request.folder.strip()
        if not name or "/" in name or "\\" in name or name.startswith("."):
            raise error(400, "INVALID_FOLDER", "資料夾名稱不合法")
        if not (settings.my_fish_root / name).is_dir():
            raise error(404, "FOLDER_NOT_FOUND", f"找不到魚種資料夾「{name}」")
        try:
            return public(runner.submit(name))
        except ValueError as exc:
            raise error(409, "JOB_ACTIVE", str(exc)) from None

    @app.get("/v1/jobs", dependencies=[Depends(authorize)])
    def list_jobs(folder: str | None = None) -> list[dict]:
        return [public(j) for j in store.all() if folder is None or j.folder == folder]

    @app.get("/v1/jobs/{job_id}", dependencies=[Depends(authorize)])
    def get_job(job_id: str) -> dict:
        try:
            return public(store.get(job_id))
        except KeyError:
            raise error(404, "JOB_NOT_FOUND", "找不到工作") from None

    @app.post("/v1/jobs/{job_id}/resume", status_code=202, dependencies=[Depends(authorize)])
    def resume_job(job_id: str) -> dict:
        try:
            return public(runner.resume(job_id))
        except KeyError:
            raise error(404, "JOB_NOT_FOUND", "找不到工作") from None
        except ValueError as exc:
            raise error(409, "JOB_NOT_RESUMABLE", str(exc)) from None

    def job_or_404(job_id: str):
        try:
            return store.get(job_id)
        except KeyError:
            raise error(404, "JOB_NOT_FOUND", "找不到工作") from None

    def draft_folder(folder: str):
        """App 建立、尚未產生可匯入模型的資料夾（有 work/request.json、沒有 model/manifest.json）；手動樣本與完成的模型不算。"""
        path = settings.my_fish_root / folder
        if "/" in folder or folder.startswith(".") or not path.is_dir():
            return None
        if not (path / "work" / REQUEST_FILE).is_file() or (path / "model" / "manifest.json").exists():
            return None
        return path

    @app.post("/v1/jobs/{job_id}/confirm", status_code=202, dependencies=[Depends(authorize)])
    def confirm_job(job_id: str, request: ConfirmRequest) -> dict:
        """確認 AI 推定的學名（或改填學名）後繼續；只適用於 App 建立、尚未整理成 species.md 的「只輸入魚名」草稿。"""
        job = job_or_404(job_id)
        if job.status not in ("needs_confirmation", "failed", "interrupted", "over_budget"):
            raise error(409, "JOB_NOT_CONFIRMABLE", "這個工作不需要確認學名")
        folder = draft_folder(job.folder)
        if folder is None or (folder / "species.md").exists():
            raise error(409, "JOB_NOT_CONFIRMABLE", "這隻魚的資料已整理完成，無法再改學名")
        draft = CreateRequest.model_validate_json((folder / "work" / REQUEST_FILE).read_text(encoding="utf-8"))
        if draft.mode != "search":
            raise error(409, "JOB_NOT_CONFIRMABLE", "只有「只輸入魚名」的工作可以改學名")
        typed = (request.scientificName or "").strip()
        if typed:
            typed = " ".join(typed.split())
            if not SCIENTIFIC_NAME.match(typed):
                raise error(400, "INVALID_SCIENTIFIC_NAME", "學名格式不正確，例如 Oryzias woworae")
            name, source = typed, "user"
        elif job.confirmation and job.confirmation.get("scientificName"):
            name, source = job.confirmation["scientificName"], "ai"
        else:
            raise error(400, "INVALID_SCIENTIFIC_NAME", "請填寫學名")
        draft = draft.model_copy(update={"scientificName": name, "scientificSource": source})
        (folder / "work" / REQUEST_FILE).write_text(draft.model_dump_json(indent=2), encoding="utf-8")
        candidate = folder / "work" / "candidate.jpg"
        if candidate.exists():
            candidate.unlink()
        try:
            return public(runner.resume(job.id, allow_confirmation=True))
        except ValueError as exc:
            raise error(409, "JOB_NOT_RESUMABLE", str(exc)) from None

    @app.get("/v1/jobs/{job_id}/candidate", dependencies=[Depends(authorize)])
    def candidate_image(job_id: str):
        job = job_or_404(job_id)
        path = settings.my_fish_root / job.folder / "work" / "candidate.jpg"
        if job.status != "needs_confirmation" or not path.is_file():
            raise error(404, "NO_CANDIDATE", "沒有待確認的照片")
        return FileResponse(path, media_type="image/jpeg")

    @app.delete("/v1/jobs/{job_id}", dependencies=[Depends(authorize)])
    def delete_job(job_id: str) -> dict:
        """刪除工作紀錄；若是 App 建立且尚未產生模型的草稿，連同資料夾一起移除（名稱可重新使用）。"""
        job = job_or_404(job_id)
        if job.status in ("queued", "running"):
            raise error(409, "JOB_ACTIVE", "工作進行中，無法刪除")
        folder = draft_folder(job.folder)
        siblings = [j for j in store.all() if j.folder == job.folder and j.id != job.id]
        if folder is not None and any(j.status in ("queued", "running") for j in siblings):
            folder = None  # 同一隻魚還有進行中的工作：只刪紀錄
        store.delete(job.id)
        if folder is not None:
            for other in siblings:
                store.delete(other.id)
            shutil.rmtree(folder)
        return {"deleted": job.id, "removedFolder": folder is not None, "folder": job.folder}

    MAX_UPLOAD = 12 * 1024 * 1024

    @app.post("/v1/species", status_code=202, dependencies=[Depends(authorize)])
    async def create_species(mode: str = Form(...), nameZh: str = Form(...), description: str = Form(""),
                             scientificName: str | None = Form(None), lengthCm: float | None = Form(None),
                             images: list[UploadFile] = File(default_factory=list)) -> dict:
        """建立魚種並立即排入生成工作（species.md 由工作的 prepare 步驟產生，費用計入同一隻魚）。"""
        try:
            request = CreateRequest(mode=mode, nameZh=nameZh, description=description, scientificName=scientificName or None,
                                    lengthCm=lengthCm)
        except ValidationError as exc:
            raise error(400, "INVALID_REQUEST", exc.errors()[0]["msg"]) from None
        uploads = []
        for upload in images:
            data = await upload.read(MAX_UPLOAD + 1)
            if len(data) > MAX_UPLOAD:
                raise error(413, "PAYLOAD_TOO_LARGE", "單張照片不可超過 12 MB")
            uploads.append(data)
        try:
            folder = create_draft(settings.my_fish_root, request, uploads)
        except FileExistsError as exc:
            raise error(409, "SPECIES_EXISTS", str(exc)) from None
        except ValueError as exc:
            raise error(400, "INVALID_REQUEST", str(exc)) from None
        return public(runner.submit(folder.name))

    def manifest_of(folder: str) -> dict | None:
        path = settings.my_fish_root / folder / "model" / "manifest.json"
        if not path.is_file():
            return None
        try:
            data = json.loads(path.read_text(encoding="utf-8"))
        except json.JSONDecodeError:
            return None
        return data if data.get("status") == "ready" and "fishStudio" in data.get("generator", {}) else None

    @app.get("/v1/packages", dependencies=[Depends(authorize)])
    def list_packages() -> list[dict]:
        result = []
        if not settings.my_fish_root.is_dir():
            return result
        for folder in sorted(p.name for p in settings.my_fish_root.iterdir() if p.is_dir() and not p.name.startswith(".")):
            manifest = manifest_of(folder)
            if manifest:
                result.append({"folder": folder, **{k: manifest[k] for k in ("id", "productId", "nameZh", "scientificName", "lengthM",
                                                                             "costTwd", "warnings", "createdAt", "previews", "packageVersion")}})
        return result

    @app.get("/v1/packages/{folder}/manifest", dependencies=[Depends(authorize)])
    def get_manifest(folder: str) -> dict:
        manifest = manifest_of(folder) if "/" not in folder and not folder.startswith(".") else None
        if manifest is None:
            raise error(404, "PACKAGE_NOT_FOUND", "找不到可匯入的模型包")
        return manifest

    @app.get("/v1/packages/{folder}/files/{name}", dependencies=[Depends(authorize)])
    def get_file(folder: str, name: str):
        manifest = get_manifest(folder)
        expected = manifest["sha256"].get(name)  # 只提供 manifest 列出的檔案
        if expected is None:
            raise error(404, "FILE_NOT_FOUND", "模型包沒有這個檔案")
        path = settings.my_fish_root / folder / "model" / name
        if sha256_file(path) != expected:
            raise error(409, "PACKAGE_CHANGED", "模型包檔案與 manifest 不符，請重新生成")
        return FileResponse(path)

    return app


def main() -> FastAPI:
    from .gemini import Gemini  # noqa: PLC0415

    settings = load_settings()
    return create_app(settings, services={"settings": settings, "gemini": Gemini(settings)})

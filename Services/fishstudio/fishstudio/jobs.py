"""生成工作：持久化的工作紀錄、單一背景執行緒依序執行步驟。

每個步驟必須可重入：輸出已存在就跳過（不重複付費）。服務重啟時執行中的工作標為 interrupted，可明確續跑。
同一魚種資料夾同時只允許一個進行中的工作。
"""
from __future__ import annotations

import os
import queue
import threading
import traceback
import uuid
from dataclasses import dataclass, field
from datetime import datetime
from pathlib import Path
from typing import Callable, Literal

from pydantic import BaseModel, Field

from .ledger import TAIPEI, Ledger, OverBudget

Status = Literal["queued", "running", "ready", "failed", "over_budget", "interrupted", "needs_confirmation"]
ACTIVE = {"queued", "running"}


class JobRecord(BaseModel):
    id: str
    folder: str
    status: Status = "queued"
    step: str | None = None
    completed: list[str] = Field(default_factory=list)
    error: str | None = None
    warnings: list[str] = Field(default_factory=list)
    costUsd: float = 0.0
    budgetKey: str | None = None  # 費用上限的計算單位：同一隻魚（資料夾）的所有工作共用
    confirmation: dict | None = None  # needs_confirmation 時給玩家確認的內容（AI 推定的學名與佐證）
    createdAt: str
    updatedAt: str


class StepFailed(Exception):
    """可預期的失敗（輸入或模型輸出不合格）；訊息會顯示給玩家。"""


class NeedsConfirmation(Exception):
    """需要玩家確認後才能繼續（例如 AI 推定的學名）；在任何付費圖片之前暫停。"""

    def __init__(self, message: str, payload: dict):
        super().__init__(message)
        self.payload = payload


@dataclass
class StepContext:
    job: JobRecord
    folder: Path
    work: Path
    ledger: Ledger
    services: dict = field(default_factory=dict)

    @property
    def budget_key(self) -> str:
        return self.job.budgetKey or self.job.id

    def warn(self, message: str) -> None:
        if message not in self.job.warnings:
            self.job.warnings.append(message)


@dataclass
class Step:
    name: str
    run: Callable[[StepContext], None]


BUDGET_KEY_FILE = ".budget_key"


def fish_budget_key(folder: Path) -> str | None:
    """每隻魚一個費用帳戶：存在 work/.budget_key；刪除資料夾後重新建立就是新的帳戶。"""
    if not folder.is_dir():
        return None
    path = folder / "work" / BUDGET_KEY_FILE
    if path.is_file():
        key = path.read_text(encoding="utf-8").strip()
        if key.isalnum():
            return key
    path.parent.mkdir(parents=True, exist_ok=True)
    key = uuid.uuid4().hex
    path.write_text(key, encoding="utf-8")
    return key


def _now() -> str:
    return datetime.now(TAIPEI).isoformat(timespec="seconds")


class JobStore:
    def __init__(self, directory: Path):
        self.directory = Path(directory)
        self.directory.mkdir(parents=True, exist_ok=True)
        self._lock = threading.Lock()

    def _path(self, job_id: str) -> Path:
        if not job_id.isalnum():
            raise KeyError(job_id)
        return self.directory / f"{job_id}.json"

    def save(self, job: JobRecord) -> None:
        job.updatedAt = _now()
        path = self._path(job.id)
        tmp = path.with_suffix(".tmp")
        with self._lock:
            tmp.write_text(job.model_dump_json(indent=2), encoding="utf-8")
            os.replace(tmp, path)

    def get(self, job_id: str) -> JobRecord:
        path = self._path(job_id)
        if not path.exists():
            raise KeyError(job_id)
        return JobRecord.model_validate_json(path.read_text(encoding="utf-8"))

    def all(self) -> list[JobRecord]:
        jobs = [JobRecord.model_validate_json(p.read_text(encoding="utf-8")) for p in self.directory.glob("*.json")]
        return sorted(jobs, key=lambda j: j.createdAt)

    def delete(self, job_id: str) -> None:
        path = self._path(job_id)
        with self._lock:
            if path.exists():
                path.unlink()

    def create(self, folder: str) -> JobRecord:
        with self._lock:
            if any(j.folder == folder and j.status in ACTIVE for j in self.all()):
                raise ValueError(f"「{folder}」已有進行中的生成工作")
            now = _now()
            job = JobRecord(id=uuid.uuid4().hex, folder=folder, createdAt=now, updatedAt=now)
        self.save(job)
        return job

    def mark_interrupted(self) -> int:
        count = 0
        for job in self.all():
            if job.status == "running":
                job.status, job.error = "interrupted", "服務在執行中停止；可按續跑從未完成的步驟繼續（已付費的步驟不重做）"
                self.save(job)
                count += 1
        return count


class Runner:
    """單一工作執行緒：Blender 與付費呼叫都不並行，費用與資源較好控管。"""

    def __init__(self, store: JobStore, ledger: Ledger, steps: list[Step], my_fish_root: Path, services: dict | None = None):
        self.store, self.ledger, self.steps, self.root = store, ledger, steps, Path(my_fish_root)
        self.services = services or {}
        self._queue: queue.Queue[str | None] = queue.Queue()
        self._thread: threading.Thread | None = None

    def start(self) -> None:
        self.store.mark_interrupted()
        for job in self.store.all():
            if job.status == "queued":
                self._queue.put(job.id)
        self._thread = threading.Thread(target=self._loop, name="fishstudio-runner", daemon=True)
        self._thread.start()

    def stop(self) -> None:
        self._queue.put(None)
        if self._thread:
            self._thread.join(timeout=5)

    def submit(self, folder: str) -> JobRecord:
        job = self.store.create(folder)
        self._queue.put(job.id)
        return job

    def resume(self, job_id: str, allow_confirmation: bool = False) -> JobRecord:
        job = self.store.get(job_id)
        if job.status in ACTIVE or job.status == "ready":
            raise ValueError("此工作不需要續跑")
        if job.status == "needs_confirmation" and not allow_confirmation:
            raise ValueError("請先確認學名，或改填學名")
        if any(j.folder == job.folder and j.status in ACTIVE for j in self.store.all()):
            raise ValueError(f"「{job.folder}」已有進行中的生成工作")
        job.status, job.error, job.confirmation = "queued", None, None
        self.store.save(job)
        self._queue.put(job.id)
        return job

    def run_job(self, job_id: str) -> JobRecord:
        job = self.store.get(job_id)
        folder = self.root / job.folder
        context = StepContext(job=job, folder=folder, work=folder / "work", ledger=self.ledger, services=self.services)
        job.status = "running"
        job.budgetKey = job.budgetKey or fish_budget_key(folder)
        self.store.save(job)
        try:
            for step in self.steps:
                if step.name in job.completed:
                    continue
                job.step = step.name
                self.store.save(job)
                step.run(context)
                job.completed.append(step.name)
                job.costUsd = self.ledger.job_spent(context.budget_key)
                self.store.save(job)
            job.status, job.step = "ready", None
        except OverBudget as error:
            job.status, job.error = "over_budget", str(error)
        except NeedsConfirmation as error:
            job.status, job.error, job.confirmation = "needs_confirmation", str(error), error.payload
        except StepFailed as error:
            job.status, job.error = "failed", str(error)
        except Exception as error:  # noqa: BLE001 — 未預期錯誤也要落地成工作狀態
            traceback.print_exc()
            job.status, job.error = "failed", f"未預期的錯誤（{type(error).__name__}）：{error}"
        job.costUsd = self.ledger.job_spent(context.budget_key)
        self.store.save(job)
        return job

    def _loop(self) -> None:
        while True:
            job_id = self._queue.get()
            if job_id is None:
                return
            self.run_job(job_id)

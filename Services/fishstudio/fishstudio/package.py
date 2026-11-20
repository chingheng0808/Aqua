"""建模、驗證並發布模型包到 myFish/<名稱>/model/（格式見 fish-kit/making/myFish/README.md）。"""
from __future__ import annotations

import json
import math
import os
import shutil
from datetime import datetime
from pathlib import Path

from . import __version__
from .build import FISHGEN_DIR, BuildError, build_model, stem_for
from .gemini import read_ai_log
from .jobs import StepContext, StepFailed
from .ledger import TAIPEI
from .prompts import PROMPT_VERSION
from .species import load_folder, sha256_file
from .steps import model_dir_writable

PACKAGE_VERSION = 1
REQUIRED_PARTS = {0}


def validate_motion(path: Path) -> dict:
    """與 Unity FishMotionImporter.Read 相同的檢查，避免把 App 讀不了的包標成 ready。"""
    data = json.loads(path.read_text(encoding="utf-8"))
    if data.get("schemaVersion") != 1:
        raise StepFailed("motion.json 版本不是 1")
    n = len(data.get("vertices", []))
    for key in ("normals", "uv", "rig", "pivots", "flutter"):
        if len(data.get(key, [])) != n:
            raise StepFailed(f"motion.json 的 {key} 數量與頂點不一致")
    tris = data.get("triangles", [])
    if n < 3 or not tris or len(tris) % 3 or min(tris) < 0 or max(tris) >= n:
        raise StepFailed("motion.json 三角形索引無效")
    parts = set()
    for i in range(n):
        values = [*data["vertices"][i].values(), *data["normals"][i].values(), *data["rig"][i].values(), *data["pivots"][i].values(),
                  *data["uv"][i].values(), *data["flutter"][i].values()]
        if not all(math.isfinite(v) for v in values):
            raise StepFailed(f"motion.json 頂點 {i} 有非有限值")
        r, p, normal = data["rig"][i], data["pivots"][i], data["normals"][i]
        if r["x"] < 0 or r["x"] > 6 or abs(r["x"] - round(r["x"])) > .001 or not 0 <= r["y"] <= 1 or not 0 <= p["w"] <= 1:
            raise StepFailed(f"motion.json 頂點 {i} 的部位或權重無效")
        if normal["x"] ** 2 + normal["y"] ** 2 + normal["z"] ** 2 < .1:
            raise StepFailed(f"motion.json 頂點 {i} 的法線無效")
        parts.add(round(r["x"]))
    if not REQUIRED_PARTS <= parts:
        raise StepFailed("motion.json 缺少魚身部位")
    zs = [v["z"] for v in data["vertices"]]
    return dict(vertices=n, triangles=len(tris) // 3, parts=sorted(parts), lengthM=round(max(zs) - min(zs), 6))


def build_step(context: StepContext) -> None:
    folder = load_folder(context.folder)
    meta = folder.meta
    package = context.work / "package"
    stem = stem_for(meta.id)
    if (package / f"{stem}.motion.json").exists() and (package / "preview_side.png").exists():
        return
    settings = context.services["settings"]
    try:
        result = build_model(meta, context.work / "refs", context.work / "build", package, previews=True,
                             timeout=settings.blenderTimeoutSeconds)
    except BuildError as error:
        raise StepFailed(f"Blender 建模失敗：{error}") from None
    check = validate_motion(package / f"{stem}.motion.json")
    if abs(check["lengthM"] - meta.lengthCm / 100) > 0.002 * meta.lengthCm:
        raise StepFailed(f"模型全長 {check['lengthM'] * 100:.2f} cm 與設定 {meta.lengthCm} cm 不符")
    if result.analysis and result.analysis.exists():
        shutil.copy2(result.analysis, package / "analysis.png")
    (package / "validation.json").write_text(json.dumps(check, indent=2), encoding="utf-8")


def _json_or_none(path: Path):
    return json.loads(path.read_text(encoding="utf-8")) if path.exists() else None


def package_step(context: StepContext) -> None:
    folder = load_folder(context.folder)
    meta = folder.meta
    settings = context.services["settings"]
    package = context.work / "package"
    stem = stem_for(meta.id)
    files = [f"{stem}.motion.json", f"{stem}_Albedo.png", f"{stem}.glb", "preview_side.png", "preview_threequarter.png",
             "model_stats.json", "validation.json"] + (["analysis.png"] if (package / "analysis.png").exists() else [])
    missing = [name for name in files if not (package / name).exists()]
    if missing:
        raise StepFailed("模型包缺少檔案：" + "、".join(missing))
    ai = [{k: v for k, v in record.items() if k != "responseText"} for record in read_ai_log(context.work)]
    cost_usd = context.ledger.job_spent(context.budget_key)  # 這隻魚累計的全部費用（含先前工作）
    manifest = dict(
        packageVersion=PACKAGE_VERSION, id=meta.id, productId=meta.product_id, nameZh=meta.nameZh, scientificName=meta.scientificName,
        aliases=meta.aliases, lengthM=meta.lengthCm / 100, bodyShape=meta.bodyShape, temperament=meta.temperament, zone=meta.zone,
        minGroupSize=meta.minGroupSize, minTankLiters=meta.minTankLiters, appearance=meta.appearancePrompt,
        motion=f"{stem}.motion.json", albedo=f"{stem}_Albedo.png", glb=f"{stem}.glb",
        previews=["preview_side.png", "preview_threequarter.png"],
        sha256={name: sha256_file(package / name) for name in files},
        speciesSha256=sha256_file(context.folder / "species.md"),
        generator=dict(fishStudio=__version__, promptVersion=PROMPT_VERSION, fishgenSha256=sha256_file(FISHGEN_DIR / "fishgen.py"),
                       models=settings.models.model_dump(), pricesCheckedAt=settings.pricesCheckedAt),
        ai=ai, alignment=_json_or_none(context.work / "alignment.json"), qa=_json_or_none(context.work / "qa.json"),
        warnings=context.job.warnings, costUsd=round(cost_usd, 6), costTwd=round(cost_usd * settings.usdToTwd, 2),
        costCapTwd=settings.costCapTwd, usdToTwd=settings.usdToTwd, status="ready", jobId=context.job.id,
        createdAt=datetime.now(TAIPEI).isoformat(timespec="seconds"))
    (package / "manifest.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")
    model = context.folder / "model"
    if not model_dir_writable(model):
        raise StepFailed("model/ 內已有非 Fish Studio 產生的模型，未發布（成品保留在 work/package）")
    if model.exists():
        # 舊的 Fish Studio 產物移到 work/ 保存，不刪除。
        os.replace(model, context.work / f"previous_model_{datetime.now(TAIPEI):%Y%m%d%H%M%S}")
    shutil.copytree(package, model)

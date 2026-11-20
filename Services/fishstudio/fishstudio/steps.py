"""生成流程的步驟。每步可重入；付費步驟先向帳本預留再呼叫。"""
from __future__ import annotations

import json
from pathlib import Path

from .jobs import Step, StepContext, StepFailed
from .species import load_folder

FISH_STUDIO_MARK = "fishStudio"


def model_dir_writable(model: Path) -> bool:
    """model/ 為空，或是 Fish Studio 先前的產物（manifest 有 generator.fishStudio）才可寫入，避免覆蓋手工模型。"""
    if not model.exists() or not any(model.iterdir()):
        return True
    manifest = model / "manifest.json"
    if not manifest.is_file():
        return False
    try:
        return FISH_STUDIO_MARK in json.loads(manifest.read_text(encoding="utf-8")).get("generator", {})
    except (json.JSONDecodeError, AttributeError):
        return False


def validate_step(context: StepContext) -> None:
    if not context.folder.is_dir():
        raise StepFailed(f"找不到魚種資料夾「{context.job.folder}」")
    folder = load_folder(context.folder)
    if not folder.report.ok:
        raise StepFailed("魚種資料不符合規格：" + "；".join(folder.report.errors))
    for message in folder.report.warnings:
        context.warn(message)
    if not model_dir_writable(context.folder / "model"):
        raise StepFailed("model/ 內已有非 Fish Studio 產生的模型；請先移到別處再生成，避免覆蓋")
    context.work.mkdir(parents=True, exist_ok=True)


def default_steps() -> list[Step]:
    from .generate import nofins_step, qa_step, reference_step, vision_step  # noqa: PLC0415
    from .package import build_step, package_step  # noqa: PLC0415

    from .prepare import prepare_step  # noqa: PLC0415

    return [Step("prepare", prepare_step), Step("validate", validate_step), Step("reference", reference_step), Step("nofins", nofins_step),
            Step("vision", vision_step), Step("build", build_step), Step("qa", qa_step), Step("package", package_step)]

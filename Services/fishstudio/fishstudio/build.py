"""呼叫 headless Blender，以 fish-kit fishgen 建出遊戲匯入包的模型檔。"""
from __future__ import annotations

import json
import os
import shutil
import subprocess
from dataclasses import dataclass
from pathlib import Path

from .species import SpeciesMeta

SERVICE_ROOT = Path(__file__).resolve().parents[1]
PROJECT_ROOT = SERVICE_ROOT.parents[1]
FISHGEN_DIR = PROJECT_ROOT / "fish-kit/making/scripts/fishgen"
DRIVER = Path(__file__).resolve().parent / "blender" / "build_fish.py"
BLENDER_CANDIDATES = ("/opt/homebrew/bin/blender", "/Applications/Blender.app/Contents/MacOS/Blender")

# 依體型給 fishgen 的游泳參數（只寫入 GLB extras 給 fish-kit viewer；遊戲使用共用 FishAnimation）。
SWIM = {
    "slender": dict(lam=1.0, freq=3.0, amp=0.7, env=[0.015, -0.07, 0.16]),
    "fusiform": dict(lam=1.0, freq=2.4, amp=0.72, env=[0.015, -0.07, 0.16]),
    "deep": dict(lam=0.95, freq=1.6, amp=0.7, env=[0.02, -0.08, 0.16]),
    "diamond": dict(lam=1.0, freq=3.0, amp=0.65, env=[0.015, -0.07, 0.16]),
    "elongated": dict(lam=0.55, freq=1.1, amp=0.5, env=[0.04, 0.0, 0.04]),
    "flat": dict(lam=0.75, freq=1.0, amp=0.55, env=[0.03, -0.04, 0.11]),
}


class BuildError(RuntimeError):
    pass


@dataclass
class BuildResult:
    stats: dict
    previews: list[str]
    analysis: Path | None
    log: Path


def stem_for(species_id: str) -> str:
    """neon_tetra → NeonTetra（模型包內的檔名前綴）。"""
    return "".join(part[:1].upper() + part[1:] for part in species_id.split("_") if part)


def find_blender() -> str:
    found = os.environ.get("FISHSTUDIO_BLENDER") or shutil.which("blender")
    if found:
        return found
    for candidate in BLENDER_CANDIDATES:
        if Path(candidate).exists():
            return candidate
    raise BuildError("找不到 Blender。請安裝 Blender 5，或以 FISHSTUDIO_BLENDER 指定執行檔")


def fishgen_species(meta: SpeciesMeta) -> dict:
    config = dict(name=f"{meta.nameZh} / {meta.scientificName}", length=meta.lengthCm / 100, width=meta.width,
                  swim=SWIM[meta.bodyShape])
    if meta.bodyShape == "flat":
        config["flat"] = True
    if meta.background == "light":
        # 深色魚在淺灰背景上建模時，用較緊的身體遮罩避免殘留的鰭影被算進身體（fish-kit 對黑色魚的設定）。
        config.update(tight_body=True, tail_thin=0.85, tail_overlap=8)
    return config


def build_model(meta: SpeciesMeta, ref_dir: Path, work_dir: Path, out_dir: Path, *, sid: str | None = None,
                previews: bool = True, timeout: float = 900, blender: str | None = None) -> BuildResult:
    """ref_dir 須有 <sid>.png 與 <sid>_nofins.png；sid 預設為 meta.id。"""
    sid = sid or meta.id
    for name in (f"{sid}.png", f"{sid}_nofins.png"):
        if not (ref_dir / name).is_file():
            raise BuildError(f"缺少建模圖片 {name}")
    work_dir.mkdir(parents=True, exist_ok=True)
    out_dir.mkdir(parents=True, exist_ok=True)
    job = dict(sid=sid, fishgenDir=str(FISHGEN_DIR), refDir=str(ref_dir), workDir=str(work_dir), outDir=str(out_dir),
               stem=stem_for(meta.id), lengthM=meta.lengthCm / 100, scientificName=meta.scientificName,
               species=fishgen_species(meta), previews=previews)
    job_path = work_dir / "build_job.json"
    job_path.write_text(json.dumps(job, ensure_ascii=False, indent=2), encoding="utf-8")
    log = work_dir / "build.log"
    command = [blender or find_blender(), "-b", "--factory-startup", "--python-exit-code", "2", "-P", str(DRIVER), "--", str(job_path)]
    try:
        completed = subprocess.run(command, capture_output=True, text=True, timeout=timeout, cwd=work_dir)
    except subprocess.TimeoutExpired:
        raise BuildError(f"Blender 建模超過 {timeout:.0f} 秒") from None
    log.write_text(completed.stdout + "\n--- stderr ---\n" + completed.stderr, encoding="utf-8")
    result = next((line for line in completed.stdout.splitlines() if line.startswith("FISHSTUDIO_RESULT ")), None)
    if completed.returncode != 0 or result is None:
        error = next((line[len("FISHSTUDIO_ERROR "):] for line in completed.stdout.splitlines() if line.startswith("FISHSTUDIO_ERROR ")), None)
        fishfail = next((line for line in completed.stdout.splitlines() if line.startswith("FISHFAIL")), None)
        raise BuildError(error or fishfail or f"Blender 結束碼 {completed.returncode}，詳見 {log}")
    data = json.loads(result[len("FISHSTUDIO_RESULT "):])
    return BuildResult(stats=data["stats"], previews=data["previews"], analysis=Path(data["analysis"]) if data["analysis"] else None, log=log)

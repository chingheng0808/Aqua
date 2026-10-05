"""辨識提示（prompts/recognize-<版本>.md）：填入缸體尺寸、目錄與上一次的驗證錯誤。"""
from __future__ import annotations

from .catalog import Catalog
from .config import ROOT
from .schemas import TankInput


def catalog_lines(catalog: Catalog) -> str:
    lines = []
    for item in sorted(catalog.items, key=lambda i: i.catalogId):
        extra = f" (generic group; rendered as {item.standInId})" if item.generic else ""
        lines.append(f"- {item.catalogId} [{item.kind}, group {item.taxonGroup}, default layer {item.layer}]{extra}: {item.description}")
    return "\n".join(lines)


def build_prompt(version: str, tank: TankInput, catalog: Catalog, previous_errors: list[str]) -> str:
    template = (ROOT / "prompts" / f"{version}.md").read_text(encoding="utf-8")
    errors = ""
    if previous_errors:
        errors = "\n## Your previous answer was rejected\nFix these problems and answer again:\n" + "\n".join(f"- {e}" for e in previous_errors[:20])
    return template.format(
        width_cm=round(tank.innerSizeM.x * 100),
        height_cm=round(tank.innerSizeM.y * 100),
        depth_cm=round(tank.innerSizeM.z * 100),
        water_percent=round(tank.waterLevel01 * 100),
        catalog_version=catalog.version,
        catalog=catalog_lines(catalog),
        previous_errors=errors,
    )

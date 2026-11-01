"""模型輸出的驗證：schema（Pydantic）加上目錄 ID、種類與信心值的檢查。不合格時回傳錯誤清單供重試。"""
from __future__ import annotations

from pydantic import ValidationError

from .catalog import Catalog
from .schemas import ModelOutput


def validate_output(raw: dict, catalog: Catalog) -> tuple[ModelOutput | None, list[str]]:
    # 模型層已判定格式錯誤（例如回應不是 JSON）：原因直接交給重試的提示。
    if isinstance(raw, dict) and "_error" in raw:
        return None, [str(raw["_error"])]
    try:
        output = ModelOutput.model_validate(raw)
    except ValidationError as error:
        return None, [f"{'.'.join(str(p) for p in e['loc'])}: {e['msg']}" for e in error.errors()]

    errors: list[str] = []
    ids = {item.draftId for item in output.items}
    if len(ids) != len(output.items):
        errors.append("items: draftId 重複，每個項目的 draftId 必須唯一")
    for index, item in enumerate(output.items):
        path = f"items[{index}]"
        total = 0.0
        for candidate in item.candidates:
            kind = catalog.kind_of(candidate.catalogId)
            if kind is None:
                errors.append(f"{path}: catalogId「{candidate.catalogId}」不在目錄 {catalog.version} 中")
            elif kind != item.kind:
                errors.append(f"{path}: catalogId「{candidate.catalogId}」是 {kind}，項目是 {item.kind}")
            total += candidate.confidence
        if total > 1.0 + 1e-3:
            errors.append(f"{path}: 候選的信心值總和 {total:.2f} 超過 1")
        if item.attachedTo is not None and item.attachedTo not in ids:
            errors.append(f"{path}: attachedTo 指向不存在的 {item.attachedTo}")
        if item.match == "identified" and item.candidates and catalog.by_id.get(item.candidates[0].catalogId) and \
                catalog.by_id[item.candidates[0].catalogId].generic:
            errors.append(f"{path}: 類群通用項目只能標為 approximate")
    for candidate in output.substrate.candidates:
        if catalog.kind_of(candidate.catalogId) != "substrate":
            errors.append(f"substrate: catalogId「{candidate.catalogId}」不是目錄中的底床")
    return (output if not errors else None), errors

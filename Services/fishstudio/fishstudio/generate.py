"""付費生成步驟：參考圖、去鰭圖、視覺問答（胸鰭、眼睛）與模型外觀 QA。"""
from __future__ import annotations

import io
import json
from pathlib import Path

import numpy as np
from PIL import Image
from pydantic import BaseModel, Field

from .gemini import Gemini, Request
from .imaging import check_alignment, check_reference, crop_box, extent, fish_mask, load_rgb, normalized_jpeg, to_png
from .jobs import StepContext, StepFailed
from .prompts import eye_prompt, nofins_prompt, pect_prompt, qa_prompt, reference_prompt
from .species import BACKGROUND_HEX, SpeciesMeta, load_folder

MAX_REFERENCE_IMAGES = 3


def refs_dir(context: StepContext) -> Path:
    path = context.work / "refs"
    path.mkdir(parents=True, exist_ok=True)
    return path


def meta_of(context: StepContext) -> SpeciesMeta:
    return load_folder(context.folder).meta


def gemini(context: StepContext) -> Gemini:
    return context.services["gemini"]


def _png_bytes(rgb: np.ndarray) -> bytes:
    buffer = io.BytesIO()
    Image.fromarray(rgb.clip(0, 255).astype(np.uint8)).save(buffer, format="PNG")
    return buffer.getvalue()


def reference_step(context: StepContext) -> None:
    meta = meta_of(context)
    out = refs_dir(context) / f"{meta.id}.png"
    if out.exists():
        return
    folder = load_folder(context.folder)
    # 使用者上傳的照片優先，其次是授權明確的網路圖。
    order = sorted(folder.sources, key=lambda s: {"user": 0, "web": 1, "unknown": 2}[s.origin] - (0.5 if s.license else 0))
    images = [(normalized_jpeg(context.folder / "images" / s.file), "image/jpeg") for s in order[:MAX_REFERENCE_IMAGES]]
    model = context.services["settings"].models.image
    data = gemini(context).image(context, "reference", Request(model=model, prompt=reference_prompt(meta, len(images)),
                                                               images=images, aspect_ratio="16:9"))
    png = to_png(data)
    (context.work / "reference_raw.png").write_bytes(png)
    problems = check_reference(load_rgb(png), BACKGROUND_HEX[meta.background])
    if problems:
        raise StepFailed("參考圖不合格：" + "；".join(problems) + "（已付費的圖保存在 work/reference_raw.png）")
    out.write_bytes(png)


def nofins_step(context: StepContext) -> None:
    meta = meta_of(context)
    ref_path = refs_dir(context) / f"{meta.id}.png"
    out = refs_dir(context) / f"{meta.id}_nofins.png"
    if out.exists():
        return
    ref_png = ref_path.read_bytes()
    size = Image.open(io.BytesIO(ref_png)).size
    model = context.services["settings"].models.image
    data = gemini(context).image(context, "nofins", Request(model=model, prompt=nofins_prompt(meta), images=[(ref_png, "image/png")],
                                                            aspect_ratio="16:9"))
    png = to_png(data, size=size)
    (context.work / "nofins_raw.png").write_bytes(png)
    problems, metrics = check_alignment(load_rgb(ref_png), load_rgb(png))
    (context.work / "alignment.json").write_text(json.dumps(dict(problems=problems, **metrics), ensure_ascii=False, indent=2), encoding="utf-8")
    if problems:
        raise StepFailed("去鰭圖不合格：" + "；".join(problems) + "（已付費的圖保存在 work/nofins_raw.png）")
    out.write_bytes(png)


class PectAnswer(BaseModel):
    found: bool
    pectoral: list[list[int]] = Field(default_factory=list)
    base: list[list[int]] = Field(default_factory=list)


class EyeAnswer(BaseModel):
    found: bool
    box_2d: list[int] = Field(default_factory=list)


def _crop_png(rgb: np.ndarray, box: tuple[int, int, int, int]) -> bytes:
    x0, y0, x1, y1 = box
    return _png_bytes(rgb[y0:y1, x0:x1])


def _to_px(points: list[list[int]], box: tuple[int, int, int, int]) -> np.ndarray:
    x0, y0, x1, y1 = box
    pts = np.asarray(points, np.float64)
    return np.stack([x0 + pts[:, 1] / 1000 * (x1 - x0), y0 + pts[:, 0] / 1000 * (y1 - y0)], -1)


def _polygon_area(poly: np.ndarray) -> float:
    x, y = poly[:, 0], poly[:, 1]
    return 0.5 * abs(float(np.dot(x, np.roll(y, 1)) - np.dot(y, np.roll(x, 1))))


def vision_step(context: StepContext) -> None:
    """胸鰭輪廓與眼睛位置；不合理時不寫檔並提醒，fishgen 會改用自動偵測。"""
    meta = meta_of(context)
    refs = refs_dir(context)
    rgb = load_rgb((refs / f"{meta.id}.png").read_bytes())
    mask = fish_mask(rgb)
    fish = extent(mask)
    model = context.services["settings"].models.text
    pect_path, eye_path = refs / f"{meta.id}_pect.json", refs / f"{meta.id}_eye.json"
    done = context.work / "vision_done.json"
    if done.exists():
        return
    result = {}
    box = crop_box(mask, (0.12, 0.5))
    answer = gemini(context).json(context, "pect", Request(model=model, prompt=pect_prompt(meta), images=[(_crop_png(rgb, box), "image/png")],
                                                          max_output_tokens=2000), PectAnswer)
    if answer.found and len(answer.pectoral) >= 6 and len(answer.base) == 2 and all(len(p) == 2 for p in answer.pectoral + answer.base):
        poly, base = _to_px(answer.pectoral, box), _to_px(answer.base, box)
        area = _polygon_area(poly) / max(mask.sum(), 1)
        cx, cy = poly.mean(0)
        if 0.002 <= area <= 0.12 and mask[int(cy), int(cx)] and cx < fish.x0 + 0.6 * fish.width:
            pect_path.write_text(json.dumps({"poly": poly.round(1).tolist(), "base": base.round(1).tolist()}))
            result["pect"] = dict(points=len(poly), areaRatio=round(area, 4))
        else:
            context.warn("胸鰭輪廓不合理，改用自動偵測")
    else:
        context.warn("模型找不到胸鰭，改用自動偵測")
    box = crop_box(mask, (0.0, 0.33))
    answer = gemini(context).json(context, "eye", Request(model=model, prompt=eye_prompt(meta), images=[(_crop_png(rgb, box), "image/png")],
                                                         max_output_tokens=500), EyeAnswer)
    if answer.found and len(answer.box_2d) == 4:
        (xmin, ymin), (xmax, ymax) = _to_px([answer.box_2d[:2], answer.box_2d[2:]], box)  # _to_px 回傳 [x, y]
        x, y, r = (xmin + xmax) / 2, (ymin + ymax) / 2, (abs(xmax - xmin) + abs(ymax - ymin)) / 4
        if 0.008 * fish.width <= r <= 0.12 * fish.width and mask[int(y), int(x)] and x < fish.x0 + 0.4 * fish.width:
            eye_path.write_text(json.dumps({"x": round(float(x), 1), "y": round(float(y), 1), "r": round(float(r), 1)}))
            result["eye"] = dict(x=round(float(x)), y=round(float(y)), r=round(float(r), 1))
        else:
            context.warn("眼睛位置不合理，改用自動偵測")
    else:
        context.warn("模型找不到眼睛，改用自動偵測")
    done.write_text(json.dumps(result), encoding="utf-8")


class QaAnswer(BaseModel):
    matches: bool
    score: float = Field(ge=0, le=1)
    problems: list[str] = Field(default_factory=list)


def qa_step(context: StepContext) -> None:
    """Gemini 比對預覽與參考圖，只提醒、不擋匯入（最後由玩家看預覽決定）。"""
    out = context.work / "qa.json"
    if out.exists():
        return
    meta = meta_of(context)
    preview = context.work / "package" / "preview_side.png"
    if not preview.exists():
        raise StepFailed("缺少預覽圖，無法做外觀檢查")
    ref = refs_dir(context) / f"{meta.id}.png"
    images = []
    for path in (preview, ref):
        with Image.open(path) as image:
            image = image.convert("RGB")
            image.thumbnail((960, 960))
            images.append((_png_bytes(np.asarray(image)), "image/png"))
    answer = gemini(context).json(context, "qa", Request(model=context.services["settings"].models.text, prompt=qa_prompt(meta),
                                                        images=images, max_output_tokens=1000), QaAnswer)
    out.write_text(answer.model_dump_json(indent=2), encoding="utf-8")
    if not answer.matches or answer.score < 0.6:
        context.warn("AI 外觀檢查認為可能有問題：" + "；".join(answer.problems[:5]))

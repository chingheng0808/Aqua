"""Gemini 視覺模型（AQ-162）。

模型 ID 與價格寫在 config/service.json；金鑰只從環境變數 GEMINI_API_KEY 讀取。一律使用付費方案。
模型以結構化輸出回傳 Gemini 慣用的 box_2d（[ymin, xmin, ymax, xmax]、0–1000、y 向下），這裡轉成 box01 並做後處理：
- 反光、模糊、遮擋的區域內的項目降低信心值；
- 只有一個低信心候選的 identified 降為 approximate，類群通用項目一律 approximate。
傳輸以 generate 函式注入，測試以錄製的回應重播（不連網）。
"""
from __future__ import annotations

import json
import os
from typing import Callable, Literal

from pydantic import BaseModel, Field, ValidationError

from ..config import Settings
from ..prompt import build_prompt
from ..rectify import gemini_to_box01
from .base import ModelError, ModelRequest, ModelResult

# 警告區域內的項目信心值乘上這個倍率；identified 的單一候選低於門檻時降為 approximate。
WARNING_CONFIDENCE_SCALE = 0.7
IDENTIFIED_MIN_CONFIDENCE = 0.5


class RawCandidate(BaseModel):
    catalogId: str
    confidence: float


class RawCount(BaseModel):
    min: int
    max: int
    suggested: int


class RawItem(BaseModel):
    draftId: str
    kind: Literal["fish", "plant", "hardscape"]
    match: Literal["identified", "approximate", "unknown"]
    candidates: list[RawCandidate] = Field(default_factory=list)
    countEstimate: RawCount | None = None
    box_2d: list[int]
    layerHint: Literal["front", "mid", "back"] | None = None
    attachedTo: str | None = None


class RawSubstrate(BaseModel):
    candidates: list[RawCandidate]
    frontDepthM: float
    backDepthM: float


class RawLook(BaseModel):
    colorTempK: float
    intensity01: float
    tannin01: float
    turbidity01: float


class RawWarning(BaseModel):
    code: Literal["GLARE", "BLUR", "OCCLUSION", "LOW_LIGHT"]
    box_2d: list[int] | None = None


class RawOutput(BaseModel):
    """模型的結構化輸出（response schema）。"""

    items: list[RawItem]
    substrate: RawSubstrate
    look: RawLook
    warnings: list[RawWarning] = Field(default_factory=list)


# generate(image_jpeg, prompt) -> (回應文字, 輸入 token, 輸出 token)
Generate = Callable[[bytes, str], tuple[str, int, int]]


def _model_error_message(error: Exception) -> str:
    """把 SDK 錯誤轉成可操作且不含金鑰、請求內容的訊息。"""
    code = getattr(error, "code", None)
    status = str(getattr(error, "status", "") or "")
    message = str(getattr(error, "message", "") or "").lower()
    if code in (400, 401) and ("api key" in message or "key not valid" in message):
        return "Gemini API 金鑰無效或已撤銷，請更新金鑰並重新啟動 AI 辨識服務"
    if code == 403 or status == "PERMISSION_DENIED":
        return "Gemini API 拒絕存取，請確認金鑰所屬專案已啟用 Gemini API 與付費方案"
    if code == 429 or status == "RESOURCE_EXHAUSTED":
        return "Gemini API 配額已用完或請求過於頻繁，請檢查配額後稍後再試"
    if isinstance(code, int) and code >= 500:
        return "Gemini API 暫時無法使用，請稍後再試"
    return f"Gemini API 呼叫失敗（{type(error).__name__}）"


class GeminiVisionModel:
    def __init__(self, settings: Settings, generate: Generate | None = None):
        self.settings = settings
        self.name = settings.geminiModelId
        self._generate = generate or self._sdk_generate
        self._client = None

    def _sdk_generate(self, image: bytes, prompt: str) -> tuple[str, int, int]:
        from google import genai  # noqa: PLC0415
        from google.genai import types  # noqa: PLC0415

        if self._client is None:
            key = os.environ.get("GEMINI_API_KEY")
            if not key:
                raise ModelError("GEMINI_API_KEY 未設定")
            self._client = genai.Client(api_key=key)
        try:
            response = self._client.models.generate_content(
                model=self.settings.geminiModelId,
                contents=[types.Part.from_bytes(data=image, mime_type="image/jpeg"), prompt],
                config=types.GenerateContentConfig(
                    response_mime_type="application/json",
                    response_schema=RawOutput,
                    temperature=0.2,
                ),
            )
        except Exception as error:  # noqa: BLE001 — SDK 的錯誤種類很多，統一轉成不洩漏請求的訊息
            raise ModelError(_model_error_message(error)) from None
        usage = response.usage_metadata
        return response.text or "", int(usage.prompt_token_count or 0), int(usage.candidates_token_count or 0)

    def recognize(self, request: ModelRequest) -> ModelResult:
        prompt = build_prompt(self.settings.promptVersion, request.tank, request.catalog, request.previous_errors)
        text, input_tokens, output_tokens = self._generate(request.image_jpeg, prompt)
        cost = input_tokens / 1e6 * self.settings.inputUsdPerMTok + output_tokens / 1e6 * self.settings.outputUsdPerMTok
        try:
            raw = RawOutput.model_validate(json.loads(text))
        except (json.JSONDecodeError, ValidationError) as error:
            # 格式錯誤交給服務的重試：回傳無法通過驗證的輸出，錯誤訊息附在下一次提示。
            return ModelResult(output={"_error": f"回應不是合法的 JSON：{str(error)[:200]}"}, input_tokens=input_tokens,
                               output_tokens=output_tokens, cost_usd=cost)
        return ModelResult(output=convert(raw, request.catalog), input_tokens=input_tokens, output_tokens=output_tokens, cost_usd=cost)


def _box(values: list[int] | None) -> dict | None:
    if values is None or len(values) != 4:
        return None
    try:
        return gemini_to_box01([float(v) for v in values]).model_dump()
    except ValueError:
        return None


def _overlap(a: dict, b: dict) -> float:
    """a 落在 b 內的面積比例。"""
    width = max(0.0, min(a["xMax"], b["xMax"]) - max(a["xMin"], b["xMin"]))
    height = max(0.0, min(a["yMax"], b["yMax"]) - max(a["yMin"], b["yMin"]))
    area = max(1e-9, (a["xMax"] - a["xMin"]) * (a["yMax"] - a["yMin"]))
    return width * height / area


def convert(raw: RawOutput, catalog) -> dict:
    """模型輸出 → ModelOutput 的 dict（box01 與後處理）。不合格的欄位原樣保留，交給驗證回報。"""
    warnings = []
    warned_areas = []
    for warning in raw.warnings:
        box = _box(warning.box_2d)
        entry = {"code": warning.code}
        if box is not None:
            entry["box01"] = box
            if warning.code in ("GLARE", "BLUR", "OCCLUSION"):
                warned_areas.append(box)
        warnings.append(entry)

    items = []
    for item in raw.items:
        box = _box(item.box_2d) or {"xMin": 0.0, "yMin": 0.0, "xMax": 0.0, "yMax": 0.0}
        candidates = [{"catalogId": c.catalogId, "confidence": max(0.0, min(1.0, c.confidence))} for c in item.candidates[:3]]
        if any(_overlap(box, area) > 0.3 for area in warned_areas):
            for c in candidates:
                c["confidence"] = round(c["confidence"] * WARNING_CONFIDENCE_SCALE, 4)
        match = item.match
        if match == "identified" and candidates:
            top = catalog.by_id.get(candidates[0]["catalogId"])
            single_low = len(candidates) == 1 and candidates[0]["confidence"] < IDENTIFIED_MIN_CONFIDENCE
            if single_low or (top is not None and top.generic):
                match = "approximate"
        if match == "unknown":
            candidates = []
        entry = {"draftId": item.draftId, "kind": item.kind, "match": match, "candidates": candidates, "box01": box}
        if item.countEstimate is not None:
            count = item.countEstimate
            low, high = max(1, min(count.min, count.max)), max(1, max(count.min, count.max))
            entry["countEstimate"] = {"min": low, "max": high, "suggested": max(low, min(high, count.suggested))}
        if item.layerHint is not None:
            entry["layerHint"] = item.layerHint
        if item.attachedTo:
            entry["attachedTo"] = item.attachedTo
        items.append(entry)

    return {
        "items": items,
        "substrate": {"candidates": [{"catalogId": c.catalogId, "confidence": max(0.0, min(1.0, c.confidence))} for c in raw.substrate.candidates[:3]],
                      "frontDepthM": max(0.0, min(0.3, raw.substrate.frontDepthM)),
                      "backDepthM": max(0.0, min(0.3, raw.substrate.backDepthM))},
        "look": {"colorTempK": max(1000.0, min(20000.0, raw.look.colorTempK)),
                 "intensity01": max(0.0, min(1.0, raw.look.intensity01)),
                 "tannin01": max(0.0, min(1.0, raw.look.tannin01)),
                 "turbidity01": max(0.0, min(1.0, raw.look.turbidity01))},
        "warnings": warnings,
    }

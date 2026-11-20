"""Gemini 呼叫層：所有付費呼叫都經過這裡，先向帳本預留最壞費用，再以回應的 usage metadata 結算。

傳輸以 transport 函式注入（測試用錄製回應，不連網）。prompt、模型、用量與費用記到工作目錄的 ai_log.jsonl。
"""
from __future__ import annotations

import hashlib
import json
import os
from dataclasses import dataclass, field
from datetime import datetime
from pathlib import Path
from typing import Callable, TypeVar

from pydantic import BaseModel, ValidationError

from .config import Settings
from .jobs import StepContext, StepFailed
from .ledger import TAIPEI

T = TypeVar("T", bound=BaseModel)

# 最壞估計：每張輸入圖最多約 2,300 token（高解析度），文字提示與思考各留餘裕。
INPUT_IMAGE_TOKENS_MAX = 2300
PROMPT_TOKENS_MARGIN = 2000
TEXT_OUTPUT_TOKENS_MAX = 4000
IMAGE_CALL_TEXT_TOKENS_MAX = 600  # 圖片模型只回少量文字


@dataclass
class Usage:
    input_tokens: int = 0
    text_output_tokens: int = 0
    image_output_tokens: int = 0
    search_queries: int = 0


@dataclass
class Reply:
    text: str = ""
    images: list[bytes] = field(default_factory=list)
    usage: Usage = field(default_factory=Usage)


@dataclass
class Request:
    model: str
    prompt: str
    images: list[tuple[bytes, str]]  # (資料, mime)
    want_image: bool = False
    aspect_ratio: str | None = None
    schema: type[BaseModel] | None = None
    max_output_tokens: int | None = None


Transport = Callable[[Request], Reply]


class GeminiError(StepFailed):
    def __init__(self, message: str, *, maybe_billed: bool = True):
        super().__init__(message)
        self.maybe_billed = maybe_billed


def _error_message(error: Exception) -> str:
    code = getattr(error, "code", None)
    status = str(getattr(error, "status", "") or "")
    message = str(getattr(error, "message", "") or "").lower()
    if code in (400, 401) and ("api key" in message or "key not valid" in message):
        return "Gemini API 金鑰無效或已撤銷"
    if code == 403 or status == "PERMISSION_DENIED":
        return "Gemini API 拒絕存取，請確認專案已啟用 Gemini API 與付費方案"
    if code == 404:
        return "找不到設定的 Gemini 模型，請確認 config/service.json 的模型 ID"
    if code == 429 or status == "RESOURCE_EXHAUSTED":
        return "Gemini API 配額不足或請求過於頻繁，請稍後再試"
    if isinstance(code, int) and code >= 500:
        return "Gemini API 暫時無法使用，請稍後再試"
    return f"Gemini API 呼叫失敗（{type(error).__name__}）"


class _NotSent(Exception):
    """請求確定未送出（例如本機設定錯誤），預留可以釋放。"""


def sdk_transport(timeout_seconds: float) -> Transport:
    client_box: list = []

    def send(request: Request) -> Reply:
        from google import genai  # noqa: PLC0415
        from google.genai import types  # noqa: PLC0415

        if not client_box:
            key = os.environ.get("GEMINI_API_KEY")
            if not key:
                raise _NotSent("GEMINI_API_KEY 未設定")
            client_box.append(genai.Client(api_key=key, http_options=types.HttpOptions(timeout=int(timeout_seconds * 1000))))
        parts = [types.Part.from_bytes(data=data, mime_type=mime) for data, mime in request.images] + [request.prompt]
        options: dict = {}
        if request.want_image:
            options["response_modalities"] = ["IMAGE"]
            options["max_output_tokens"] = IMAGE_CALL_TEXT_TOKENS_MAX + 2000
            if request.aspect_ratio:
                options["image_config"] = types.ImageConfig(aspect_ratio=request.aspect_ratio)
        else:
            if request.schema is not None:
                options.update(response_mime_type="application/json", response_schema=request.schema)
            # 思考 token 也計入輸出上限，最壞費用因此有界。
            options["max_output_tokens"] = request.max_output_tokens or TEXT_OUTPUT_TOKENS_MAX
        try:
            response = client_box[0].models.generate_content(model=request.model, contents=parts,
                                                             config=types.GenerateContentConfig(**options))
        except Exception as error:  # noqa: BLE001 — SDK 錯誤種類多，統一轉成不含請求內容的訊息
            code = getattr(error, "code", None)
            # 4xx（429 除外）是請求被拒，不會產生用量；逾時、5xx 等可能已計費。
            rejected = isinstance(code, int) and 400 <= code < 500 and code != 429
            raise GeminiError(_error_message(error), maybe_billed=not rejected) from None
        usage = response.usage_metadata
        image_tokens = 0
        for detail in getattr(usage, "candidates_tokens_details", None) or []:
            if str(getattr(detail, "modality", "")).upper().endswith("IMAGE"):
                image_tokens += int(detail.token_count or 0)
        output = int(usage.candidates_token_count or 0) + int(usage.thoughts_token_count or 0)
        reply = Reply(usage=Usage(input_tokens=int(usage.prompt_token_count or 0) + int(usage.tool_use_prompt_token_count or 0),
                                  text_output_tokens=max(0, output - image_tokens), image_output_tokens=image_tokens))
        for candidate in response.candidates or []:
            for part in (candidate.content.parts if candidate.content else None) or []:
                if part.inline_data and part.inline_data.data:
                    reply.images.append(part.inline_data.data)
                elif part.text and not getattr(part, "thought", False):
                    reply.text += part.text
        return reply

    return send


class Gemini:
    def __init__(self, settings: Settings, transport: Transport | None = None):
        self.settings = settings
        self.transport = transport or sdk_transport(settings.modelTimeoutSeconds)

    def worst_cost(self, request: Request) -> float:
        price = self.settings.price(request.model)
        input_tokens = PROMPT_TOKENS_MARGIN + len(request.prompt) + INPUT_IMAGE_TOKENS_MAX * len(request.images)
        text_out = IMAGE_CALL_TEXT_TOKENS_MAX if request.want_image else (request.max_output_tokens or TEXT_OUTPUT_TOKENS_MAX)
        image_out = price.imageOutputTokens if request.want_image else 0
        return price.cost(input_tokens, text_out, image_out)

    def call(self, context: StepContext, step: str, request: Request) -> Reply:
        price = self.settings.price(request.model)
        worst = self.worst_cost(request)
        entry = context.ledger.reserve(context.budget_key, step, request.model, worst)
        try:
            reply = self.transport(request)
        except _NotSent as error:
            context.ledger.release(entry)
            raise GeminiError(str(error), maybe_billed=False) from None
        except GeminiError as error:
            if error.maybe_billed:
                context.ledger.settle(entry, worst)  # 無法確知用量，保守以預留額結算
            else:
                context.ledger.release(entry)
            raise
        except Exception:
            context.ledger.settle(entry, worst)
            raise
        u = reply.usage
        cost = price.cost(u.input_tokens, u.text_output_tokens, u.image_output_tokens, u.search_queries)
        context.ledger.settle(entry, cost)
        self._log(context, step, request, reply, cost)
        return reply

    def json(self, context: StepContext, step: str, request: Request, schema: type[T]) -> T:
        request.schema = schema
        reply = self.call(context, step, request)
        try:
            return schema.model_validate(json.loads(reply.text))
        except (json.JSONDecodeError, ValidationError) as error:
            raise GeminiError(f"{step}：模型回應不是合格的 JSON（{str(error)[:160]}）") from None

    def image(self, context: StepContext, step: str, request: Request) -> bytes:
        request.want_image = True
        reply = self.call(context, step, request)
        if not reply.images:
            reason = reply.text.strip()[:200] or "沒有回傳圖片"
            raise GeminiError(f"{step}：模型沒有產生圖片（{reason}）")
        return reply.images[0]

    @staticmethod
    def _log(context: StepContext, step: str, request: Request, reply: Reply, cost: float) -> None:
        context.work.mkdir(parents=True, exist_ok=True)
        record = dict(step=step, model=request.model, at=datetime.now(TAIPEI).isoformat(timespec="seconds"),
                      promptSha256=hashlib.sha256(request.prompt.encode()).hexdigest(),
                      inputImageSha256=[hashlib.sha256(d).hexdigest() for d, _ in request.images],
                      inputTokens=reply.usage.input_tokens, textOutputTokens=reply.usage.text_output_tokens,
                      imageOutputTokens=reply.usage.image_output_tokens, costUsd=round(cost, 6),
                      responseText=reply.text[:4000] if reply.text else None,
                      responseImageSha256=[hashlib.sha256(d).hexdigest() for d in reply.images])
        (context.work / "prompts").mkdir(exist_ok=True)
        (context.work / "prompts" / f"{step}.txt").write_text(request.prompt, encoding="utf-8")
        with (context.work / "ai_log.jsonl").open("a", encoding="utf-8") as handle:
            handle.write(json.dumps(record, ensure_ascii=False) + "\n")


def read_ai_log(work: Path) -> list[dict]:
    path = work / "ai_log.jsonl"
    if not path.exists():
        return []
    return [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines() if line.strip()]

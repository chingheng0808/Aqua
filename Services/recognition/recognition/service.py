"""POST /v1/recognize：同步、無狀態的重建服務。照片只在記憶體中處理，回應後即丟棄；日誌只記錄中繼資料。"""
from __future__ import annotations

import asyncio
import base64
import hashlib
import io
import json
import logging
import time

import cv2
import numpy as np
from fastapi import FastAPI, File, Form, Header, UploadFile
from fastapi.responses import JSONResponse
from PIL import Image
from pydantic import ValidationError

from .auth import Authenticator, DevTokenAuthenticator
from .catalog import Catalog
from .config import Settings, load_settings
from .limits import Limits
from .models.base import ModelError, ModelRequest, VisionModel
from .models.mock import MockVisionModel
from .rectify import is_convex_quad, rectify
from .schemas import DraftInput, Pipeline, SceneDraft, TankInput
from .validation import validate_output

log = logging.getLogger("recognition")


class ServiceError(Exception):
    def __init__(self, status: int, code: str, message: str):
        super().__init__(message)
        self.status = status
        self.code = code
        self.message = message


def create_model(settings: Settings) -> VisionModel:
    if settings.visionModel == "mock":
        return MockVisionModel()
    if settings.visionModel != "gemini":
        raise ValueError(f"未知的 visionModel：{settings.visionModel}（mock 或 gemini）")
    # AQ-162：Gemini 模型（模型 ID 寫在設定檔）。
    from .models.gemini import GeminiVisionModel  # noqa: PLC0415

    return GeminiVisionModel(settings)


def create_app(settings: Settings | None = None, model: VisionModel | None = None, authenticator: Authenticator | None = None,
               limits: Limits | None = None, catalog: Catalog | None = None) -> FastAPI:
    settings = settings or load_settings()
    catalog = catalog or Catalog.load(settings.catalog_file)
    model = model or create_model(settings)
    authenticator = authenticator or DevTokenAuthenticator(settings.devTokens)
    limits = limits or Limits(settings.dailyLimitPerPlayer, settings.dailyBudgetUsd)
    app = FastAPI(title="MyAqua recognition", version=settings.serviceVersion)

    @app.get("/healthz")
    def health() -> dict:
        return {"status": "ok", "catalogVersion": catalog.version, "visionModel": model.name}

    @app.post("/v1/recognize")
    async def recognize(
        photo: UploadFile = File(...),
        tank: str = Form(...),
        catalogVersion: str = Form(...),
        clientVersion: str = Form(...),
        authorization: str | None = Header(default=None),
    ):
        started = time.monotonic()
        meta: dict = {"clientVersion": clientVersion[:32]}
        player = None
        acquired = False
        # 預估成本先在 try_acquire 預扣；呼叫過模型後以實際成本（含重試）結算差額。
        actual_cost = None
        try:
            # 1. 驗證權杖與次數上限
            token = authorization[7:].strip() if authorization and authorization.lower().startswith("bearer ") else ""
            player = authenticator.player_for(token) if token else None
            if player is None:
                raise ServiceError(401, "UNAUTHORIZED", "權杖無效")
            reason = limits.try_acquire(player, settings.estimatedCostUsd)
            if reason:
                raise ServiceError(429, "RATE_LIMITED", reason)
            acquired = True

            # 2. 輸入
            data = await photo.read(settings.maxUploadBytes + 1)
            meta["bytes"] = len(data)
            if len(data) > settings.maxUploadBytes:
                raise ServiceError(413, "PAYLOAD_TOO_LARGE", f"照片超過 {settings.maxUploadBytes // (1024 * 1024)} MB")
            if catalogVersion != catalog.version:
                raise ServiceError(400, "CATALOG_MISMATCH", f"遊戲的目錄 {catalogVersion} 與服務的 {catalog.version} 不同，請更新遊戲")
            try:
                tank_input = TankInput.model_validate(json.loads(tank))
            except (json.JSONDecodeError, ValidationError) as error:
                raise ServiceError(400, "INVALID_TANK", f"缸體參數不正確：{error}") from None
            image, jpeg = decode_jpeg(data, settings.maxLongEdgePx, meta)
            height, width = image.shape[:2]
            for x, y in tank_input.frontCornersPx:
                if not (0 <= x <= width and 0 <= y <= height):
                    raise ServiceError(400, "INVALID_CORNERS", "缸角在照片外")
            if not is_convex_quad(tank_input.frontCornersPx):
                raise ServiceError(400, "INVALID_CORNERS", "缸角必須依左上、右上、右下、左下構成凸四邊形")

            # 3. 透視校正：寬高比取前玻璃寬 ÷ 水位以下的高度（照片的四角是前玻璃，水位線由 Unity 傳入）。
            aspect = tank_input.innerSizeM.x / max(tank_input.innerSizeM.y, 1e-3)
            rectified = rectify(image, tank_input.frontCornersPx, aspect, settings.rectifiedLongEdgePx)
            ok, encoded = cv2.imencode(".jpg", rectified, [cv2.IMWRITE_JPEG_QUALITY, 88])
            if not ok:
                raise ServiceError(400, "INVALID_PHOTO", "無法處理照片")
            rectified_jpeg = encoded.tobytes()

            # 4. 模型（不合格時附上錯誤重試一次）
            request = ModelRequest(rectified_jpeg, (rectified.shape[1], rectified.shape[0]), tank_input, catalog)
            output = None
            errors: list[str] = []
            attempts = 0
            for attempt in range(2):
                attempts = attempt + 1
                request.previous_errors = errors
                try:
                    result = await asyncio.wait_for(asyncio.to_thread(model.recognize, request), settings.modelTimeoutSeconds)
                except asyncio.TimeoutError:
                    raise ServiceError(504, "MODEL_TIMEOUT", "辨識逾時，請稍後再試") from None
                except ModelError as error:
                    raise ServiceError(502, "MODEL_ERROR", f"模型服務錯誤：{error}") from None
                actual_cost = (actual_cost or 0.0) + result.cost_usd
                meta.update(inputTokens=result.input_tokens, outputTokens=result.output_tokens, costUsd=round(actual_cost, 5))
                output, errors = validate_output(result.output, catalog)
                if output is not None:
                    break
            meta["attempts"] = attempts
            if output is None:
                meta["validationErrors"] = len(errors)
                raise ServiceError(502, "INVALID_MODEL_OUTPUT", "模型輸出不合格：" + "；".join(errors[:5]))

            draft = SceneDraft(
                pipeline=Pipeline(serviceVersion=settings.serviceVersion, visionModel=model.name,
                                  promptVersion=settings.promptVersion, catalogVersion=catalog.version),
                input=DraftInput(photoId="local-" + hashlib.sha256(data).hexdigest()[:6], tankInnerSizeM=tank_input.innerSizeM,
                                 frontCornersPx=tank_input.frontCornersPx, waterLevel01=tank_input.waterLevel01),
                items=output.items, substrate=output.substrate, look=output.look, warnings=output.warnings,
            )
            meta["status"] = 200
            meta["items"] = len(draft.items)
            # 嘗試次數、token 與成本放在標頭（評估腳本 AQ-163 使用；不影響回應本體的格式）。
            headers = {"X-Recognition-Attempts": str(attempts), "X-Recognition-Cost-Usd": f"{actual_cost or 0.0:.6f}",
                       "X-Recognition-Tokens": f"{meta.get('inputTokens', 0)},{meta.get('outputTokens', 0)}"}
            return JSONResponse(content={"draft": draft.model_dump(mode="json", exclude_none=True),
                                         "rectifiedPreview": base64.b64encode(rectified_jpeg).decode("ascii")}, headers=headers)
        except ServiceError as error:
            meta["status"] = error.status
            meta["code"] = error.code
            # 輸入錯誤（沒有呼叫模型）不計入次數與預算。
            if acquired and error.status in (400, 413):
                limits.refund(player, settings.estimatedCostUsd)
            return JSONResponse(status_code=error.status, content={"error": error.code, "message": error.message})
        finally:
            if actual_cost is not None:
                limits.record_cost(actual_cost - settings.estimatedCostUsd)
            meta["ms"] = round((time.monotonic() - started) * 1000)
            # 只記錄中繼資料：不記錄影像、權杖或玩家識別碼以外的內容。
            log.info("recognize %s", json.dumps(meta, ensure_ascii=False))

    return app


def decode_jpeg(data: bytes, max_long_edge: int, meta: dict) -> tuple[np.ndarray, bytes]:
    """檢查格式與長邊，並移除 EXIF（Unity 上傳前已移除；這裡是防護，只記錄有沒有）。回傳 BGR 影像與無中繼資料的 JPEG。"""
    try:
        with Image.open(io.BytesIO(data)) as probe:
            fmt = probe.format
            width, height = probe.size
            had_exif = bool(probe.getexif())
    except Exception:  # noqa: BLE001
        raise ServiceError(400, "INVALID_PHOTO", "無法讀取照片") from None
    if fmt != "JPEG":
        raise ServiceError(400, "INVALID_PHOTO", f"照片必須是 JPEG（收到 {fmt}）")
    if max(width, height) > max_long_edge:
        raise ServiceError(400, "PHOTO_TOO_LARGE", f"照片長邊 {max(width, height)} px 超過 {max_long_edge} px，請先縮圖")
    meta["width"], meta["height"] = width, height
    meta["exifRemoved"] = had_exif
    # OpenCV 解碼不讀 EXIF（也不依方向旋轉；Unity 已在上傳前旋正）。
    image = cv2.imdecode(np.frombuffer(data, np.uint8), cv2.IMREAD_COLOR | cv2.IMREAD_IGNORE_ORIENTATION)
    if image is None:
        raise ServiceError(400, "INVALID_PHOTO", "無法解碼照片")
    return image, data



def main() -> FastAPI:
    """uvicorn 'recognition.service:main' --factory"""
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s %(message)s")
    return create_app()

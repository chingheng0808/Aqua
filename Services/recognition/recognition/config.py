"""服務設定：config/service.json，環境變數可覆寫（金鑰與權杖只放環境變數）。"""
from __future__ import annotations

import json
import os
from pathlib import Path

from pydantic import BaseModel, Field

# 服務的根目錄（config、catalog、prompts 所在處）：以套件安裝（容器）時由 AQ_ROOT 指定。
ROOT = Path(os.environ.get("AQ_ROOT", Path(__file__).resolve().parent.parent))


class Settings(BaseModel):
    serviceVersion: str = "0.1.0"
    visionModel: str = "gemini"
    promptVersion: str = "recognize-v1"
    catalogPath: str = "catalog/catalog-2026.10.2.json"
    # 開發期的權杖清單；正式版改為平台帳號驗證（見 auth.py）。
    devTokens: list[str] = Field(default_factory=list)
    dailyLimitPerPlayer: int = 20
    dailyBudgetUsd: float = 20.0
    estimatedCostUsd: float = 0.02
    maxUploadBytes: int = 8 * 1024 * 1024
    maxLongEdgePx: int = 2048
    modelTimeoutSeconds: float = 60.0
    rectifiedLongEdgePx: int = 1600
    # Gemini（AQ-162）：模型 ID 與價格（美元／百萬 token，以 Gemini API 價格頁為準）。金鑰只放環境變數 GEMINI_API_KEY。
    geminiModelId: str = "gemini-3.8-flash"
    inputUsdPerMTok: float = 0.5
    outputUsdPerMTok: float = 3.0

    @property
    def catalog_file(self) -> Path:
        path = Path(self.catalogPath)
        return path if path.is_absolute() else ROOT / path


def load_settings(path: Path | None = None) -> Settings:
    """讀設定檔，再以環境變數覆寫：AQ_DEV_TOKENS（逗號分隔）、AQ_VISION_MODEL、AQ_DAILY_LIMIT、AQ_DAILY_BUDGET_USD。"""
    path = path or ROOT / "config" / "service.json"
    data = json.loads(path.read_text(encoding="utf-8")) if path.exists() else {}
    if tokens := os.environ.get("AQ_DEV_TOKENS"):
        data["devTokens"] = [t.strip() for t in tokens.split(",") if t.strip()]
    if model := os.environ.get("AQ_VISION_MODEL"):
        data["visionModel"] = model
    if model_id := os.environ.get("AQ_GEMINI_MODEL_ID"):
        data["geminiModelId"] = model_id
    if limit := os.environ.get("AQ_DAILY_LIMIT"):
        data["dailyLimitPerPlayer"] = int(limit)
    if budget := os.environ.get("AQ_DAILY_BUDGET_USD"):
        data["dailyBudgetUsd"] = float(budget)
    return Settings(**data)

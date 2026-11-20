"""Fish Studio 設定：config/service.json，部分欄位可由環境變數覆寫。價格寫在設定檔，換模型或調價時只改這裡。"""
from __future__ import annotations

import json
import os
from pathlib import Path

from pydantic import BaseModel, Field

SERVICE_ROOT = Path(__file__).resolve().parents[1]


class ModelPrice(BaseModel):
    inputUsdPerMTok: float = Field(ge=0)
    textOutputUsdPerMTok: float = Field(ge=0)
    imageOutputUsdPerMTok: float = Field(ge=0)
    imageOutputTokens: int = Field(ge=0)
    searchUsdPerQuery: float = Field(default=0.0, ge=0)

    def cost(self, input_tokens: int, text_output_tokens: int, image_output_tokens: int = 0, search_queries: int = 0) -> float:
        return (input_tokens * self.inputUsdPerMTok + text_output_tokens * self.textOutputUsdPerMTok
                + image_output_tokens * self.imageOutputUsdPerMTok) / 1e6 + search_queries * self.searchUsdPerQuery


class Models(BaseModel):
    image: str
    text: str


class Settings(BaseModel):
    serviceVersion: str
    port: int = 8082
    myFishRoot: str
    dataDir: str
    tokenFile: str
    devTokens: list[str] = Field(default_factory=list)
    costCapTwd: float = Field(gt=0)
    dailyBudgetTwd: float = Field(gt=0)
    usdToTwd: float = Field(gt=0)
    wikimediaContact: str = ""  # 選填：寫入 User-Agent 的聯絡方式（網址或信箱），可提高 Wikimedia 配額
    blenderTimeoutSeconds: float = 900
    modelTimeoutSeconds: float = 120
    models: Models
    pricesCheckedAt: str
    prices: dict[str, ModelPrice]

    def price(self, model: str) -> ModelPrice:
        if model not in self.prices:
            raise KeyError(f"設定檔沒有 {model} 的價格，無法控管費用")
        return self.prices[model]

    @property
    def my_fish_root(self) -> Path:
        path = Path(os.path.expanduser(self.myFishRoot))
        return path if path.is_absolute() else (SERVICE_ROOT / path).resolve()

    @property
    def data_dir(self) -> Path:
        return Path(os.path.expanduser(self.dataDir))

    @property
    def token_file(self) -> Path:
        return Path(os.path.expanduser(self.tokenFile))

    @property
    def cost_cap_usd(self) -> float:
        return self.costCapTwd / self.usdToTwd

    @property
    def daily_budget_usd(self) -> float:
        return self.dailyBudgetTwd / self.usdToTwd


def load_settings(path: Path | None = None) -> Settings:
    """環境變數：FS_CONFIG、FS_DATA_DIR、FS_MYFISH_ROOT、FS_DEV_TOKENS（逗號分隔）、FS_COST_CAP_TWD、FS_DAILY_BUDGET_TWD、FS_USD_TO_TWD。"""
    path = path or Path(os.environ.get("FS_CONFIG", SERVICE_ROOT / "config/service.json"))
    data = json.loads(Path(path).read_text(encoding="utf-8"))
    overrides = {"FS_DATA_DIR": "dataDir", "FS_MYFISH_ROOT": "myFishRoot", "FS_COST_CAP_TWD": "costCapTwd",
                 "FS_DAILY_BUDGET_TWD": "dailyBudgetTwd", "FS_USD_TO_TWD": "usdToTwd"}
    for env, key in overrides.items():
        if os.environ.get(env):
            data[key] = os.environ[env]
    if os.environ.get("FS_DEV_TOKENS"):
        data["devTokens"] = [t.strip() for t in os.environ["FS_DEV_TOKENS"].split(",") if t.strip()]
    settings = Settings.model_validate(data)
    for role in (settings.models.image, settings.models.text):
        settings.price(role)
    return settings

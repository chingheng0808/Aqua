"""視覺模型的介面：輸入校正後的照片與缸體資訊，輸出 ModelOutput 的 JSON（dict）與用量。"""
from __future__ import annotations

from dataclasses import dataclass, field
from typing import Protocol

from ..catalog import Catalog
from ..schemas import TankInput


@dataclass
class ModelResult:
    output: dict
    input_tokens: int = 0
    output_tokens: int = 0
    cost_usd: float = 0.0


@dataclass
class ModelRequest:
    image_jpeg: bytes
    image_size: tuple[int, int]
    tank: TankInput
    catalog: Catalog
    # 第二次嘗試時附上前一次輸出的驗證錯誤，讓模型修正。
    previous_errors: list[str] = field(default_factory=list)


class VisionModel(Protocol):
    name: str

    def recognize(self, request: ModelRequest) -> ModelResult: ...


class ModelError(Exception):
    """模型服務錯誤（對應 HTTP 502）。"""

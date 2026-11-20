"""SceneDraft 與請求的資料契約（與 Unity 的 SceneDraft 讀取一致，JSON Schema 輸出到 schema/）。"""
from __future__ import annotations

from typing import Literal

from pydantic import BaseModel, ConfigDict, Field, field_validator, model_validator

# 缸體內部尺寸的支援範圍（公尺）：與 Unity 的 TankDimensions 外部尺寸範圍扣掉玻璃一致。
INNER_MIN = (0.284, 0.192, 0.184)
INNER_MAX = (1.784, 0.792, 0.784)


class Strict(BaseModel):
    model_config = ConfigDict(extra="forbid")


class Vec3(Strict):
    x: float
    y: float
    z: float


class Box01(Strict):
    """已校正的缸內正規化座標：左下為原點、y 向上。"""

    xMin: float = Field(ge=0.0, le=1.0)
    yMin: float = Field(ge=0.0, le=1.0)
    xMax: float = Field(ge=0.0, le=1.0)
    yMax: float = Field(ge=0.0, le=1.0)

    @model_validator(mode="after")
    def ordered(self) -> "Box01":
        if self.xMax <= self.xMin or self.yMax <= self.yMin:
            raise ValueError("邊界框的最大值必須大於最小值")
        return self


class TankInput(Strict):
    innerSizeM: Vec3
    frontCornersPx: list[list[float]] = Field(min_length=4, max_length=4, description="左上、右上、右下、左下（像素，y 向下）")
    waterLevel01: float = Field(ge=0.3, le=1.0)

    @field_validator("frontCornersPx")
    @classmethod
    def corners_are_points(cls, value: list[list[float]]) -> list[list[float]]:
        for point in value:
            if len(point) != 2:
                raise ValueError("每個缸角必須是 [x, y]")
        return value

    @model_validator(mode="after")
    def size_in_range(self) -> "TankInput":
        size = (self.innerSizeM.x, self.innerSizeM.y, self.innerSizeM.z)
        for axis, (value, low, high) in enumerate(zip(size, INNER_MIN, INNER_MAX, strict=False)):
            if not low - 1e-4 <= value <= high + 1e-4:
                raise ValueError(f"缸體內部尺寸 {'xyz'[axis]} = {value} 公尺超出支援範圍 {low}～{high}")
        return self


class Candidate(Strict):
    catalogId: str
    confidence: float = Field(ge=0.0, le=1.0)


class CountEstimate(Strict):
    min: int = Field(ge=1)
    max: int = Field(ge=1)
    suggested: int = Field(ge=1)

    @model_validator(mode="after")
    def ordered(self) -> "CountEstimate":
        if not self.min <= self.suggested <= self.max:
            raise ValueError("數量估計必須 min ≤ suggested ≤ max")
        return self


class DraftItem(Strict):
    draftId: str
    kind: Literal["fish", "plant", "hardscape"]
    match: Literal["identified", "approximate", "unknown"]
    candidates: list[Candidate] = Field(max_length=3)
    countEstimate: CountEstimate | None = None
    box01: Box01
    layerHint: Literal["front", "mid", "back"] | None = None
    attachedTo: str | None = None

    @model_validator(mode="after")
    def consistent(self) -> "DraftItem":
        if self.match != "unknown" and not self.candidates:
            raise ValueError("已辨識或近似的項目至少要有一個候選")
        if self.kind == "fish" and self.countEstimate is None:
            raise ValueError("魚必須有數量估計")
        return self


class SubstrateDraft(Strict):
    candidates: list[Candidate] = Field(min_length=1, max_length=3)
    frontDepthM: float = Field(ge=0.0, le=0.3)
    backDepthM: float = Field(ge=0.0, le=0.3)


class Look(Strict):
    colorTempK: float = Field(ge=1000, le=20000)
    intensity01: float = Field(ge=0.0, le=1.0)
    tannin01: float = Field(ge=0.0, le=1.0)
    turbidity01: float = Field(ge=0.0, le=1.0)


class DraftWarning(Strict):
    code: Literal["GLARE", "BLUR", "OCCLUSION", "LOW_LIGHT"]
    box01: Box01 | None = None


class Pipeline(Strict):
    serviceVersion: str
    visionModel: str
    promptVersion: str
    catalogVersion: str


class DraftInput(Strict):
    photoId: str
    tankInnerSizeM: Vec3
    frontCornersPx: list[list[float]]
    waterLevel01: float


class SceneDraft(Strict):
    draftVersion: Literal[1] = 1
    revision: int = 0
    pipeline: Pipeline
    input: DraftInput
    items: list[DraftItem]
    substrate: SubstrateDraft
    look: Look
    warnings: list[DraftWarning] = Field(default_factory=list)

    @model_validator(mode="after")
    def references(self) -> "SceneDraft":
        ids = [item.draftId for item in self.items]
        if len(ids) != len(set(ids)):
            raise ValueError("draftId 重複")
        for item in self.items:
            if item.attachedTo is not None and item.attachedTo not in ids:
                raise ValueError(f"{item.draftId} 的 attachedTo 指向不存在的項目 {item.attachedTo}")
        return self


class ModelOutput(Strict):
    """模型回傳的部分（服務再補上 pipeline 與 input）。"""

    items: list[DraftItem]
    substrate: SubstrateDraft
    look: Look
    warnings: list[DraftWarning] = Field(default_factory=list)

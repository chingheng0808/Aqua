"""mock 模型：依照片內容的雜湊回傳固定、合法的輸出，不需要連網；開發 Unity 流程與測試使用。

燈光與水色由照片的平均顏色粗估（色溫看紅藍比、亮度看平均亮度、單寧看黃色偏移），讓不同照片有不同結果。
"""
from __future__ import annotations

import hashlib

import cv2
import numpy as np

from .base import ModelRequest, ModelResult


class MockVisionModel:
    name = "mock"

    def recognize(self, request: ModelRequest) -> ModelResult:
        digest = hashlib.sha256(request.image_jpeg).digest()
        catalog = request.catalog

        def pick(kind: str, generic: bool, offset: int) -> str:
            options = sorted(i.catalogId for i in catalog.of_kind(kind, generic))
            return options[digest[offset] % len(options)]

        fish = pick("fish", False, 0)
        fish_generic = next((i.catalogId for i in catalog.of_kind("fish", True) if catalog.by_id[fish].taxonGroup == i.taxonGroup), fish)
        rock = pick("hardscape", True, 1)
        plant = pick("plant", False, 2)
        epiphyte = next((i.catalogId for i in catalog.of_kind("plant", False) if i.layer == "host"), plant)
        substrate = sorted(i.catalogId for i in catalog.of_kind("substrate", False))[0]
        count = 6 + digest[3] % 15

        image = cv2.imdecode(np.frombuffer(request.image_jpeg, np.uint8), cv2.IMREAD_COLOR)
        b, g, r = (float(v) / 255.0 for v in image.reshape(-1, 3).mean(axis=0))
        luminance = 0.2126 * r + 0.7152 * g + 0.0722 * b
        color_temp = float(np.clip(6500.0 * (1.0 + (b - r)), 4000.0, 10000.0))
        tannin = float(np.clip((r + g) * 0.5 - b, 0.0, 1.0))

        output = {
            "items": [
                {
                    "draftId": "f1", "kind": "fish", "match": "identified",
                    "candidates": [{"catalogId": fish, "confidence": 0.7}, {"catalogId": fish_generic, "confidence": 0.2}],
                    "countEstimate": {"min": max(1, count - 4), "max": count + 4, "suggested": count},
                    "box01": {"xMin": 0.18, "yMin": 0.42, "xMax": 0.86, "yMax": 0.8},
                },
                {
                    "draftId": "h1", "kind": "hardscape", "match": "approximate",
                    "candidates": [{"catalogId": rock, "confidence": 0.55}],
                    "box01": {"xMin": 0.3, "yMin": 0.08, "xMax": 0.66, "yMax": 0.62}, "layerHint": "mid",
                },
                {
                    "draftId": "p1", "kind": "plant", "match": "identified",
                    "candidates": [{"catalogId": plant, "confidence": 0.8}],
                    "box01": {"xMin": 0.05, "yMin": 0.08, "xMax": 0.28, "yMax": 0.7}, "layerHint": "back",
                },
                {
                    "draftId": "p2", "kind": "plant", "match": "identified",
                    "candidates": [{"catalogId": epiphyte, "confidence": 0.75}],
                    "box01": {"xMin": 0.44, "yMin": 0.2, "xMax": 0.52, "yMax": 0.3}, "attachedTo": "h1",
                },
                {
                    "draftId": "u1", "kind": "plant", "match": "unknown", "candidates": [],
                    "box01": {"xMin": 0.7, "yMin": 0.08, "xMax": 0.9, "yMax": 0.3}, "layerHint": "front",
                },
            ],
            "substrate": {"candidates": [{"catalogId": substrate, "confidence": 0.7}], "frontDepthM": 0.03, "backDepthM": 0.08},
            "look": {"colorTempK": round(color_temp), "intensity01": round(float(np.clip(luminance * 1.5, 0, 1)), 3),
                     "tannin01": round(tannin, 3), "turbidity01": 0.05},
            "warnings": [],
        }
        return ModelResult(output=output, input_tokens=0, output_tokens=0, cost_usd=0.0)

from __future__ import annotations

import io
import json

import numpy as np
import pytest
from fastapi.testclient import TestClient
from PIL import Image

from recognition.catalog import Catalog
from recognition.config import Settings, load_settings
from recognition.limits import Limits
from recognition.models.mock import MockVisionModel
from recognition.service import create_app

TOKEN = "test-token"


def make_photo(width: int = 1200, height: int = 800, exif: bool = False, fmt: str = "JPEG", seed: int = 1) -> bytes:
    """合成的魚缸照片：深色背景上一個綠色的「前玻璃」四邊形（透視歪斜），角落有紅點方便檢查校正。"""
    rng = np.random.default_rng(seed)
    image = np.full((height, width, 3), 20, np.uint8)
    corners = sample_corners(width, height)
    import cv2

    cv2.fillConvexPoly(image, np.asarray(corners, np.int32), (60, 140, 90))
    noise = rng.integers(0, 12, image.shape, dtype=np.uint8)
    image = cv2.add(image, noise)
    rgb = Image.fromarray(image[:, :, ::-1])
    buffer = io.BytesIO()
    if exif:
        info = Image.Exif()
        info[0x010F] = "TestCamera"  # Make
        rgb.save(buffer, format=fmt, exif=info.tobytes())
    else:
        rgb.save(buffer, format=fmt)
    return buffer.getvalue()


def sample_corners(width: int = 1200, height: int = 800) -> list[list[float]]:
    return [[0.12 * width, 0.1 * height], [0.9 * width, 0.14 * height], [0.86 * width, 0.88 * height], [0.1 * width, 0.92 * height]]


def tank_json(corners=None, size=(0.884, 0.437, 0.434), level=0.92) -> str:
    return json.dumps({"innerSizeM": {"x": size[0], "y": size[1], "z": size[2]},
                       "frontCornersPx": corners or sample_corners(), "waterLevel01": level})


@pytest.fixture
def settings() -> Settings:
    base = load_settings()
    return base.model_copy(update={"devTokens": [TOKEN], "dailyLimitPerPlayer": 3, "modelTimeoutSeconds": 2.0})


@pytest.fixture
def catalog(settings) -> Catalog:
    return Catalog.load(settings.catalog_file)


def build_client(settings, model=None, limits=None) -> TestClient:
    return TestClient(create_app(settings, model=model or MockVisionModel(), limits=limits))


@pytest.fixture
def client(settings) -> TestClient:
    return build_client(settings)


def post(client: TestClient, photo: bytes, tank: str | None = None, catalog_version: str = "2026.10.2", token: str | None = TOKEN):
    headers = {"Authorization": f"Bearer {token}"} if token else {}
    return client.post("/v1/recognize", headers=headers,
                       files={"photo": ("tank.jpg", photo, "image/jpeg")},
                       data={"tank": tank or tank_json(), "catalogVersion": catalog_version, "clientVersion": "test"})

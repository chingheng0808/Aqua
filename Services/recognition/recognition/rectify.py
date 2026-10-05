"""透視校正與座標轉換。

照片的座標是像素、y 向下；SceneDraft 的 box01 是校正後的缸內正規化座標、左下為原點、y 向上。
Gemini 的邊界框是 [ymin, xmin, ymax, xmax]，範圍 0–1000、y 向下。
"""
from __future__ import annotations

import cv2
import numpy as np

from .schemas import Box01


def is_convex_quad(corners: list[list[float]]) -> bool:
    """四角（左上、右上、右下、左下）依序構成凸四邊形，且面積不為零。"""
    points = np.asarray(corners, dtype=np.float64)
    signs = []
    for i in range(4):
        a, b, c = points[i], points[(i + 1) % 4], points[(i + 2) % 4]
        cross = (b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0])
        if abs(cross) < 1e-6:
            return False
        signs.append(cross > 0)
    return all(signs) or not any(signs)


def rectified_size(corners: list[list[float]], aspect: float, long_edge: int) -> tuple[int, int]:
    """校正圖的像素尺寸：寬高比取缸體前玻璃（寬 ÷ 水位以下的高），長邊不超過 long_edge。"""
    points = np.asarray(corners, dtype=np.float64)
    width = max(np.linalg.norm(points[1] - points[0]), np.linalg.norm(points[2] - points[3]))
    height = width / max(aspect, 1e-3)
    scale = min(1.0, long_edge / max(width, height))
    return max(2, int(round(width * scale))), max(2, int(round(height * scale)))


def homography(corners: list[list[float]], size: tuple[int, int]) -> np.ndarray:
    width, height = size
    source = np.asarray(corners, dtype=np.float32)
    target = np.asarray([[0, 0], [width - 1, 0], [width - 1, height - 1], [0, height - 1]], dtype=np.float32)
    return cv2.getPerspectiveTransform(source, target)


def rectify(image: np.ndarray, corners: list[list[float]], aspect: float, long_edge: int) -> np.ndarray:
    """把前玻璃四角拉成矩形並裁切到前玻璃範圍。"""
    size = rectified_size(corners, aspect, long_edge)
    return cv2.warpPerspective(image, homography(corners, size), size, flags=cv2.INTER_AREA)


def map_points(corners: list[list[float]], size: tuple[int, int], points: list[list[float]]) -> list[list[float]]:
    """原照片的像素點 → 校正圖的像素點。"""
    array = np.asarray(points, dtype=np.float32).reshape(-1, 1, 2)
    return cv2.perspectiveTransform(array, homography(corners, size)).reshape(-1, 2).tolist()


def pixels_to_box01(x_min: float, y_min: float, x_max: float, y_max: float, size: tuple[int, int]) -> Box01:
    """校正圖的像素框（y 向下）→ box01（y 向上）。"""
    width, height = size
    clamp = lambda v: min(1.0, max(0.0, v))
    return Box01(
        xMin=clamp(x_min / width),
        xMax=clamp(x_max / width),
        yMin=clamp(1.0 - y_max / height),
        yMax=clamp(1.0 - y_min / height),
    )


def gemini_to_box01(box: list[float]) -> Box01:
    """Gemini 的 [ymin, xmin, ymax, xmax]（0–1000、y 向下）→ box01（y 向上）。"""
    y_min, x_min, y_max, x_max = box
    clamp = lambda v: min(1.0, max(0.0, v))
    return Box01(xMin=clamp(x_min / 1000.0), xMax=clamp(x_max / 1000.0), yMin=clamp(1.0 - y_max / 1000.0), yMax=clamp(1.0 - y_min / 1000.0))

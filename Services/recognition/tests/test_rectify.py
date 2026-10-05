from __future__ import annotations

import numpy as np
import pytest

from recognition.rectify import gemini_to_box01, is_convex_quad, map_points, pixels_to_box01, rectified_size, rectify


def test_corners_map_to_rectangle():
    corners = [[100, 80], [900, 120], [880, 700], [90, 740]]
    size = rectified_size(corners, aspect=2.0, long_edge=1600)
    mapped = map_points(corners, size, corners)
    width, height = size
    expected = [[0, 0], [width - 1, 0], [width - 1, height - 1], [0, height - 1]]
    assert np.allclose(mapped, expected, atol=1e-3)
    assert abs(width / height - 2.0) < 0.01


def test_rectify_produces_front_glass_rectangle():
    import cv2

    image = np.zeros((800, 1000, 3), np.uint8)
    corners = [[100, 80], [900, 120], [880, 700], [90, 740]]
    cv2.fillConvexPoly(image, np.asarray(corners, np.int32), (255, 255, 255))
    out = rectify(image, corners, aspect=2.0, long_edge=800)
    # 校正後幾乎整張都是前玻璃（白色），邊緣也是。
    assert out.mean() > 240
    assert out[2, 2].mean() > 200 and out[-3, -3].mean() > 200


def test_long_edge_is_limited():
    corners = [[0, 0], [4000, 0], [4000, 1000], [0, 1000]]
    width, height = rectified_size(corners, aspect=4.0, long_edge=1600)
    assert max(width, height) <= 1600


def test_convexity():
    assert is_convex_quad([[0, 0], [10, 0], [10, 10], [0, 10]])
    assert not is_convex_quad([[0, 0], [10, 10], [10, 0], [0, 10]])
    assert not is_convex_quad([[0, 0], [5, 0], [10, 0], [0, 10]])


def test_pixel_box_to_box01_flips_y():
    box = pixels_to_box01(100, 50, 300, 150, (400, 200))
    assert (box.xMin, box.xMax) == (0.25, 0.75)
    assert box.yMin == pytest.approx(0.25) and box.yMax == pytest.approx(0.75)


def test_gemini_box_conversion():
    # Gemini：[ymin, xmin, ymax, xmax]，0–1000，y 向下
    box = gemini_to_box01([100, 200, 400, 900])
    assert (box.xMin, box.xMax) == (0.2, 0.9)
    assert box.yMin == pytest.approx(0.6) and box.yMax == pytest.approx(0.9)

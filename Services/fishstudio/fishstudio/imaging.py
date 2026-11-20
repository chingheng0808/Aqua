"""影像處理：參考照片正規化、魚體遮罩與兩張建模圖的檢查（與 fish-kit 相同的背景差判斷）。"""
from __future__ import annotations

import io
from dataclasses import dataclass
from pathlib import Path

import numpy as np
from PIL import Image, ImageOps

try:  # HEIC／HEIF
    from pillow_heif import register_heif_opener

    register_heif_opener()
except ImportError:  # pragma: no cover
    pass

BG_THRESHOLD = 22.0  # 與 head_rig.fish_mask 相同（0–255）


def normalized_jpeg(path: Path, long_edge: int = 1024, quality: int = 88) -> bytes:
    """轉正、縮圖、移除 EXIF，輸出 JPEG（送給模型的參考圖；原檔不變）。"""
    with Image.open(path) as image:
        image = ImageOps.exif_transpose(image).convert("RGB")
        image.thumbnail((long_edge, long_edge), Image.Resampling.LANCZOS)
        buffer = io.BytesIO()
        image.save(buffer, format="JPEG", quality=quality)
        return buffer.getvalue()


def load_rgb(data: bytes) -> np.ndarray:
    with Image.open(io.BytesIO(data)) as image:
        return np.asarray(image.convert("RGB")).astype(np.float32)


def to_png(data: bytes, size: tuple[int, int] | None = None) -> bytes:
    with Image.open(io.BytesIO(data)) as image:
        image = image.convert("RGB")
        if size and image.size != size:
            image = image.resize(size, Image.Resampling.LANCZOS)
        buffer = io.BytesIO()
        image.save(buffer, format="PNG")
        return buffer.getvalue()


def background(rgb: np.ndarray, border: int = 12) -> tuple[np.ndarray, float]:
    edge = np.concatenate([rgb[:border].reshape(-1, 3), rgb[-border:].reshape(-1, 3),
                           rgb[:, :border].reshape(-1, 3), rgb[:, -border:].reshape(-1, 3)])
    return np.median(edge, 0), float(np.linalg.norm(edge - np.median(edge, 0), axis=-1).mean())


def largest_component(mask: np.ndarray) -> np.ndarray:
    from scipy import ndimage  # noqa: PLC0415

    labels, count = ndimage.label(mask)
    if count == 0:
        return mask
    sizes = ndimage.sum(mask, labels, range(1, count + 1))
    return ndimage.binary_fill_holes(labels == 1 + int(np.argmax(sizes)))


def fish_mask(rgb: np.ndarray) -> np.ndarray:
    bg, _ = background(rgb)
    return largest_component(np.linalg.norm(rgb - bg, axis=-1) > BG_THRESHOLD)


@dataclass
class Extent:
    x0: int
    x1: int
    y0: int
    y1: int

    @property
    def width(self) -> int:
        return self.x1 - self.x0 + 1


def extent(mask: np.ndarray) -> Extent:
    ys, xs = np.nonzero(mask)
    return Extent(int(xs.min()), int(xs.max()), int(ys.min()), int(ys.max()))


def check_reference(rgb: np.ndarray, expected_bg: str) -> list[str]:
    """展鰭參考圖的硬性條件；回傳問題清單（空代表合格）。"""
    problems = []
    h, w = rgb.shape[:2]
    if w / h < 1.5:
        problems.append(f"不是橫幅圖片（{w}×{h}）")
    bg, noise = background(rgb)
    if noise > 12:
        problems.append("背景不是單一純色")
    target = np.array([int(expected_bg[i:i + 2], 16) for i in (1, 3, 5)], np.float32)
    if np.linalg.norm(bg - target) > 40:
        problems.append(f"背景顏色與要求的 {expected_bg} 差太多")
    mask = fish_mask(rgb)
    if mask.sum() < 0.03 * h * w:
        problems.append("找不到夠大的魚")
        return problems
    box = extent(mask)
    if box.x0 <= 2 or box.y0 <= 2 or box.x1 >= w - 3 or box.y1 >= h - 3:
        problems.append("魚被畫面邊緣裁切")
    if not 0.55 <= box.width / w <= 0.97:
        problems.append(f"魚的寬度占畫面 {box.width / w:.0%}，應約 85%")
    # 頭朝左：前 1/4 的高度通常小於中段；只作為參考，不硬性判斷。
    return problems


def check_alignment(ref: np.ndarray, nofins: np.ndarray) -> tuple[list[str], dict]:
    """去鰭圖必須與展鰭圖同框：身體完全落在原魚形內、口與尾柄位置不變、確實移除了鰭。"""
    problems = []
    if ref.shape != nofins.shape:
        problems.append("兩張圖尺寸不同")
        return problems, {}
    full = fish_mask(ref)
    body = fish_mask(nofins)
    inside = float((body & full).sum() / max(body.sum(), 1))
    ratio = float(body.sum() / max(full.sum(), 1))
    a, b = extent(full), extent(body)
    snout_shift = abs(a.x0 - b.x0) / a.width
    metrics = dict(inside=round(inside, 4), bodyRatio=round(ratio, 4), snoutShift=round(snout_shift, 4),
                   bodyLengthRatio=round(b.width / a.width, 4))
    if inside < 0.96:
        problems.append(f"去鰭後的魚身有 {1 - inside:.1%} 落在原魚形外（構圖或位置被改變）")
    if snout_shift > 0.02:
        problems.append(f"吻端位置移動了魚長的 {snout_shift:.1%}")
    if ratio > 0.97:
        problems.append("去鰭圖與原圖幾乎相同（鰭沒有被移除）")
    if ratio < 0.35 or b.width / a.width < 0.55:
        problems.append("去鰭後的魚身太小（可能連身體一起被改掉）")
    return problems, metrics


def crop_box(mask: np.ndarray, frac: tuple[float, float], pad: float = 0.03) -> tuple[int, int, int, int]:
    """沿魚長 frac 區間（口端=0）的裁切框，含上下全部魚形。"""
    box = extent(mask)
    x0 = int(box.x0 + frac[0] * box.width)
    x1 = int(box.x0 + frac[1] * box.width)
    cols = mask[:, x0:x1 + 1].any(1)
    rows = np.flatnonzero(cols)
    p = int(pad * box.width)
    h, w = mask.shape
    return max(0, x0 - p), max(0, int(rows.min()) - p), min(w, x1 + p), min(h, int(rows.max()) + p)

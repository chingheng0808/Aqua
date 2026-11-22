"""桌面快照顏色回歸驗證：原生預覽與 Unity 參考畫面在缸內中央的平均顏色須接近。

用法：python3 scripts/verify-snapshot-colors.py <快照資料夾> [helper 執行檔]
快照資料夾可由 Player `--wallpaper-validate <dir>` 或編輯器 Aquarium/Wallpaper/Export Current Scene 產生。
原生背景不重現 Unity 的燈光與水中散射；匯出時以 ID 畫面校正魚與水草的色調，未校正時兩者差距可達 15% 以上。
"""
import subprocess
import sys
import tempfile
from pathlib import Path

import numpy as np
from PIL import Image

TOLERANCE = 0.05


def mean(image, box):
    return np.asarray(image.crop(box), dtype=float).reshape(-1, 3).mean(0) / 255


def main():
    snapshot = Path(sys.argv[1]).resolve()
    root = Path(__file__).resolve().parents[1]
    helper = Path(sys.argv[2]) if len(sys.argv) > 2 else root / "dist/MyAquaWallpaper.app/Contents/MacOS/MyAquaWallpaper"
    with tempfile.TemporaryDirectory() as temporary:
        preview = Path(temporary) / "native.png"
        subprocess.run([str(helper), "--scene", str(snapshot), "--render-preview", str(preview), "--preview-time", "5",
                        "--state-directory", str(Path(temporary) / "state")], check=True, capture_output=True)
        reference = Image.open(snapshot / "reference.png").convert("RGB")
        native = Image.open(preview).convert("RGB").resize(reference.size)
    width, height = reference.size
    box = (int(width * .3), int(height * .35), int(width * .7), int(height * .6))
    expected, actual = mean(reference, box), mean(native, box)
    difference = float(np.abs(expected - actual).max())
    print(f"reference={expected.round(3)} native={actual.round(3)} max difference={difference:.3f}")
    if difference > TOLERANCE:
        print(f"FAIL: 原生預覽與 Unity 參考畫面相差超過 {TOLERANCE}")
        sys.exit(1)
    print("PASS")


if __name__ == "__main__":
    main()

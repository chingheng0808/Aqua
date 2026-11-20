from __future__ import annotations

import json
import shutil

import numpy as np
import pytest

from fishstudio.build import PROJECT_ROOT, BuildError, build_model, find_blender, fishgen_species, stem_for
from fishstudio.species import load_folder

HARLEQUIN = PROJECT_ROOT / "fish-kit/making/myFish/正三角燈"
UNITY_MOTION = PROJECT_ROOT / "Assets/_Project/Art/Models/Fish/HarlequinRasbora/HarlequinRasbora.motion.json"


def test_stem_and_species_config():
    assert stem_for("neon_tetra") == "NeonTetra"
    meta = load_folder(HARLEQUIN).meta
    config = fishgen_species(meta)
    assert config["length"] == pytest.approx(0.04) and config["width"] == pytest.approx(0.36)
    assert config["tight_body"] is True  # 淺灰背景


def test_missing_reference_images_fail_fast(tmp_path):
    meta = load_folder(HARLEQUIN).meta
    with pytest.raises(BuildError, match="缺少建模圖片"):
        build_model(meta, tmp_path, tmp_path / "w", tmp_path / "o", blender="/nonexistent")


def _blender_available() -> bool:
    try:
        find_blender()
        return True
    except BuildError:
        return False


@pytest.mark.skipif(not _blender_available() or not UNITY_MOTION.exists(), reason="需要 Blender 與正三角燈原始資料")
def test_rebuild_harlequin_matches_shipped_motion(tmp_path):
    ref = tmp_path / "refs"
    ref.mkdir()
    for name in ["harlequin_rasbora.png", "harlequin_rasbora_nofins.png", "harlequin_rasbora_pect.json", "harlequin_rasbora_eye.json"]:
        shutil.copy2(HARLEQUIN / "model" / name, ref / name)
    result = build_model(load_folder(HARLEQUIN).meta, ref, tmp_path / "work", tmp_path / "out", previews=False)
    assert result.stats["length_m"] == pytest.approx(0.04, abs=1e-6)
    built = json.loads((tmp_path / "out/HarlequinRasbora.motion.json").read_text())
    shipped = json.loads(UNITY_MOTION.read_text())
    assert built["schemaVersion"] == 1

    def as_array(data, key):
        return np.array([list(v.values()) for v in data[key]])

    rig = as_array(shipped, "rig")
    np.testing.assert_allclose(as_array(built, "rig"), rig, atol=1e-6)
    # 魚身與各鰭（部位 0–5）頂點與 UV 應與已出貨版本一致；眼球網格的頂點順序不同，只比對中心。
    keep = rig[:, 0] < 5.5
    np.testing.assert_allclose(as_array(built, "vertices")[keep], as_array(shipped, "vertices")[keep], atol=1e-7)
    np.testing.assert_allclose(as_array(built, "uv")[keep], as_array(shipped, "uv")[keep], atol=1e-6)
    eyes = ~keep
    np.testing.assert_allclose(as_array(built, "vertices")[eyes].mean(0), as_array(shipped, "vertices")[eyes].mean(0), atol=1e-6)
    assert (tmp_path / "out/HarlequinRasbora_Albedo.png").stat().st_size > 0

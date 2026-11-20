from __future__ import annotations

import json

from eval.run_eval import iou, match, run

from .conftest import make_photo, sample_corners


def box(x0, y0, x1, y1):
    return {"xMin": x0, "yMin": y0, "xMax": x1, "yMax": y1}


def test_iou_and_matching():
    assert iou(box(0, 0, 1, 1), box(0, 0, 1, 1)) == 1.0
    assert iou(box(0, 0, 0.5, 1), box(0.5, 0, 1, 1)) == 0.0
    labels = [{"labelId": "l1", "kind": "fish", "box01": box(0.1, 0.1, 0.4, 0.4)}, {"labelId": "l2", "kind": "fish", "box01": box(0.6, 0.6, 0.9, 0.9)}]
    predictions = [{"draftId": "a", "kind": "fish", "box01": box(0.62, 0.6, 0.9, 0.88)}, {"draftId": "b", "kind": "fish", "box01": box(0.1, 0.12, 0.4, 0.4)},
                   {"draftId": "c", "kind": "plant", "box01": box(0.1, 0.1, 0.4, 0.4)}]
    pairs = {(lab["labelId"], p["draftId"]) for lab, p, _ in match(labels, predictions)}
    assert pairs == {("l1", "b"), ("l2", "a")}


def test_report_with_mock(tmp_path):
    photos = tmp_path / "photos"
    photos.mkdir()
    (photos / "a.jpg").write_bytes(make_photo(seed=11))
    label = {
        "labelVersion": 1, "photo": "a.jpg", "license": {"provider": "test", "date": "2026-10-06", "evaluationUse": True}, "tags": [],
        "tank": {"innerSizeM": {"x": 0.884, "y": 0.437, "z": 0.434}, "frontCornersPx": sample_corners(), "waterLevel01": 0.92},
        "items": [
            {"labelId": "l1", "kind": "fish", "catalogId": "fish.neon_tetra", "count": 12, "box01": box(0.18, 0.42, 0.86, 0.8), "layer": "mid", "attachedTo": ""},
            {"labelId": "l2", "kind": "fish", "catalogId": "", "count": 1, "box01": box(0.05, 0.85, 0.15, 0.95), "layer": "mid", "attachedTo": ""},
        ],
        "substrate": {"catalogId": "substrate.aquasoil.dark", "frontDepthM": 0.03, "backDepthM": 0.08},
        "look": {"colorTempK": 7000, "intensity01": 0.75, "tannin01": 0.1, "turbidity01": 0.05},
    }
    (photos / "a.label.json").write_text(json.dumps(label), encoding="utf-8")
    # 沒有使用許可的照片被略過
    (photos / "b.jpg").write_bytes(make_photo(seed=12))
    (photos / "b.label.json").write_text(json.dumps({**label, "photo": "b.jpg", "license": {"evaluationUse": False}}), encoding="utf-8")
    summary, report = run(photos, "mock", None, "recognize-v1", tmp_path / "reports", tmp_path / "cache")
    assert summary["photos"] == 1 and summary["validDrafts"] == 1 and summary["firstPassRate"] == 1.0
    assert summary["meanIoU"] is not None and summary["recall"] > 0
    assert summary["unsupportedIdentified"] == 0
    text = report.read_text(encoding="utf-8")
    assert "物種 Top-3 準確率" in text and "a.jpg" in text and "b.jpg" not in text
    assert (tmp_path / "reports" / (report.stem + ".json")).exists()

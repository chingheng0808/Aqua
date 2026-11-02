"""Gemini 模型的重播測試：以錄製的回應取代網路呼叫。"""
from __future__ import annotations

import json
from pathlib import Path

import pytest

from recognition.models.base import ModelError, ModelRequest
from recognition.models.gemini import GeminiVisionModel, _model_error_message
from recognition.prompt import build_prompt
from recognition.schemas import SceneDraft, TankInput
from recognition.validation import validate_output

from .conftest import build_client, make_photo, post, sample_corners

REPLAYS = Path(__file__).parent / "replays"


class Replay:
    """依序回傳錄製的回應，並記下每次的提示。"""

    def __init__(self, *texts: str):
        self.texts = list(texts)
        self.prompts: list[str] = []

    def __call__(self, image: bytes, prompt: str):
        self.prompts.append(prompt)
        return self.texts[min(len(self.prompts) - 1, len(self.texts) - 1)], 2500, 600


def valid_text() -> str:
    return (REPLAYS / "valid.json").read_text(encoding="utf-8")


def tank() -> TankInput:
    return TankInput.model_validate({"innerSizeM": {"x": 0.884, "y": 0.437, "z": 0.434}, "frontCornersPx": sample_corners(), "waterLevel01": 0.92})


def gemini_settings(settings):
    return settings.model_copy(update={"visionModel": "gemini"})


def test_valid_replay_is_converted_and_post_processed(settings, catalog):
    model = GeminiVisionModel(gemini_settings(settings), generate=Replay(valid_text()))
    result = model.recognize(ModelRequest(b"jpeg", (100, 50), tank(), catalog))
    output, errors = validate_output(result.output, catalog)
    assert output is not None, errors
    items = {i.draftId: i for i in output.items}
    # [ymin, xmin, ymax, xmax] 0–1000、y 向下 → box01（y 向上）
    assert items["f1"].box01.xMin == pytest.approx(0.18) and items["f1"].box01.yMin == pytest.approx(0.42) and items["f1"].box01.yMax == pytest.approx(0.8)
    # 只有一個低信心候選的 identified → approximate
    assert items["p2"].match == "approximate"
    # 反光區域內的項目信心值降低（u1 沒有候選，f1 不在區域內）
    assert items["f1"].candidates[0].confidence == pytest.approx(0.62)
    assert items["u1"].match == "unknown" and not items["u1"].candidates
    assert output.warnings[0].code == "GLARE" and output.warnings[0].box01 is not None
    assert result.input_tokens == 2500 and result.output_tokens == 600
    assert result.cost_usd == pytest.approx(2500 / 1e6 * settings.inputUsdPerMTok + 600 / 1e6 * settings.outputUsdPerMTok)


def test_warning_area_lowers_confidence(settings, catalog):
    data = json.loads(valid_text())
    data["warnings"] = [{"code": "BLUR", "box_2d": [150, 150, 650, 900]}]
    model = GeminiVisionModel(gemini_settings(settings), generate=Replay(json.dumps(data)))
    output, _ = validate_output(model.recognize(ModelRequest(b"jpeg", (100, 50), tank(), catalog)).output, catalog)
    fish = next(i for i in output.items if i.draftId == "f1")
    assert fish.candidates[0].confidence == pytest.approx(0.62 * 0.7)


def test_generic_identified_is_downgraded(settings, catalog):
    data = json.loads(valid_text())
    data["items"][1]["match"] = "identified"
    model = GeminiVisionModel(gemini_settings(settings), generate=Replay(json.dumps(data)))
    output, errors = validate_output(model.recognize(ModelRequest(b"jpeg", (100, 50), tank(), catalog)).output, catalog)
    assert output is not None, errors
    assert next(i for i in output.items if i.draftId == "h1").match == "approximate"


def test_prompt_contains_catalog_rules_and_tank(settings, catalog):
    prompt = build_prompt(settings.promptVersion, tank(), catalog, ["items[0]: catalogId「fish.x」不在目錄中"])
    for item in catalog.items:
        assert item.catalogId in prompt
    for word in ("identified", "approximate", "unknown", "GLARE", "LOW_LIGHT", "attachedTo", "countEstimate", "88 cm", "92%"):
        assert word in prompt
    assert "fish.x" in prompt and "previous answer was rejected" in prompt


def end_to_end(settings, replay):
    model = GeminiVisionModel(gemini_settings(settings), generate=replay)
    return post(build_client(gemini_settings(settings), model=model), make_photo())


def test_end_to_end_valid(settings, catalog):
    replay = Replay(valid_text())
    response = end_to_end(settings, replay)
    assert response.status_code == 200, response.text
    draft = SceneDraft.model_validate(response.json()["draft"])
    assert draft.pipeline.visionModel == settings.geminiModelId and draft.pipeline.promptVersion == "recognize-v1"
    assert len(replay.prompts) == 1


def test_invalid_id_then_fixed(settings):
    bad = json.loads(valid_text())
    bad["items"][0]["candidates"][0]["catalogId"] = "fish.cardinal_tetra"
    replay = Replay(json.dumps(bad), valid_text())
    assert end_to_end(settings, replay).status_code == 200
    assert len(replay.prompts) == 2 and "fish.cardinal_tetra" in replay.prompts[1]


def test_invalid_twice_is_502(settings):
    bad = json.loads(valid_text())
    bad["items"][0]["candidates"][0]["catalogId"] = "fish.cardinal_tetra"
    replay = Replay(json.dumps(bad))
    response = end_to_end(settings, replay)
    assert response.status_code == 502 and response.json()["error"] == "INVALID_MODEL_OUTPUT"
    assert len(replay.prompts) == 2


def test_malformed_json_then_fixed(settings):
    replay = Replay("not json at all", valid_text())
    assert end_to_end(settings, replay).status_code == 200
    assert "JSON" in replay.prompts[1]


def test_missing_key_is_model_error(settings, catalog, monkeypatch):
    monkeypatch.delenv("GEMINI_API_KEY", raising=False)
    model = GeminiVisionModel(gemini_settings(settings))
    with pytest.raises(ModelError):
        model.recognize(ModelRequest(make_photo(), (100, 50), tank(), catalog))
    response = post(build_client(gemini_settings(settings), model=model), make_photo())
    assert response.status_code == 502 and response.json()["error"] == "MODEL_ERROR"


@pytest.mark.parametrize(("code", "status", "message", "expected"), [
    (400, "INVALID_ARGUMENT", "API key not valid", "金鑰無效"),
    (403, "PERMISSION_DENIED", "forbidden", "拒絕存取"),
    (429, "RESOURCE_EXHAUSTED", "quota", "配額"),
    (503, "UNAVAILABLE", "upstream", "暫時無法使用"),
])
def test_sdk_errors_are_actionable_without_echoing_details(code, status, message, expected):
    class SdkError(Exception):
        pass

    error = SdkError("must-not-be-returned")
    error.code, error.status, error.message = code, status, message
    text = _model_error_message(error)
    assert expected in text and "must-not-be-returned" not in text and message not in text

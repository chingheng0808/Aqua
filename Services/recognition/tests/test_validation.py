from __future__ import annotations

from recognition.models.base import ModelRequest
from recognition.models.mock import MockVisionModel
from recognition.schemas import TankInput
from recognition.validation import validate_output

from .conftest import make_photo, sample_corners


def mock_output(catalog):
    tank = TankInput.model_validate({"innerSizeM": {"x": 0.884, "y": 0.437, "z": 0.434}, "frontCornersPx": sample_corners(), "waterLevel01": 0.92})
    return MockVisionModel().recognize(ModelRequest(make_photo(), (100, 50), tank, catalog)).output


def test_mock_output_is_valid(catalog):
    output, errors = validate_output(mock_output(catalog), catalog)
    assert output is not None, errors


def test_unknown_and_wrong_kind_ids(catalog):
    raw = mock_output(catalog)
    raw["items"][0]["candidates"][0]["catalogId"] = "fish.cardinal_tetra"
    raw["items"][1]["candidates"][0]["catalogId"] = "plant.rotala"
    _, errors = validate_output(raw, catalog)
    assert any("fish.cardinal_tetra" in e for e in errors)
    assert any("plant.rotala" in e and "hardscape" in e for e in errors)


def test_generic_cannot_be_identified(catalog):
    raw = mock_output(catalog)
    raw["items"][0]["candidates"] = [{"catalogId": "fish.tetra.small.generic", "confidence": 0.8}]
    raw["items"][0]["match"] = "identified"
    _, errors = validate_output(raw, catalog)
    assert any("approximate" in e for e in errors)


def test_schema_errors(catalog):
    raw = mock_output(catalog)
    raw["items"][0]["box01"] = {"xMin": 0.5, "yMin": 0.2, "xMax": 0.4, "yMax": 0.6}
    raw["items"][1]["attachedTo"] = "nope"
    output, errors = validate_output(raw, catalog)
    assert output is None and errors

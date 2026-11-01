from __future__ import annotations

import base64
import copy
import io
import logging
import time

from PIL import Image

from recognition.limits import Limits
from recognition.models.base import ModelError, ModelResult
from recognition.models.mock import MockVisionModel
from recognition.schemas import SceneDraft

from .conftest import TOKEN, build_client, make_photo, post, tank_json


def test_success_returns_valid_draft_and_preview(client, catalog):
    response = post(client, make_photo())
    assert response.status_code == 200, response.text
    body = response.json()
    draft = SceneDraft.model_validate(body["draft"])
    assert draft.pipeline.catalogVersion == catalog.version
    assert draft.input.photoId.startswith("local-")
    for item in draft.items:
        for candidate in item.candidates:
            assert candidate.catalogId in catalog.by_id
    preview = Image.open(io.BytesIO(base64.b64decode(body["rectifiedPreview"])))
    assert preview.format == "JPEG"
    # 寬高比是缸寬 ÷ 缸高
    assert abs(preview.width / preview.height - 0.884 / 0.437) < 0.02


def test_mock_is_deterministic(client):
    photo = make_photo(seed=7)
    a = post(client, photo).json()["draft"]
    b = post(client, photo).json()["draft"]
    assert a == b


def test_unauthorized(client):
    assert post(client, make_photo(), token=None).status_code == 401
    assert post(client, make_photo(), token="wrong").status_code == 401


def test_rate_limit(client):
    for _ in range(3):
        assert post(client, make_photo()).status_code == 200
    response = post(client, make_photo())
    assert response.status_code == 429
    assert response.json()["error"] == "RATE_LIMITED"


def test_budget_limit(settings):
    class Costly(MockVisionModel):
        def recognize(self, request):
            result = super().recognize(request)
            result.cost_usd = 0.6
            return result

    # 預扣 0.02、實際 0.6：第二次時已花 0.6（+0.02 ≤ 1），第三次時已花 1.2，超過預算。
    client = build_client(settings, model=Costly(), limits=Limits(daily_limit=100, daily_budget_usd=1.0))
    assert post(client, make_photo()).status_code == 200
    assert post(client, make_photo()).status_code == 200
    assert post(client, make_photo()).status_code == 429


def test_input_errors_do_not_consume_quota(client):
    for _ in range(5):
        assert post(client, make_photo(), catalog_version="1999.01.1").status_code == 400
    assert post(client, make_photo()).status_code == 200


def test_payload_too_large(settings):
    small = settings.model_copy(update={"maxUploadBytes": 50_000})
    assert post(build_client(small), make_photo(2000, 1500)).status_code == 413


def test_bad_inputs(client):
    assert post(client, make_photo(fmt="PNG")).json()["error"] == "INVALID_PHOTO"
    assert post(client, b"not an image").status_code == 400
    assert post(client, make_photo(2400, 1200)).json()["error"] == "PHOTO_TOO_LARGE"
    assert post(client, make_photo(), catalog_version="1999.01.1").json()["error"] == "CATALOG_MISMATCH"
    # 缸角不是凸四邊形（右上與右下對調）
    twisted = [[144, 80], [1032, 704], [1080, 112], [120, 736]]
    assert post(client, make_photo(), tank=tank_json(corners=twisted)).json()["error"] == "INVALID_CORNERS"
    assert post(client, make_photo(), tank=tank_json(corners=[[-5, 0], [10, 0], [10, 10], [0, 10]])).json()["error"] == "INVALID_CORNERS"
    # 尺寸超出支援範圍（填了公分）與水位
    assert post(client, make_photo(), tank=tank_json(size=(90, 45, 45))).json()["error"] == "INVALID_TANK"
    assert post(client, make_photo(), tank=tank_json(level=1.5)).json()["error"] == "INVALID_TANK"
    assert post(client, make_photo(), tank="{not json").json()["error"] == "INVALID_TANK"


def test_exif_is_accepted_and_reported_only_as_flag(client, caplog):
    caplog.set_level(logging.INFO, logger="recognition")
    assert post(client, make_photo(exif=True)).status_code == 200
    assert '"exifRemoved": true' in caplog.text


def test_model_error_is_502(settings):
    class Failing:
        name = "failing"

        def recognize(self, request):
            raise ModelError("upstream 500")

    response = post(build_client(settings, model=Failing()), make_photo())
    assert response.status_code == 502 and response.json()["error"] == "MODEL_ERROR"


def test_invalid_output_retries_once_then_502(settings):
    class Invalid:
        name = "invalid"
        calls = 0

        def recognize(self, request):
            Invalid.calls += 1
            return ModelResult(output={"items": [], "substrate": {"candidates": [{"catalogId": "fish.neon_tetra", "confidence": 1}],
                                                                  "frontDepthM": 0.03, "backDepthM": 0.08},
                                       "look": {"colorTempK": 7000, "intensity01": 0.5, "tannin01": 0, "turbidity01": 0}})

    response = post(build_client(settings, model=Invalid()), make_photo())
    assert response.status_code == 502 and response.json()["error"] == "INVALID_MODEL_OUTPUT"
    assert Invalid.calls == 2


def test_second_attempt_receives_errors_and_can_succeed(settings):
    class FixesOnRetry(MockVisionModel):
        seen = []

        def recognize(self, request):
            FixesOnRetry.seen.append(list(request.previous_errors))
            result = super().recognize(request)
            if not request.previous_errors:
                result.output["items"][0]["candidates"][0]["catalogId"] = "fish.does_not_exist"
            return result

    assert post(build_client(settings, model=FixesOnRetry()), make_photo()).status_code == 200
    assert FixesOnRetry.seen[0] == [] and any("fish.does_not_exist" in e for e in FixesOnRetry.seen[1])


def test_timeout_is_504(settings):
    class Slow(MockVisionModel):
        def recognize(self, request):
            time.sleep(3)
            return super().recognize(request)

    fast = settings.model_copy(update={"modelTimeoutSeconds": 0.5})
    assert post(build_client(fast, model=Slow()), make_photo()).status_code == 504


def test_duplicate_draft_id_retries_and_can_succeed(settings):
    class DuplicateThenFixed(MockVisionModel):
        seen = []

        def recognize(self, request):
            self.seen.append(list(request.previous_errors))
            result = super().recognize(request)
            if len(self.seen) == 1:
                result.output["items"].append(copy.deepcopy(result.output["items"][0]))
            return result

    model = DuplicateThenFixed()
    response = post(build_client(settings, model=model), make_photo())
    assert response.status_code == 200
    assert len(model.seen) == 2 and any("draftId" in error for error in model.seen[1])
    SceneDraft.model_validate(response.json()["draft"])


def test_duplicate_draft_id_twice_returns_502(settings):
    class AlwaysDuplicate(MockVisionModel):
        calls = 0

        def recognize(self, request):
            self.calls += 1
            result = super().recognize(request)
            result.output["items"].append(copy.deepcopy(result.output["items"][0]))
            return result

    model = AlwaysDuplicate()
    response = post(build_client(settings, model=model), make_photo())
    assert response.status_code == 502
    assert response.json()["error"] == "INVALID_MODEL_OUTPUT"
    assert "draftId" in response.json()["message"] and model.calls == 2


def test_logs_contain_no_image_data(client, caplog):
    caplog.set_level(logging.DEBUG)
    photo = make_photo(seed=3)
    response = post(client, photo)
    assert response.status_code == 200
    preview = response.json()["rectifiedPreview"]
    text = caplog.text
    assert base64.b64encode(photo)[:64].decode() not in text
    assert preview[:64] not in text
    assert TOKEN not in text
    assert max((len(line) for line in text.splitlines()), default=0) < 600


def test_health(client, catalog):
    assert client.get("/healthz").json() == {"status": "ok", "catalogVersion": catalog.version, "visionModel": "mock"}

from __future__ import annotations

import json

from fastapi.testclient import TestClient

from fishstudio.jobs import JobStore, Runner, Step, StepFailed
from fishstudio.ledger import Ledger
from fishstudio.service import create_app
from fishstudio.steps import default_steps, model_dir_writable
from tests.conftest import TOKEN
from tests.test_species import make_folder

AUTH = {"Authorization": f"Bearer {TOKEN}"}


def test_requires_token(settings):
    client = TestClient(create_app(settings, start_runner=False))
    assert client.get("/v1/jobs").status_code == 401
    assert client.get("/v1/jobs", headers={"Authorization": "Bearer nope"}).status_code == 401
    assert client.get("/healthz").status_code == 200


def test_job_lifecycle_and_validation(settings):
    make_folder(settings.my_fish_root.parent / "myFish")
    app = create_app(settings, steps=[Step("validate", default_steps()[0].run)], start_runner=False)
    client = TestClient(app)
    assert client.post("/v1/jobs", json={"folder": "../etc"}, headers=AUTH).status_code == 400
    assert client.post("/v1/jobs", json={"folder": "不存在"}, headers=AUTH).status_code == 404
    job = client.post("/v1/jobs", json={"folder": "測試魚"}, headers=AUTH).json()
    assert client.post("/v1/jobs", json={"folder": "測試魚"}, headers=AUTH).status_code == 409
    done = app.state.runner.run_job(job["id"])
    assert done.status == "ready" and done.completed == ["validate"]
    body = client.get(f"/v1/jobs/{job['id']}", headers=AUTH).json()
    assert body["costCapTwd"] == settings.costCapTwd and body["costTwd"] == 0


def test_invalid_folder_fails_with_reason(settings):
    folder = make_folder(settings.my_fish_root)
    (folder / "images" / "SOURCES.json").unlink()
    app = create_app(settings, start_runner=False)
    job = app.state.runner.submit("測試魚")
    done = app.state.runner.run_job(job.id)
    assert done.status == "failed" and "SOURCES.json" in done.error


def test_refuses_to_overwrite_handmade_model(tmp_path):
    model = tmp_path / "model"
    assert model_dir_writable(model)
    model.mkdir()
    (model / "Hand.blend").write_bytes(b"x")
    assert not model_dir_writable(model)
    (model / "manifest.json").write_text(json.dumps({"generator": {"fishStudio": "0.1.0"}}))
    assert model_dir_writable(model)


def test_resume_skips_completed_steps(tmp_path, settings):
    make_folder(settings.my_fish_root)
    calls = []

    def paid(context):
        calls.append("paid")

    def flaky(context):
        calls.append("flaky")
        if calls.count("flaky") == 1:
            raise StepFailed("暫時失敗")

    ledger = Ledger(tmp_path / "l.jsonl", 1, 1)
    runner = Runner(JobStore(tmp_path / "jobs"), ledger, [Step("paid", paid), Step("flaky", flaky)], settings.my_fish_root)
    job = runner.submit("測試魚")
    assert runner.run_job(job.id).status == "failed"
    runner.resume(job.id)
    assert runner.run_job(job.id).status == "ready"
    assert calls == ["paid", "flaky", "flaky"]


def test_restart_marks_running_jobs_interrupted(tmp_path, settings):
    make_folder(settings.my_fish_root)
    store = JobStore(tmp_path / "jobs")
    job = store.create("測試魚")
    job.status = "running"
    store.save(job)
    assert store.mark_interrupted() == 1
    assert store.get(job.id).status == "interrupted"


def test_stale_code_is_reported_and_restart_guarded(settings, monkeypatch):
    import fishstudio.service as service
    calls = []
    app = create_app(settings, steps=[], start_runner=False, exit_process=lambda: calls.append("exit"))
    client = TestClient(app)
    assert client.get("/healthz").json()["stale"] is False
    monkeypatch.setattr(service, "code_fingerprint", lambda: "changed")
    assert client.get("/healthz").json()["stale"] is True
    assert client.post("/v1/restart").status_code == 401
    make_folder(settings.my_fish_root)
    app.state.runner.submit("測試魚")  # 排隊中的工作
    assert client.post("/v1/restart", headers=AUTH).status_code == 409
    for job in app.state.store.all():
        job.status = "ready"
        app.state.store.save(job)
    assert client.post("/v1/restart", headers=AUTH).status_code == 202
    import time
    time.sleep(0.8)
    assert calls == ["exit"]


def test_packages_endpoint_without_myfish_folder(settings):
    import shutil as _shutil
    _shutil.rmtree(settings.my_fish_root)
    client = TestClient(create_app(settings, steps=[], start_runner=False))
    assert client.get("/v1/packages", headers=AUTH).json() == []

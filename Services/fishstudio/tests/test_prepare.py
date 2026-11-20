from __future__ import annotations

import io
import json

import pytest
from fastapi.testclient import TestClient
from PIL import Image

from fishstudio.gemini import Gemini, Reply, Usage
from fishstudio.jobs import JobStore, Runner, Step
from fishstudio.ledger import Ledger
from fishstudio.prepare import CreateRequest, create_draft, prepare_step
from fishstudio.service import create_app
from fishstudio.species import load_folder
from fishstudio.steps import validate_step
from tests.conftest import TOKEN

AUTH = {"Authorization": f"Bearer {TOKEN}"}
DRAFT = dict(id="cardinal_tetra", scientificName="Paracheirodon axelrodi", aliases=["寶蓮燈"], lengthCm=4.5, bodyShape="slender",
             background="dark", appearancePrompt="Slender tetra with an iridescent blue stripe from eye to tail and a red band along the whole lower body.",
             temperament="peaceful", zone="mid", minGroupSize=8, minTankLiters=60, origin="南美洲奧利諾科河與內格羅河", adultLength="約 4–5 公分",
             temperature="23–27 °C", ph="資料不足", hardness="資料不足", tank="資料不足", appearanceZh="藍色亮帶與貫穿全身的紅色腹帶。",
             behaviorZh="群游。", dietZh="雜食。", notesZh="資料不足")


def jpeg(color=(200, 80, 40), size=(640, 400), exif=False) -> bytes:
    buffer = io.BytesIO()
    image = Image.new("RGB", size, color)
    if exif:
        info = Image.Exif()
        info[0x010F] = "Camera"
        info[0x0112] = 6  # 需旋轉 90°
        image.save(buffer, format="JPEG", exif=info.tobytes())
    else:
        image.save(buffer, format="JPEG")
    return buffer.getvalue()


class FakeText:
    def __init__(self):
        self.prompts = []

    def __call__(self, request):
        self.prompts.append(request.prompt)
        return Reply(text=json.dumps(DRAFT, ensure_ascii=False), usage=Usage(input_tokens=3000, text_output_tokens=600))


def run_prepare(tmp_path, settings, folder, fetch=None):
    fake = FakeText()
    ledger = Ledger(tmp_path / "l.jsonl", settings.cost_cap_usd, 1)
    services = {"settings": settings, "gemini": Gemini(settings, fake), **({"fetch": fetch} if fetch else {})}
    runner = Runner(JobStore(tmp_path / "jobs"), ledger, [Step("prepare", prepare_step), Step("validate", validate_step)],
                    settings.my_fish_root, services)
    return runner.run_job(runner.submit(folder.name).id), fake


def test_upload_mode_creates_valid_species(tmp_path, settings):
    folder = create_draft(settings.my_fish_root, CreateRequest(mode="upload", nameZh="寶蓮燈", description="藍色亮帶、紅色腹部"),
                          [jpeg(exif=True), jpeg((10, 10, 10))])
    image = Image.open(folder / "images/user_01.jpg")
    assert image.size == (400, 640) and "exif" not in image.info  # 已轉正並移除 EXIF
    job, fake = run_prepare(tmp_path, settings, folder)
    assert job.status == "ready", job.error
    meta = load_folder(folder).meta
    assert meta.id == "cardinal_tetra" and meta.source == "user" and meta.nameZh == "寶蓮燈"
    body = (folder / "species.md").read_text()
    assert "未經外部來源查證" in body and "http" not in body  # 上傳模式不編造來源連結
    assert any("未經外部來源查證" in w for w in job.warnings)
    assert "user's own description" in fake.prompts[0]


def test_user_values_override_ai(tmp_path, settings):
    folder = create_draft(settings.my_fish_root, CreateRequest(mode="upload", nameZh="寶蓮燈", scientificName="P. axelrodi", lengthCm=3.2),
                          [jpeg()])
    run_prepare(tmp_path, settings, folder)
    meta = load_folder(folder).meta
    assert meta.lengthCm == 3.2 and meta.scientificName == "P. axelrodi"


@pytest.mark.parametrize("name", ["../x", "a/b", ".hidden", ""])
def test_rejects_path_names(settings, name):
    with pytest.raises(ValueError, match="魚名"):
        create_draft(settings.my_fish_root, CreateRequest.model_construct(mode="upload", nameZh=name, description=""), [jpeg()])
    assert not any(settings.my_fish_root.iterdir())  # 不合法的名稱不建立任何資料夾


def test_rejects_non_image_and_cleans_up(settings):
    with pytest.raises(ValueError, match="無法讀取"):
        create_draft(settings.my_fish_root, CreateRequest(mode="upload", nameZh="壞檔"), [b"not an image"])
    assert not (settings.my_fish_root / "壞檔").exists()


def wiki_fetch(has_article=True, licensed=True):
    def fetch(url: str) -> bytes:
        if "zh.wikipedia.org" in url:
            pages = [{"title": "寶蓮燈魚", "extract": "寶蓮燈魚，南美洲淡水魚。", "langlinks": [{"title": "Cardinal tetra"}]}] if has_article else [{"missing": True}]
            return json.dumps({"query": {"pages": pages}}).encode()
        if "en.wikipedia.org" in url:
            return json.dumps({"query": {"pages": [{"title": "Cardinal tetra", "extract": "The cardinal tetra grows to 3 cm.",
                                                    "pageimage": "Cardinal.jpg", "images": [{"title": "File:Range map.png"}]}]}}).encode()
        if "commons.wikimedia.org" in url:
            meta = {"LicenseShortName": {"value": "CC BY-SA 4.0"}, "Artist": {"value": "<a href='x'>Someone</a>"}} if licensed else {}
            return json.dumps({"query": {"pages": [{"imageinfo": [{"thumburl": "https://upload.wikimedia.org/c.jpg",
                                                                   "descriptionurl": "https://commons.wikimedia.org/wiki/File:Cardinal.jpg",
                                                                   "extmetadata": meta}]}]}}).encode()
        if url == "https://upload.wikimedia.org/c.jpg":
            return jpeg()
        raise AssertionError(url)
    return fetch


def test_search_mode_records_licensed_sources(tmp_path, settings):
    folder = create_draft(settings.my_fish_root, CreateRequest(mode="search", nameZh="寶蓮燈"), [])
    job, fake = run_prepare(tmp_path, settings, folder, wiki_fetch())
    assert job.status == "ready", job.error
    loaded = load_folder(folder)
    assert loaded.meta.source == "search"
    assert loaded.sources[0].license == "CC BY-SA 4.0" and loaded.sources[0].origin == "web"
    body = (folder / "species.md").read_text()
    assert "zh.wikipedia.org" in body and "en.wikipedia.org" in body and "CC BY-SA 4.0" in body
    assert "Wikipedia extracts below ONLY" in fake.prompts[0] and "grows to 3 cm" in fake.prompts[0]


def test_search_without_article_fails_before_paying(tmp_path, settings):
    folder = create_draft(settings.my_fish_root, CreateRequest(mode="search", nameZh="不存在魚"), [])
    job, fake = run_prepare(tmp_path, settings, folder, wiki_fetch(has_article=False))
    # 只付了推定學名（回應不合格視為推定失敗），沒有付整理資料與圖片。
    assert job.status == "failed" and "維基百科找不到" in job.error
    assert not any("Wikipedia extracts" in p for p in fake.prompts)
    assert len(fake.prompts) == 1 and "trade name" in fake.prompts[0]


def test_unlicensed_commons_images_are_not_downloaded(tmp_path, settings):
    folder = create_draft(settings.my_fish_root, CreateRequest(mode="search", nameZh="寶蓮燈"), [])
    job, fake = run_prepare(tmp_path, settings, folder, wiki_fetch(licensed=False))
    assert job.status == "failed" and "授權明確" in job.error and not fake.prompts


def test_species_and_package_endpoints(tmp_path, settings):
    app = create_app(settings, steps=[], start_runner=False)
    client = TestClient(app)
    files = [("images", ("a.jpg", jpeg(), "image/jpeg"))]
    created = client.post("/v1/species", data={"mode": "upload", "nameZh": "寶蓮燈"}, files=files, headers=AUTH)
    assert created.status_code == 202
    assert client.post("/v1/species", data={"mode": "upload", "nameZh": "寶蓮燈"}, files=files, headers=AUTH).status_code == 409
    assert client.post("/v1/species", data={"mode": "upload", "nameZh": "無照片"}, headers=AUTH).status_code == 400
    assert client.post("/v1/species", data={"mode": "bogus", "nameZh": "x"}, headers=AUTH).status_code == 400
    # 模型包：只列 Fish Studio 的 ready 包，只提供 manifest 列出且雜湊相符的檔案
    model = settings.my_fish_root / "寶蓮燈" / "model"
    model.mkdir()
    (model / "A.motion.json").write_text("{}")
    from fishstudio.species import sha256_file
    manifest = {"status": "ready", "generator": {"fishStudio": "0.1.0"}, "id": "cardinal_tetra", "productId": "custom.fish.cardinal_tetra",
                "nameZh": "寶蓮燈", "scientificName": "P", "lengthM": 0.04, "costTwd": 2.3, "warnings": [], "createdAt": "t",
                "previews": [], "packageVersion": 1, "sha256": {"A.motion.json": sha256_file(model / "A.motion.json")}}
    (model / "manifest.json").write_text(json.dumps(manifest))
    (model / "secret.txt").write_text("x")
    assert [p["folder"] for p in client.get("/v1/packages", headers=AUTH).json()] == ["寶蓮燈"]
    assert client.get("/v1/packages/寶蓮燈/files/A.motion.json", headers=AUTH).text == "{}"
    assert client.get("/v1/packages/寶蓮燈/files/secret.txt", headers=AUTH).status_code == 404
    assert client.get("/v1/packages/寶蓮燈/files/..%2Fspecies.md", headers=AUTH).status_code == 404
    (model / "A.motion.json").write_text("{tampered}")
    assert client.get("/v1/packages/寶蓮燈/files/A.motion.json", headers=AUTH).status_code == 409
    assert client.get("/v1/packages", headers={"Authorization": "Bearer bad"}).status_code == 401


def test_wikimedia_rate_limit_fails_without_charge(tmp_path, settings):
    import urllib.error

    def limited(url):
        raise urllib.error.HTTPError(url, 429, "Too many requests", {}, None)

    folder = create_draft(settings.my_fish_root, CreateRequest(mode="search", nameZh="寶蓮燈"), [])
    job, fake = run_prepare(tmp_path, settings, folder, limited)
    assert job.status == "failed" and "429" in job.error and job.costUsd == 0 and not fake.prompts


class FakeResolver(FakeText):
    def __init__(self, guess):
        super().__init__()
        self.guess = guess

    def __call__(self, request):
        if "trade name" in request.prompt:
            self.prompts.append(request.prompt)
            return Reply(text=json.dumps(self.guess), usage=Usage(input_tokens=100, text_output_tokens=40))
        return super().__call__(request)


def resolving_fetch():
    """中文名查不到；學名 Phenacogrammus interruptus 查得到。"""
    base = wiki_fetch()

    def fetch(url: str) -> bytes:
        if "zh.wikipedia.org" in url and "Phenacogrammus" not in url:
            return json.dumps({"query": {"pages": [{"missing": True}]}}).encode()
        return base(url)
    return fetch


def run_with(tmp_path, settings, folder, fake, fetch):
    ledger = Ledger(tmp_path / "l.jsonl", settings.cost_cap_usd, 1)
    services = {"settings": settings, "gemini": Gemini(settings, fake), "fetch": fetch}
    runner = Runner(JobStore(tmp_path / "jobs"), ledger, [Step("prepare", prepare_step), Step("validate", validate_step)],
                    settings.my_fish_root, services)
    return runner.run_job(runner.submit(folder.name).id)


def run_service(tmp_path, settings, fake, fetch):
    """以真實 API 跑 prepare＋validate（不啟動背景執行緒，手動執行工作）。"""
    from fishstudio.service import create_app

    services = {"gemini": Gemini(settings, fake), "fetch": fetch}
    app = create_app(settings, steps=[Step("prepare", prepare_step), Step("validate", validate_step)], services=services, start_runner=False)
    return app, TestClient(app)


def test_ai_guess_pauses_for_confirmation_before_any_paid_image(tmp_path, settings):
    fake = FakeResolver({"scientificName": "Phenacogrammus interruptus", "englishName": "Congo tetra", "confidence": 0.8})
    app, client = run_service(tmp_path, settings, fake, resolving_fetch())
    job = client.post("/v1/species", data={"mode": "search", "nameZh": "霓虹剛果燈"}, headers=AUTH).json()
    paused = app.state.runner.run_job(job["id"])
    assert paused.status == "needs_confirmation"
    assert paused.confirmation["scientificName"] == "Phenacogrammus interruptus"
    assert paused.confirmation["confidence"] == 0.8 and paused.confirmation["articles"]
    assert paused.confirmation["image"]["license"] == "CC BY-SA 4.0"
    assert client.get(f"/v1/jobs/{job['id']}/candidate", headers=AUTH).status_code == 200
    assert len(fake.prompts) == 1  # 只推定學名，還沒整理資料
    assert client.post(f"/v1/jobs/{job['id']}/resume", headers=AUTH).status_code == 409  # 必須先確認
    # 玩家確認 AI 推定的學名
    assert client.post(f"/v1/jobs/{job['id']}/confirm", json={}, headers=AUTH).status_code == 202
    done = app.state.runner.run_job(job["id"])
    assert done.status == "ready", done.error
    folder = settings.my_fish_root / "霓虹剛果燈"
    assert load_folder(folder).meta.scientificName == "Phenacogrammus interruptus"
    assert any("已經玩家確認" in w for w in done.warnings)
    assert sum("trade name" in p for p in fake.prompts) == 1  # 續跑不再重新推定（不重複付費）
    assert not (folder / "work" / "candidate.jpg").exists()


def test_player_can_type_the_correct_scientific_name(tmp_path, settings):
    fake = FakeResolver({"scientificName": "Wrongus fishus", "confidence": 0.9})
    app, client = run_service(tmp_path, settings, fake, resolving_fetch())
    job = client.post("/v1/species", data={"mode": "search", "nameZh": "霓虹剛果燈"}, headers=AUTH).json()
    assert app.state.runner.run_job(job["id"]).status == "needs_confirmation"
    assert client.post(f"/v1/jobs/{job['id']}/confirm", json={"scientificName": "not a name!"}, headers=AUTH).status_code == 400
    assert client.post(f"/v1/jobs/{job['id']}/confirm", json={"scientificName": "Phenacogrammus  interruptus"}, headers=AUTH).status_code == 202
    done = app.state.runner.run_job(job["id"])
    assert done.status == "ready", done.error
    assert load_folder(settings.my_fish_root / "霓虹剛果燈").meta.scientificName == "Phenacogrammus interruptus"
    assert not any("AI 推定" in w for w in done.warnings)


def commons_only_fetch():
    """沒有任何維基百科條目，只有維基共享資源的照片（例如 Oryzias woworae）。"""
    base = wiki_fetch()

    def fetch(url: str) -> bytes:
        if "wikipedia.org" in url:
            return json.dumps({"query": {"pages": [{"missing": True}]}}).encode()
        if "commons.wikimedia.org" in url and "list=search" in url:
            return json.dumps({"query": {"search": [{"title": "File:Oryzias woworae.jpg"}, {"title": "File:Range map.png"}]}}).encode()
        return base(url)
    return fetch


def test_species_without_article_uses_commons_photos_and_is_marked_unverified(tmp_path, settings):
    fake = FakeResolver({"scientificName": "Oryzias woworae", "englishName": "Daisy's ricefish", "confidence": 0.9})
    app, client = run_service(tmp_path, settings, fake, commons_only_fetch())
    job = client.post("/v1/species", data={"mode": "search", "nameZh": "七彩稻田魚"}, headers=AUTH).json()
    paused = app.state.runner.run_job(job["id"])
    assert paused.status == "needs_confirmation" and paused.confirmation["articles"] == []
    assert "維基百科沒有此物種條目" in paused.error and paused.confirmation["image"] is not None
    client.post(f"/v1/jobs/{job['id']}/confirm", json={}, headers=AUTH)
    done = app.state.runner.run_job(job["id"])
    assert done.status == "ready", done.error
    assert any("未經外部來源查證" in w for w in done.warnings)
    folder = settings.my_fish_root / "七彩稻田魚"
    assert "由 AI 依物種知識整理" in (folder / "species.md").read_text()
    assert load_folder(folder).sources[0].license == "CC BY-SA 4.0"
    assert any("your own knowledge of the species Oryzias woworae" in p for p in fake.prompts)


def test_failed_search_can_be_retried_with_typed_name(tmp_path, settings):
    fake = FakeResolver({"scientificName": "Foo bar", "confidence": 0.1})
    app, client = run_service(tmp_path, settings, fake, resolving_fetch())
    job = client.post("/v1/species", data={"mode": "search", "nameZh": "怪名字"}, headers=AUTH).json()
    assert app.state.runner.run_job(job["id"]).status == "failed"
    assert client.post(f"/v1/jobs/{job['id']}/confirm", json={"scientificName": "Phenacogrammus interruptus"}, headers=AUTH).status_code == 202
    assert app.state.runner.run_job(job["id"]).status == "ready"


def test_delete_removes_record_and_only_app_drafts(tmp_path, settings):
    fake = FakeResolver({"scientificName": "Foo bar", "confidence": 0.1})
    app, client = run_service(tmp_path, settings, fake, resolving_fetch())
    failed = client.post("/v1/species", data={"mode": "search", "nameZh": "怪名字"}, headers=AUTH).json()
    app.state.runner.run_job(failed["id"])
    queued = client.post("/v1/species", data={"mode": "search", "nameZh": "排隊魚"}, headers=AUTH).json()
    assert client.delete(f"/v1/jobs/{queued['id']}", headers=AUTH).status_code == 409  # 進行中不能刪
    result = client.delete(f"/v1/jobs/{failed['id']}", headers=AUTH).json()
    assert result["removedFolder"] is True and not (settings.my_fish_root / "怪名字").exists()
    assert client.get(f"/v1/jobs/{failed['id']}", headers=AUTH).status_code == 404
    # 名稱可重新使用
    assert client.post("/v1/species", data={"mode": "search", "nameZh": "怪名字"}, headers=AUTH).status_code == 202
    # 手動樣本（沒有 request.json）只刪紀錄，資料夾保留
    from tests.test_species import make_folder
    make_folder(settings.my_fish_root)
    manual = app.state.runner.submit("測試魚")
    manual.status = "failed"
    app.state.store.save(manual)
    assert client.delete(f"/v1/jobs/{manual.id}", headers=AUTH).json()["removedFolder"] is False
    assert (settings.my_fish_root / "測試魚" / "species.md").exists()


def test_low_confidence_guess_is_not_used(tmp_path, settings):
    folder = create_draft(settings.my_fish_root, CreateRequest(mode="search", nameZh="亂寫魚"), [])
    fake = FakeResolver({"scientificName": "Foo bar", "confidence": 0.2})
    job = run_with(tmp_path, settings, folder, fake, resolving_fetch())
    assert job.status == "failed" and "維基百科找不到" in job.error
    assert len(fake.prompts) == 1  # 只有推定學名，沒有整理資料


def test_http_fetch_retries_429_then_succeeds(monkeypatch):
    import urllib.error
    import urllib.request

    from fishstudio import prepare

    calls, sleeps = [], []

    class Response:
        def __enter__(self):
            return self

        def __exit__(self, *args):
            return False

        def read(self, limit):
            return b"ok"

    def fake_open(request, timeout):
        calls.append(request.full_url)
        if len(calls) < 3:
            raise urllib.error.HTTPError(request.full_url, 429, "Too many", {"Retry-After": "3"}, None)  # 比退避短：取較長者
        return Response()

    monkeypatch.setattr(urllib.request, "urlopen", fake_open)
    assert prepare.http_fetch("https://zh.wikipedia.org/x", sleep=sleeps.append, clock=lambda: 1000.0) == b"ok"
    # 1.0 是請求之間的固定間隔；429 後依序等 5、10 秒（Retry-After 3 秒較短，取退避值）。
    assert len(calls) == 3 and [w for w in sleeps if w != 1.0] == [5.0, 10.0]

    calls.clear()
    def always_429(request, timeout):
        calls.append(1)
        raise urllib.error.HTTPError(request.full_url, 429, "Too many", {}, None)
    monkeypatch.setattr(urllib.request, "urlopen", always_429)
    with pytest.raises(urllib.error.HTTPError):
        prepare.http_fetch("https://zh.wikipedia.org/x", sleep=lambda s: None, clock=lambda: 1000.0)
    assert len(calls) == 5  # 1 次 + 重試 4 次


def test_wiki_responses_are_cached_per_fish(tmp_path):
    from fishstudio.prepare import cached_fetch

    calls = []

    def fetch(url):
        calls.append(url)
        return b'{"ok": 1}'

    wrapped = cached_fetch(fetch, tmp_path / "wiki_cache.json")
    wrapped("https://zh.wikipedia.org/w/api.php?a=1")
    wrapped("https://zh.wikipedia.org/w/api.php?a=1")
    again = cached_fetch(fetch, tmp_path / "wiki_cache.json")  # 續跑時重新載入
    assert again("https://zh.wikipedia.org/w/api.php?a=1") == b'{"ok": 1}'
    wrapped("https://upload.wikimedia.org/x.jpg")
    wrapped("https://upload.wikimedia.org/x.jpg")  # 圖片不快取
    assert calls == ["https://zh.wikipedia.org/w/api.php?a=1", "https://upload.wikimedia.org/x.jpg", "https://upload.wikimedia.org/x.jpg"]


def throttled_images_fetch(fail_first_only: bool):
    """維基共享資源的圖片下載被限流（429）：fail_first_only 時只有第一張失敗，否則全部失敗。"""
    import urllib.error

    base = commons_only_fetch()
    calls = {"images": 0}

    def fetch(url: str) -> bytes:
        if url.startswith("https://upload.wikimedia.org/"):
            calls["images"] += 1
            if not fail_first_only or calls["images"] == 1:
                raise urllib.error.HTTPError(url, 429, "Too many requests", {}, None)
        if "prop=imageinfo" in url:
            # 兩張候選照片
            page = {"thumburl": "https://upload.wikimedia.org/c.jpg", "descriptionurl": "https://commons.wikimedia.org/wiki/File:A.jpg",
                    "extmetadata": {"LicenseShortName": {"value": "CC BY 4.0"}}}
            second = dict(page, thumburl="https://upload.wikimedia.org/d.jpg")
            return json.dumps({"query": {"pages": [{"imageinfo": [page]}, {"imageinfo": [second]}]}}).encode()
        if url == "https://upload.wikimedia.org/d.jpg":
            return jpeg()
        return base(url)
    return fetch


def test_confirmation_still_asked_when_photo_download_is_throttled(tmp_path, settings):
    fake = FakeResolver({"scientificName": "Oryzias woworae", "confidence": 0.9})
    app, client = run_service(tmp_path, settings, fake, throttled_images_fetch(fail_first_only=False))
    job = client.post("/v1/species", data={"mode": "search", "nameZh": "七彩稻田魚"}, headers=AUTH).json()
    paused = app.state.runner.run_job(job["id"])
    assert paused.status == "needs_confirmation"
    assert paused.confirmation["image"] is None and paused.confirmation["imageUnavailable"] is True
    client.post(f"/v1/jobs/{job['id']}/confirm", json={}, headers=AUTH)
    failed = app.state.runner.run_job(job["id"])
    assert failed.status == "failed" and "暫時無法下載" in failed.error  # 照片都下載不到：停下來，稍後續跑


def test_throttled_photo_falls_back_to_next_candidate(tmp_path, settings):
    fake = FakeResolver({"scientificName": "Oryzias woworae", "confidence": 0.9})
    app, client = run_service(tmp_path, settings, fake, throttled_images_fetch(fail_first_only=True))
    job = client.post("/v1/species", data={"mode": "search", "nameZh": "七彩稻田魚"}, headers=AUTH).json()
    paused = app.state.runner.run_job(job["id"])
    assert paused.status == "needs_confirmation" and paused.confirmation["image"] is not None  # 第一張失敗，用第二張
    client.post(f"/v1/jobs/{job['id']}/confirm", json={}, headers=AUTH)
    assert app.state.runner.run_job(job["id"]).status == "ready"

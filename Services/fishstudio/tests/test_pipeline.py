"""完整流程的離線測試：以正三角燈既有的兩張建模圖模擬 Gemini 回應（不連網、不計費），跑到發布 model/。"""
from __future__ import annotations

import json
import shutil

import pytest

from fishstudio.build import PROJECT_ROOT, BuildError, find_blender
from fishstudio.gemini import Gemini, GeminiError, Reply, Request, Usage
from fishstudio.jobs import JobStore, Runner
from fishstudio.ledger import Ledger
from fishstudio.steps import default_steps

SAMPLE = PROJECT_ROOT / "fish-kit/making/myFish/正三角燈"


class FakeGemini:
    """依步驟回傳錄製內容，並記錄收到的請求。"""

    def __init__(self, image_tokens=1120, fail_on=None):
        self.requests: list[Request] = []
        self.image_tokens, self.fail_on = image_tokens, fail_on

    def __call__(self, request: Request) -> Reply:
        self.requests.append(request)
        step = len(self.requests)
        if self.fail_on == step:
            raise GeminiError("Gemini API 暫時無法使用，請稍後再試")
        usage = Usage(input_tokens=1500 * max(1, len(request.images)), text_output_tokens=200)
        if request.want_image:
            name = "harlequin_rasbora.png" if "Generate ONE image" in request.prompt else "harlequin_rasbora_nofins.png"
            usage.image_output_tokens = self.image_tokens
            return Reply(images=[(SAMPLE / "model" / name).read_bytes()], usage=usage)
        if "pectoral fin" in request.prompt:
            text = json.dumps(pect_answer_for_sample())
        elif "eyeball" in request.prompt:
            text = json.dumps({"found": True, "box_2d": eye_box_for_sample()})
        else:
            text = json.dumps({"matches": True, "score": 0.8, "problems": []})
        return Reply(text=text, usage=usage)


def eye_box_for_sample() -> list[int]:
    """把正三角燈已知的眼睛（像素）換成模型會回答的 0–1000 box_2d，用來驗證座標換算往返一致。"""
    from fishstudio.generate import crop_box
    from fishstudio.imaging import fish_mask, load_rgb

    eye = json.loads((SAMPLE / "model/harlequin_rasbora_eye.json").read_text())
    x0, y0, x1, y1 = crop_box(fish_mask(load_rgb((SAMPLE / "model/harlequin_rasbora.png").read_bytes())), (0.0, 0.33))

    def ny(y):
        return round((y - y0) / (y1 - y0) * 1000)

    def nx(x):
        return round((x - x0) / (x1 - x0) * 1000)

    return [ny(eye["y"] - eye["r"]), nx(eye["x"] - eye["r"]), ny(eye["y"] + eye["r"]), nx(eye["x"] + eye["r"])]


def pect_answer_for_sample() -> dict:
    from fishstudio.generate import crop_box
    from fishstudio.imaging import fish_mask, load_rgb

    pect = json.loads((SAMPLE / "model/harlequin_rasbora_pect.json").read_text())
    x0, y0, x1, y1 = crop_box(fish_mask(load_rgb((SAMPLE / "model/harlequin_rasbora.png").read_bytes())), (0.12, 0.5))

    def norm(p):
        return [round((p[1] - y0) / (y1 - y0) * 1000), round((p[0] - x0) / (x1 - x0) * 1000)]

    return {"found": True, "pectoral": [norm(p) for p in pect["poly"]], "base": [norm(p) for p in pect["base"]]}


def copy_sample(root):
    target = root / "正三角燈"
    target.mkdir(parents=True)
    shutil.copytree(SAMPLE / "images", target / "images")
    shutil.copy2(SAMPLE / "species.md", target / "species.md")
    return target


def make_runner(tmp_path, settings, transport):
    ledger = Ledger(tmp_path / "ledger.jsonl", settings.cost_cap_usd, settings.daily_budget_usd)
    services = {"settings": settings, "gemini": Gemini(settings, transport)}
    return Runner(JobStore(tmp_path / "jobs"), ledger, default_steps(), settings.my_fish_root, services), ledger


def blender_ok():
    try:
        find_blender()
        return True
    except BuildError:
        return False


@pytest.mark.skipif(not blender_ok() or not SAMPLE.exists(), reason="需要 Blender 與正三角燈樣本")
def test_full_pipeline_publishes_ready_package_under_cap(tmp_path, settings):
    folder = copy_sample(settings.my_fish_root)
    fake = FakeGemini()
    runner, ledger = make_runner(tmp_path, settings, fake)
    job = runner.run_job(runner.submit("正三角燈").id)
    assert job.status == "ready", job.error
    assert [r.want_image for r in fake.requests] == [True, True, False, False, False]
    manifest = json.loads((folder / "model/manifest.json").read_text())
    assert manifest["status"] == "ready" and manifest["productId"] == "custom.fish.harlequin_rasbora"
    assert manifest["costTwd"] <= settings.costCapTwd
    assert [a["step"] for a in manifest["ai"]] == ["reference", "nofins", "pect", "eye", "qa"]
    from fishstudio.species import sha256_file

    for name, digest in manifest["sha256"].items():
        assert sha256_file(folder / "model" / name) == digest, name
    assert (folder / "model/HarlequinRasbora.motion.json").exists()
    eye = json.loads((folder / "work/refs/harlequin_rasbora_eye.json").read_text())
    known = json.loads((SAMPLE / "model/harlequin_rasbora_eye.json").read_text())
    assert abs(eye["x"] - known["x"]) < 2 and abs(eye["y"] - known["y"]) < 2 and abs(eye["r"] - known["r"]) < 2
    pect = json.loads((folder / "work/refs/harlequin_rasbora_pect.json").read_text())
    known_pect = json.loads((SAMPLE / "model/harlequin_rasbora_pect.json").read_text())
    assert len(pect["poly"]) == len(known_pect["poly"])
    assert max(abs(a - b) for p, q in zip(pect["poly"], known_pect["poly"], strict=False) for a, b in zip(p, q, strict=False)) < 2
    assert not any("自動偵測" in w for w in job.warnings)
    # 參考照片最多 3 張，使用者照片優先；兩張付費圖各一次。
    assert len(fake.requests[0].images) == 3
    assert ledger.job_spent(job.budgetKey) == pytest.approx(manifest["costUsd"], abs=1e-6)
    # 重跑同一工作不會再付費
    runner.resume(job.id) if job.status != "ready" else None
    assert len(fake.requests) == 5


def test_rejected_reference_stops_before_second_paid_image(tmp_path, settings):
    copy_sample(settings.my_fish_root)

    class BadImage(FakeGemini):
        def __call__(self, request):
            reply = super().__call__(request)
            if request.want_image:
                from PIL import Image
                import io
                buffer = io.BytesIO()
                Image.new("RGB", (800, 800), (40, 40, 40)).save(buffer, format="PNG")  # 正方形、沒有魚
                reply.images = [buffer.getvalue()]
            return reply

    fake = BadImage()
    runner, ledger = make_runner(tmp_path, settings, fake)
    job = runner.run_job(runner.submit("正三角燈").id)
    assert job.status == "failed" and "參考圖不合格" in job.error
    assert len(fake.requests) == 1
    assert job.costUsd > 0  # 已付費的那張照實記帳


def test_over_budget_aborts_before_call(tmp_path, settings):
    copy_sample(settings.my_fish_root)
    settings.costCapTwd = 1.0  # 低於一張圖的最壞估計
    fake = FakeGemini()
    runner, _ = make_runner(tmp_path, settings, fake)
    job = runner.run_job(runner.submit("正三角燈").id)
    assert job.status == "over_budget" and not fake.requests


def test_failed_call_is_charged_conservatively_and_cap_still_holds(tmp_path, settings):
    copy_sample(settings.my_fish_root)
    fake = FakeGemini(fail_on=2)  # 去鰭圖呼叫逾時（可能已計費）
    runner, ledger = make_runner(tmp_path, settings, fake)
    job = runner.run_job(runner.submit("正三角燈").id)
    assert job.status == "failed" and job.completed == ["prepare", "validate", "reference"]
    worst = Gemini(settings, fake).worst_cost(Request(model=settings.models.image, prompt="x" * 1200, images=[(b"", "image/png")], want_image=True))
    assert ledger.job_spent(job.budgetKey) >= 0.0336 + worst * 0.9  # 失敗那次以預留最壞額計
    # 同一工作續跑仍受同一上限約束；上限足夠時只重做失敗步驟，參考圖不重付。
    runner.steps = [s for s in runner.steps if s.name in ("prepare", "validate", "reference", "nofins")]
    # 續跑前就能依已花費與最壞估計決定結果：放得下就完成（多一次呼叫），放不下就在呼叫前停止。
    expected = "ready" if ledger.job_spent(job.budgetKey) + worst <= settings.cost_cap_usd else "over_budget"
    runner.resume(job.id)
    job = runner.run_job(job.id)
    assert job.status == expected
    assert len(fake.requests) == (3 if expected == "ready" else 2)
    assert ledger.job_spent(job.budgetKey) <= settings.cost_cap_usd + 1e-9


def test_rejected_api_request_is_not_charged(tmp_path, settings):
    copy_sample(settings.my_fish_root)

    def reject(request):
        raise GeminiError("找不到設定的 Gemini 模型", maybe_billed=False)

    runner, ledger = make_runner(tmp_path, settings, reject)
    job = runner.run_job(runner.submit("正三角燈").id)
    assert job.status == "failed" and ledger.job_spent(job.budgetKey) == 0


@pytest.mark.skipif(not blender_ok() or not SAMPLE.exists(), reason="需要 Blender 與正三角燈樣本")
def test_cap_and_cost_are_per_fish_across_jobs(tmp_path, settings):
    """第二個工作沿用第一個工作已付費的圖：上限共用，manifest 記錄這隻魚的累計費用（2026-11-21 實測發現只記錄最後一個工作）。"""
    folder = copy_sample(settings.my_fish_root)
    fake = FakeGemini(fail_on=4)  # 第一次在 eye 失敗
    runner, ledger = make_runner(tmp_path, settings, fake)
    first = runner.run_job(runner.submit("正三角燈").id)
    assert first.status == "failed"
    spent_first = ledger.job_spent(first.budgetKey)
    second = runner.run_job(runner.submit("正三角燈").id)  # 新工作，不是續跑
    assert second.status == "ready", second.error
    assert second.budgetKey == first.budgetKey
    manifest = json.loads((folder / "model/manifest.json").read_text())
    assert manifest["costUsd"] == pytest.approx(ledger.job_spent(first.budgetKey), abs=1e-6)
    assert manifest["costUsd"] > spent_first  # 包含兩個工作
    assert sum(1 for r in fake.requests if r.want_image) == 2  # 兩張付費圖都沒有重做
    # 刪除資料夾後重新建立是新的帳戶
    import shutil as _shutil
    _shutil.rmtree(folder)
    copy_sample(settings.my_fish_root)
    third = runner.run_job(runner.submit("正三角燈").id)
    assert third.budgetKey != first.budgetKey

"""批次評估（AQ-163）：以評估集量測辨識服務的品質、成本與延遲，作為 MVP 的基準值。

用法（在 Services/recognition 下）：
    .venv/bin/python -m eval.run_eval                       # mock 模型
    GEMINI_API_KEY=... .venv/bin/python -m eval.run_eval --model gemini [--model-id gemini-3.8-flash] [--prompt recognize-v1]

照片與標註在 eval/photos/（標註格式見 eval/README.md）；模型回應快取在 eval/cache/（不進 git，重跑不重複花費），
報告輸出到 eval/reports/<日期>-<模型>-<提示>.md 與 .json，只記錄數值與照片名稱。
服務在同一個程序內以 FastAPI TestClient 呼叫，驗證、重試與成本計算都與正式服務相同。
"""
from __future__ import annotations

import argparse
import hashlib
import json
import statistics
import time
from collections import Counter
from dataclasses import dataclass, field
from datetime import date
from pathlib import Path

from fastapi.testclient import TestClient

from recognition.catalog import Catalog
from recognition.config import ROOT, load_settings
from recognition.limits import Limits
from recognition.service import create_app

EVAL = ROOT / "eval"
TOKEN = "eval-token"


@dataclass
class PhotoResult:
    name: str
    status: int
    latency_ms: float
    cost_usd: float = 0.0
    attempts: int = 0
    matched: int = 0
    labeled: int = 0
    predicted: int = 0
    top3_hits: int = 0
    top3_generic: int = 0
    top3_total: int = 0
    ious: list[float] = field(default_factory=list)
    count_errors: list[int] = field(default_factory=list)
    layer_hits: int = 0
    layer_total: int = 0
    look_errors: dict[str, float] = field(default_factory=dict)
    approximate: int = 0
    unknown: int = 0
    unsupported_identified: int = 0
    confusions: list[tuple[str, str]] = field(default_factory=list)


def iou(a: dict, b: dict) -> float:
    width = max(0.0, min(a["xMax"], b["xMax"]) - max(a["xMin"], b["xMin"]))
    height = max(0.0, min(a["yMax"], b["yMax"]) - max(a["yMin"], b["yMin"]))
    inter = width * height
    union = (a["xMax"] - a["xMin"]) * (a["yMax"] - a["yMin"]) + (b["xMax"] - b["xMin"]) * (b["yMax"] - b["yMin"]) - inter
    return inter / union if union > 0 else 0.0


def match(labels: list[dict], predictions: list[dict], threshold: float = 0.1) -> list[tuple[dict, dict, float]]:
    """依 IoU 配對同種類的標註與預測（最佳配對：小規模時窮舉，否則貪婪）。"""
    pairs = []
    for kind in ("fish", "plant", "hardscape"):
        ls = [l for l in labels if l["kind"] == kind]
        ps = [p for p in predictions if p["kind"] == kind]
        scores = [[iou(l["box01"], p["box01"]) for p in ps] for l in ls]
        pairs.extend(_assign(ls, ps, scores, threshold))
    return pairs


def _assign(ls, ps, scores, threshold):
    # 匈牙利演算法的簡化：數量小（≤ 8）時窮舉排列取 IoU 總和最大，否則貪婪。
    import itertools

    if not ls or not ps:
        return []
    if len(ls) <= 8 and len(ps) <= 8:
        best, best_score = [], -1.0
        small, large = (ls, ps) if len(ls) <= len(ps) else (ps, ls)
        transposed = len(ls) > len(ps)
        for perm in itertools.permutations(range(len(large)), len(small)):
            pairs = []
            total = 0.0
            for i, j in enumerate(perm):
                li, pj = (j, i) if transposed else (i, j)
                score = scores[li][pj]
                if score >= threshold:
                    pairs.append((ls[li], ps[pj], score))
                    total += score
            if total > best_score:
                best, best_score = pairs, total
        return best
    candidates = sorted(((scores[i][j], i, j) for i in range(len(ls)) for j in range(len(ps))), reverse=True)
    used_l, used_p, pairs = set(), set(), []
    for score, i, j in candidates:
        if score < threshold or i in used_l or j in used_p:
            continue
        used_l.add(i)
        used_p.add(j)
        pairs.append((ls[i], ps[j], score))
    return pairs


def evaluate_photo(name: str, label: dict, draft: dict, catalog: Catalog, result: PhotoResult) -> None:
    labels = label.get("items", [])
    predictions = draft.get("items", [])
    result.labeled, result.predicted = len(labels), len(predictions)
    result.approximate = sum(1 for p in predictions if p["match"] == "approximate")
    result.unknown = sum(1 for p in predictions if p["match"] == "unknown")
    by_label = {l["labelId"]: l for l in labels}
    by_draft = {p["draftId"]: p for p in predictions}
    pairs = match(labels, predictions)
    result.matched = len(pairs)
    pair_of = {}
    for l, p, score in pairs:
        pair_of[l["labelId"]] = p["draftId"]
        result.ious.append(score)
        ids = [c["catalogId"] for c in p.get("candidates", [])][:3]
        truth = l.get("catalogId", "")
        if not truth:
            # 目錄中沒有的物種：不可以 identified。
            if p["match"] == "identified":
                result.unsupported_identified += 1
        else:
            result.top3_total += 1
            if truth in ids:
                result.top3_hits += 1
            else:
                group = catalog.by_id[truth].taxonGroup if truth in catalog.by_id else None
                if group and any(catalog.by_id.get(i) and catalog.by_id[i].generic and catalog.by_id[i].taxonGroup == group for i in ids):
                    result.top3_generic += 1
                if ids:
                    result.confusions.append((truth, ids[0]))
        if l["kind"] == "fish" and p.get("countEstimate"):
            result.count_errors.append(abs(p["countEstimate"]["suggested"] - int(l.get("count", 1))))
        layer = l.get("layer")
        if layer == "host":
            result.layer_total += 1
            host = by_label.get(l.get("attachedTo", ""), {}).get("labelId")
            if p.get("attachedTo") and host and pair_of.get(host) == p.get("attachedTo"):
                result.layer_hits += 1
        elif layer in ("front", "mid", "back") and l["kind"] != "fish":
            result.layer_total += 1
            if p.get("layerHint") == layer:
                result.layer_hits += 1
    truth_look = label.get("look", {})
    for key in ("colorTempK", "intensity01", "tannin01", "turbidity01"):
        if key in truth_look and key in draft.get("look", {}):
            result.look_errors[key] = abs(float(draft["look"][key]) - float(truth_look[key]))


def percentile(values: list[float], q: float) -> float:
    if not values:
        return 0.0
    ordered = sorted(values)
    index = min(len(ordered) - 1, max(0, round(q * (len(ordered) - 1))))
    return ordered[index]


def summarize(results: list[PhotoResult]) -> dict:
    ok = [r for r in results if r.status == 200]
    top3_total = sum(r.top3_total for r in ok)
    predicted = sum(r.predicted for r in ok)
    look = {}
    for key in ("colorTempK", "intensity01", "tannin01", "turbidity01"):
        values = [r.look_errors[key] for r in ok if key in r.look_errors]
        look[key] = round(statistics.mean(values), 4) if values else None
    confusions = Counter(c for r in ok for c in r.confusions)
    return {
        "photos": len(results),
        "validDrafts": len(ok),
        "validDraftRate": round(len(ok) / len(results), 4) if results else 0.0,
        "firstPassRate": round(sum(1 for r in ok if r.attempts == 1) / len(results), 4) if results else 0.0,
        "top3Accuracy": round(sum(r.top3_hits for r in ok) / top3_total, 4) if top3_total else None,
        "top3GenericPartial": round(sum(r.top3_generic for r in ok) / top3_total, 4) if top3_total else None,
        "meanIoU": round(statistics.mean([v for r in ok for v in r.ious]), 4) if any(r.ious for r in ok) else None,
        "recall": round(sum(r.matched for r in ok) / max(1, sum(r.labeled for r in ok)), 4),
        "countMeanAbsError": round(statistics.mean([v for r in ok for v in r.count_errors]), 3) if any(r.count_errors for r in ok) else None,
        "layerAccuracy": round(sum(r.layer_hits for r in ok) / max(1, sum(r.layer_total for r in ok)), 4) if any(r.layer_total for r in ok) else None,
        "lookMeanAbsError": look,
        "approximateRatio": round(sum(r.approximate for r in ok) / predicted, 4) if predicted else 0.0,
        "unknownRatio": round(sum(r.unknown for r in ok) / predicted, 4) if predicted else 0.0,
        "unsupportedIdentified": sum(r.unsupported_identified for r in ok),
        "costPerPhotoUsd": round(statistics.mean([r.cost_usd for r in ok]), 5) if ok else 0.0,
        "latencyP50Ms": round(percentile([r.latency_ms for r in results], 0.5)),
        "latencyP95Ms": round(percentile([r.latency_ms for r in results], 0.95)),
        "topConfusions": [{"label": a, "predicted": b, "count": n} for (a, b), n in confusions.most_common(10)],
        "failures": [{"photo": r.name, "status": r.status} for r in results if r.status != 200],
    }


def markdown(summary: dict, model: str, prompt: str, results: list[PhotoResult]) -> str:
    lines = [f"# 辨識評估報告：{model}／{prompt}（{date.today().isoformat()}）", "",
             f"照片 {summary['photos']} 張，合法草稿 {summary['validDrafts']} 張（{summary['validDraftRate']:.0%}），JSON 一次通過率 {summary['firstPassRate']:.0%}。", "",
             "| 指標 | 數值 |", "| --- | --- |"]
    labels = {
        "top3Accuracy": "物種 Top-3 準確率", "top3GenericPartial": "以類群通用項目部分正確", "meanIoU": "邊界框平均 IoU",
        "recall": "標註項目的配對率", "countMeanAbsError": "魚的數量平均誤差（條）", "layerAccuracy": "圖層／附生正確率",
        "approximateRatio": "approximate 比例", "unknownRatio": "unknown 比例", "unsupportedIdentified": "不支援的物種被標為 identified（必須為 0）",
        "costPerPhotoUsd": "每張成本（美元）", "latencyP50Ms": "延遲 p50（ms）", "latencyP95Ms": "延遲 p95（ms）",
    }
    for key, title in labels.items():
        value = summary[key]
        lines.append(f"| {title} | {'—' if value is None else value} |")
    lines += ["", "燈光與水色的平均絕對誤差：" + "、".join(f"{k} {v}" for k, v in summary["lookMeanAbsError"].items()), ""]
    if summary["topConfusions"]:
        lines += ["## 最常見的誤判（擴充目錄的依據）", "", "| 標註 | 預測第一名 | 次數 |", "| --- | --- | --- |"]
        lines += [f"| `{c['label']}` | `{c['predicted']}` | {c['count']} |" for c in summary["topConfusions"]]
        lines.append("")
    lines += ["## 每張照片", "", "| 照片 | 狀態 | 配對／標註 | Top-3 | 平均 IoU | 延遲 ms |", "| --- | --- | --- | --- | --- | --- |"]
    for r in results:
        mean_iou = f"{statistics.mean(r.ious):.2f}" if r.ious else "—"
        lines.append(f"| {r.name} | {r.status} | {r.matched}/{r.labeled} | {r.top3_hits}/{r.top3_total} | {mean_iou} | {r.latency_ms:.0f} |")
    return "\n".join(lines) + "\n"


def run(photos: Path, model: str, model_id: str | None, prompt: str, reports: Path, cache: Path) -> tuple[dict, Path]:
    settings = load_settings().model_copy(update={"visionModel": model, "promptVersion": prompt, "devTokens": [TOKEN],
                                                    **({"geminiModelId": model_id} if model_id else {})})
    catalog = Catalog.load(settings.catalog_file)
    client = TestClient(create_app(settings, catalog=catalog, limits=Limits(10_000, 1_000.0)))
    model_name = settings.geminiModelId if model == "gemini" else model
    cache.mkdir(parents=True, exist_ok=True)
    results = []
    for label_path in sorted(photos.glob("*.label.json")):
        label = json.loads(label_path.read_text(encoding="utf-8"))
        if not label.get("license", {}).get("evaluationUse"):
            continue
        photo_path = photos / label["photo"]
        if not photo_path.exists():
            continue
        data = photo_path.read_bytes()
        tank = json.dumps(label["tank"], sort_keys=True)
        key = hashlib.sha256(data + tank.encode() + model_name.encode() + prompt.encode() + catalog.version.encode()).hexdigest()[:24]
        cached = cache / f"{key}.json"
        if cached.exists():
            record = json.loads(cached.read_text(encoding="utf-8"))
        else:
            started = time.monotonic()
            response = client.post("/v1/recognize", headers={"Authorization": f"Bearer {TOKEN}"},
                                   files={"photo": (photo_path.name, data, "image/jpeg")},
                                   data={"tank": tank, "catalogVersion": catalog.version, "clientVersion": "eval"})
            record = {"status": response.status_code, "latencyMs": (time.monotonic() - started) * 1000,
                      "attempts": int(response.headers.get("X-Recognition-Attempts", 0)),
                      "costUsd": float(response.headers.get("X-Recognition-Cost-Usd", 0.0)),
                      "draft": response.json().get("draft") if response.status_code == 200 else None}
            if model != "mock":
                cached.write_text(json.dumps(record), encoding="utf-8")
        result = PhotoResult(label["photo"], record["status"], record["latencyMs"], record["costUsd"], record["attempts"])
        if record["draft"]:
            evaluate_photo(label["photo"], label, record["draft"], catalog, result)
        results.append(result)

    summary = summarize(results)
    summary.update(model=model_name, prompt=prompt, catalogVersion=catalog.version, date=date.today().isoformat())
    reports.mkdir(parents=True, exist_ok=True)
    stem = f"{date.today().isoformat()}-{model_name}-{prompt}"
    (reports / f"{stem}.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    report = reports / f"{stem}.md"
    report.write_text(markdown(summary, model_name, prompt, results), encoding="utf-8")
    return summary, report


def main() -> None:
    parser = argparse.ArgumentParser(description="MyAqua 辨識服務的批次評估")
    parser.add_argument("--photos", type=Path, default=EVAL / "photos")
    parser.add_argument("--model", default="mock", choices=["mock", "gemini"])
    parser.add_argument("--model-id", default=None)
    parser.add_argument("--prompt", default="recognize-v1")
    parser.add_argument("--reports", type=Path, default=EVAL / "reports")
    parser.add_argument("--cache", type=Path, default=EVAL / "cache")
    args = parser.parse_args()
    summary, report = run(args.photos, args.model, args.model_id, args.prompt, args.reports, args.cache)
    print(f"{report}\n照片 {summary['photos']} 張、合法 {summary['validDrafts']}、Top-3 {summary['top3Accuracy']}、IoU {summary['meanIoU']}、"
          f"不支援標為 identified {summary['unsupportedIdentified']}、成本 {summary['costPerPhotoUsd']} 美元、p95 {summary['latencyP95Ms']} ms")


if __name__ == "__main__":
    main()

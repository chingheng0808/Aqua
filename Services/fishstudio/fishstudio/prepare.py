"""建立魚種資料夾（species.md、images/、SOURCES.json）。

A. 使用者上傳照片＋描述：照片轉正縮圖去 EXIF；Gemini 只整理使用者提供的內容，不補外部來源。
B. 只給魚名：從維基百科（中文→英文）取條目摘要與 Wikimedia Commons 圖片（附授權），Gemini 只依這些來源整理。
預設不使用 Google Search grounding：其查詢次數由模型決定、每次另計費，無法保證不超過每隻魚的上限。
"""
from __future__ import annotations

import io
import json
import re
import urllib.error
import urllib.parse
import urllib.request
from datetime import datetime
from pathlib import Path
from typing import Callable, Literal

from PIL import Image, ImageOps
from pydantic import BaseModel, Field, ValidationError

from .gemini import Gemini, GeminiError, Request
from .imaging import normalized_jpeg
from .jobs import StepContext, StepFailed
from .ledger import TAIPEI
from .species import (LONG_EDGE_PX, MAX_IMAGES, SPECIES_FILE, SourceEntry, SpeciesMeta, render_species, sha256_file,
                      write_sources)

REQUEST_FILE = "request.json"
USER_AGENT = "MyAquaFishStudio/0.1 (personal aquarium tool)"
Fetch = Callable[[str], bytes]


class CreateRequest(BaseModel):
    mode: Literal["upload", "search"]
    nameZh: str = Field(min_length=1, max_length=40)
    description: str = Field(default="", max_length=4000)
    scientificName: str | None = Field(default=None, max_length=120)
    lengthCm: float | None = Field(default=None, ge=0.8, le=60)


class NameGuess(BaseModel):
    scientificName: str
    englishName: str = ""
    confidence: float = Field(ge=0, le=1)


class SpeciesDraft(BaseModel):
    """Gemini 的結構化輸出；正文由程式組裝，避免模型自行編造來源連結。"""

    id: str
    scientificName: str
    aliases: list[str] = Field(default_factory=list)
    lengthCm: float
    bodyShape: Literal["slender", "fusiform", "deep", "diamond", "elongated", "flat"]
    background: Literal["dark", "light"]
    appearancePrompt: str
    temperament: Literal["peaceful", "semi_aggressive", "aggressive"]
    zone: Literal["top", "mid", "bottom"]
    minGroupSize: int
    minTankLiters: float
    origin: str
    adultLength: str
    temperature: str
    ph: str
    hardness: str
    tank: str
    appearanceZh: str
    behaviorZh: str
    dietZh: str
    notesZh: str


def safe_folder_name(name: str) -> str:
    name = name.strip()
    if not name or len(name) > 40 or any(ch in name for ch in '/\\:*?"<>|') or name.startswith(".") or name in {"..", "."}:
        raise ValueError("魚名不可為空、過長或含路徑字元")
    return name


def save_image(data: bytes, target_dir: Path, stem: str) -> Path:
    """轉正、縮至長邊 2048、移除 EXIF，存成 JPEG。無法辨識的檔案直接拒絕。"""
    try:
        with Image.open(io.BytesIO(data)) as image:
            image = ImageOps.exif_transpose(image).convert("RGB")
    except Exception:  # noqa: BLE001 — Pillow 對壞檔丟出多種錯誤
        raise ValueError("無法讀取的圖片") from None
    image.thumbnail((LONG_EDGE_PX, LONG_EDGE_PX), Image.Resampling.LANCZOS)
    target_dir.mkdir(parents=True, exist_ok=True)
    path = target_dir / f"{stem}.jpg"
    image.save(path, format="JPEG", quality=90)
    return path


def create_draft(root: Path, request: CreateRequest, uploads: list[bytes]) -> Path:
    """寫入待整理的資料夾；species.md 由工作中的 prepare 步驟產生（費用計入同一隻魚）。"""
    folder = root / safe_folder_name(request.nameZh)
    if folder.exists():
        raise FileExistsError(f"「{request.nameZh}」已存在")
    if request.mode == "upload" and not uploads:
        raise ValueError("上傳模式至少需要一張照片")
    if len(uploads) > MAX_IMAGES:
        raise ValueError(f"最多 {MAX_IMAGES} 張照片")
    folder.mkdir(parents=True)
    try:
        now = datetime.now(TAIPEI).replace(microsecond=0)
        sources = []
        for index, data in enumerate(uploads, 1):
            path = save_image(data, folder / "images", f"user_{index:02d}")
            sources.append(SourceEntry(file=path.name, origin="user", retrievedAt=now, sha256=sha256_file(path)))
        if sources:
            write_sources(folder, sources)
        (folder / "work").mkdir()
        (folder / "work" / REQUEST_FILE).write_text(request.model_dump_json(indent=2), encoding="utf-8")
    except Exception:
        import shutil

        shutil.rmtree(folder)  # 只刪除本函式剛建立的資料夾
        raise
    return folder


# ---------------- 維基百科／Commons ----------------

_last_request = [0.0]
MIN_INTERVAL_SECONDS = 0.5
MAX_RETRY_WAIT_SECONDS = 10.0


def http_fetch(url: str, contact: str = "", sleep=None, clock=None) -> bytes:
    """Wikimedia 依 User-Agent 決定配額；有聯絡方式（設定檔 wikimediaContact）時配額較高。
    請求之間至少間隔 0.5 秒；遇到 429 依 Retry-After（最多 10 秒）等待後重試，最多 2 次。"""
    import time  # noqa: PLC0415

    sleep = sleep or time.sleep
    clock = clock or time.monotonic
    agent = f"MyAquaFishStudio/0.1 ({contact})" if contact else USER_AGENT
    for attempt in range(3):
        wait = MIN_INTERVAL_SECONDS - (clock() - _last_request[0])
        if wait > 0:
            sleep(wait)
        _last_request[0] = clock()
        request = urllib.request.Request(url, headers={"User-Agent": agent})
        try:
            with urllib.request.urlopen(request, timeout=30) as response:  # noqa: S310 — 僅限固定的 https 網域
                return response.read(20 * 1024 * 1024)
        except urllib.error.HTTPError as error:
            if error.code != 429 or attempt == 2:
                raise
            try:
                retry = float(error.headers.get("Retry-After", "2")) if error.headers else 2.0
            except ValueError:
                retry = 2.0
            sleep(min(MAX_RETRY_WAIT_SECONDS, max(1.0, retry)) * (attempt + 1))
    raise RuntimeError("unreachable")


def _api(fetch: Fetch, host: str, params: dict) -> dict:
    query = urllib.parse.urlencode({**params, "format": "json", "formatversion": 2})
    return json.loads(fetch(f"https://{host}/w/api.php?{query}"))


def _strip_html(text: str) -> str:
    return re.sub(r"<[^>]+>", "", text or "").strip()


def _zh_page(fetch: Fetch, title: str) -> dict | None:
    zh = _api(fetch, "zh.wikipedia.org", dict(action="query", titles=title, redirects=1, prop="extracts|langlinks",
                                             explaintext=1, exchars=6000, lllang="en", variant="zh-tw"))
    pages = [p for p in zh.get("query", {}).get("pages", []) if not p.get("missing")]
    return pages[0] if pages and pages[0].get("extract", "").strip() else None


def wiki_research(name: str, scientific: str | None, fetch: Fetch, resolve: Callable[[str], str | None] | None = None) -> dict:
    """回傳 {articles, images, resolvedScientific}；找不到條目時拋出 StepFailed。
    中文名查不到條目且沒有學名時，以 resolve（Gemini 推定學名）再用學名查一次。"""
    articles = []
    resolved = None
    page = _zh_page(fetch, scientific or name)
    if page is None and not scientific and resolve is not None:
        resolved = resolve(name)
        if resolved:
            scientific = resolved
            page = _zh_page(fetch, resolved)
    pages = [page] if page else []
    en_title = scientific
    if pages:
        page = pages[0]
        articles.append(dict(lang="zh", title=page["title"], url=f"https://zh.wikipedia.org/zh-tw/{urllib.parse.quote(page['title'])}",
                             extract=page.get("extract", "")))
        links = page.get("langlinks") or []
        en_title = links[0]["title"] if links else en_title
    if en_title:
        en = _api(fetch, "en.wikipedia.org", dict(action="query", titles=en_title, redirects=1, prop="extracts|pageimages|images",
                                                 explaintext=1, exchars=8000, piprop="name", imlimit=40))
        en_pages = [p for p in en.get("query", {}).get("pages", []) if not p.get("missing")]
        if en_pages:
            page = en_pages[0]
            articles.append(dict(lang="en", title=page["title"], url=f"https://en.wikipedia.org/wiki/{urllib.parse.quote(page['title'].replace(' ', '_'))}",
                                 extract=page.get("extract", ""), pageimage=page.get("pageimage"),
                                 images=[i["title"] for i in page.get("images", [])]))
    if not articles or not any(a["extract"].strip() for a in articles):
        hint = f"（AI 推定學名 {resolved} 也查不到）" if resolved else ""
        raise StepFailed(f"維基百科找不到「{name}」的條目{hint}；請提供學名，或改用「上傳照片與描述」")
    images = []
    en_article = next((a for a in articles if a["lang"] == "en"), None)
    if en_article:
        candidates = ([f"File:{en_article['pageimage']}"] if en_article.get("pageimage") else []) + en_article.get("images", [])
        candidates = [c for c in dict.fromkeys(candidates) if re.search(r"\.(jpe?g|png)$", c, re.I) and not re.search(r"map|range|distribution|icon|logo", c, re.I)]
        if candidates:
            info = _api(fetch, "commons.wikimedia.org", dict(action="query", titles="|".join(candidates[:10]), prop="imageinfo",
                                                             iiprop="url|extmetadata", iiurlwidth=1600))
            for page in info.get("query", {}).get("pages", []):
                ii = (page.get("imageinfo") or [{}])[0]
                meta = ii.get("extmetadata", {})
                license_name = _strip_html(meta.get("LicenseShortName", {}).get("value", ""))
                if not ii.get("thumburl") or not license_name:
                    continue  # 授權不明的圖不下載
                images.append(dict(url=ii["thumburl"], page=ii.get("descriptionurl"), license=license_name,
                                   author=_strip_html(meta.get("Artist", {}).get("value", ""))[:200]))
                if len(images) >= 3:
                    break
    for image in images:
        image["data"] = fetch(image["url"])
    return dict(articles=articles, images=images, resolvedScientific=resolved)


# ---------------- prepare 步驟 ----------------

def _draft_prompt(request: CreateRequest, sources_text: str, user_mode: bool) -> str:
    basis = ("the user's own description and attached photos ONLY" if user_mode else "the Wikipedia extracts below ONLY")
    return (f"You are preparing a species data sheet for an aquarium simulation, for the fish called 「{request.nameZh}」"
            + (f" (scientific name given by the user: {request.scientificName})" if request.scientificName else "")
            + (f", adult total length given by the user: {request.lengthCm} cm" if request.lengthCm else "")
            + f". Use {basis}. Never invent facts: when a value is not supported by the given material write 資料不足 for the text fields "
            "and choose the most conservative option for enumerations. Text fields ending in Zh and the fields origin, adultLength, "
            "temperature, ph, hardness, tank must be written in Traditional Chinese (zh-TW). id: lowercase ASCII snake_case English common "
            "name, 2-40 chars. lengthCm: adult total length including the tail fin. background: light only if the fish body is mostly black "
            "or very dark, else dark. appearancePrompt: 40-120 English words describing only visible appearance for an image generator: body "
            "shape, base colours, markings with their exact positions, and every fin's shape and colour; do not rely on the common name. "
            "If the photos show several colour varieties, describe the one shown most clearly.\n\n" + sources_text)


def _body(request: CreateRequest, draft: SpeciesDraft, citations: list[tuple[str, str]], image_links: list[tuple[str, str, str]]) -> str:
    cite = "".join(f"[（{label}）]({url})" for label, url in citations)
    rows = [("中文俗名／學名", f"{request.nameZh}（*{draft.scientificName}*）"), ("原產地", draft.origin), ("成魚體長", draft.adultLength),
            ("建議水溫", draft.temperature), ("建議 pH 值", draft.ph), ("建議硬度", draft.hardness), ("建議魚缸大小", draft.tank)]
    table = "\n".join(f"| **{k}** | {v}{cite if v != '資料不足' else ''} |" for k, v in rows)
    images = "\n".join(f"  * [{title}]({url})（授權：{license}）" for title, url, license in image_links) or "  * 使用者提供的照片"
    refs = "\n".join(f"  * [{label}]({url})" for label, url in citations) or "  * 使用者提供的描述（未經外部來源查證）"
    return (f"# {request.nameZh}（*{draft.scientificName}*）物種資料\n\n## 基本規格與水質建議\n\n| 項目 | 參考數值／資訊 |\n| :--- | :--- |\n{table}\n\n"
            f"## 外觀特徵與辨識要點\n\n{draft.appearanceZh}\n\n## 習性、食性與飼養注意\n\n* **習性**：{draft.behaviorZh}\n* **食性**：{draft.dietZh}\n"
            f"* **飼養注意**：{draft.notesZh}\n\n## 網路圖片與資料來源連結\n\n* **圖片連結**：\n{images}\n* **參考資料來源**：\n{refs}\n")


def prepare_step(context: StepContext) -> None:
    folder = context.folder
    if (folder / SPECIES_FILE).exists() or any(folder.glob("*.md")):
        return  # 既有資料夾（手動或先前已整理）
    request_path = context.work / REQUEST_FILE
    if not request_path.exists():
        raise StepFailed("缺少 species.md，也沒有待整理的建立請求")
    request = CreateRequest.model_validate_json(request_path.read_text(encoding="utf-8"))
    settings = context.services["settings"]
    gemini: Gemini = context.services["gemini"]
    now = datetime.now(TAIPEI).replace(microsecond=0)
    citations: list[tuple[str, str]] = []
    image_links: list[tuple[str, str, str]] = []
    images_for_model = []
    research: dict = {}
    if request.mode == "upload":
        sources_text = f"User description (may be empty):\n{request.description or '（無）'}"
        images_for_model = [(normalized_jpeg(p, 768), "image/jpeg") for p in sorted((folder / "images").glob("*.jpg"))[:3]]
    else:
        fetch = context.services.get("fetch") or (lambda url: http_fetch(url, settings.wikimediaContact))

        def resolve(name: str) -> str | None:
            """中文商品名常不是維基百科條目名稱：請 Gemini 推定學名（不連網搜尋），信心不足就放棄。"""
            try:
                guess = gemini.json(context, "resolve_name", Request(
                model=settings.models.text, images=[], max_output_tokens=200,
                prompt=(f"「{name}」is a Traditional Chinese (Taiwan) aquarium trade name for a fish. Give the most likely scientific "
                        "name (binomial; genus only if it is a variety or hybrid) and English common name. confidence: 0-1; use a low "
                        "value if the name is ambiguous or you do not know it. Do not invent species.")), NameGuess)
            except GeminiError as error:
                if "JSON" not in str(error):
                    raise  # 連線、金鑰等錯誤照常回報
                return None  # 回應格式不合格：視為推定失敗（費用已記帳）
            if guess.confidence < 0.5 or len(guess.scientificName.split()) == 0:
                return None
            context.warn(f"學名由 AI 推定為 {guess.scientificName}（信心 {guess.confidence:.0%}），請確認是否為同一種魚")
            return guess.scientificName.strip()

        try:
            research = wiki_research(request.nameZh, request.scientificName, fetch, resolve)
        except urllib.error.HTTPError as exc:
            if exc.code == 429:
                raise StepFailed("維基百科暫時限制連線次數（429），請稍後再試，或改用「上傳照片與描述」；尚未產生費用") from None
            raise StepFailed(f"維基百科回應錯誤 {exc.code}；尚未產生費用") from None
        except (urllib.error.URLError, TimeoutError, json.JSONDecodeError) as exc:
            raise StepFailed(f"無法連線維基百科（{type(exc).__name__}）；尚未產生費用") from None
        citations = [(f"維基百科（{'中文' if a['lang'] == 'zh' else '英文'}）", a["url"]) for a in research["articles"]]
        sources_text = "\n\n".join(f"Wikipedia ({a['lang']}) — {a['title']}:\n{a['extract'][:7000]}" for a in research["articles"])
        if request.description:
            sources_text += f"\n\nUser notes:\n{request.description}"
        if not research["images"]:
            raise StepFailed("維基共享資源沒有授權明確的照片；請改用上傳照片模式")
        sources = []
        for index, image in enumerate(research["images"], 1):
            path = save_image(image["data"], folder / "images", f"wiki_{index:02d}")
            sources.append(SourceEntry(file=path.name, origin="web", url=image["url"], page=image.get("page"), license=image["license"],
                                       retrievedAt=now, sha256=sha256_file(path)))
            image_links.append((image.get("author") or path.name, image.get("page") or image["url"], image["license"]))
        write_sources(folder, sources)
        images_for_model = [(normalized_jpeg(folder / "images" / s.file, 768), "image/jpeg") for s in sources]
    draft = gemini.json(context, "prepare", Request(model=settings.models.text, prompt=_draft_prompt(request, sources_text, request.mode == "upload"),
                                                    images=images_for_model, max_output_tokens=3000), SpeciesDraft)
    try:
        meta = SpeciesMeta(id=draft.id, nameZh=folder.name,
                           scientificName=request.scientificName or (research.get("resolvedScientific") if request.mode == "search" else None) or draft.scientificName,
                           aliases=draft.aliases[:8], lengthCm=request.lengthCm or draft.lengthCm, bodyShape=draft.bodyShape,
                           background=draft.background, appearancePrompt=draft.appearancePrompt, temperament=draft.temperament,
                           zone=draft.zone, minGroupSize=max(1, min(50, draft.minGroupSize)),
                           minTankLiters=max(1.0, min(2000.0, draft.minTankLiters)),
                           source="user" if request.mode == "upload" else "search", updatedAt=now)
    except ValidationError as error:
        raise StepFailed(f"AI 整理的魚種資料不合格：{error.errors()[0]['loc'][0]} {error.errors()[0]['msg']}") from None
    if request.mode == "upload":
        context.warn("魚種資料僅依使用者描述整理，未經外部來源查證")
    (folder / SPECIES_FILE).write_text(render_species(meta, _body(request, draft, citations, image_links)), encoding="utf-8")

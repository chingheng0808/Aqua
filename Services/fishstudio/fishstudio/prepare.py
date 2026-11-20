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
from .jobs import NeedsConfirmation, StepContext, StepFailed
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
    # 學名的來源：user（玩家輸入）或 ai（AI 推定後經玩家確認）
    scientificSource: Literal["user", "ai"] = "user"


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
MIN_INTERVAL_SECONDS = 1.0
MAX_RETRY_WAIT_SECONDS = 30.0
RETRIES = 4  # 429 時依序等待 5、10、15、20 秒（或 Retry-After，較長者），整理資料是背景工作，可以等


def http_fetch(url: str, contact: str = "", sleep=None, clock=None) -> bytes:
    """Wikimedia 依 User-Agent 決定配額；有聯絡方式（設定檔 wikimediaContact）時配額較高。
    請求之間至少間隔 1 秒；遇到 429（Wikimedia 對短時間大量請求的限流）逐次加長等待後重試，最多 4 次。"""
    import time  # noqa: PLC0415

    sleep = sleep or time.sleep
    clock = clock or time.monotonic
    agent = f"MyAquaFishStudio/0.1 ({contact})" if contact else USER_AGENT
    for attempt in range(RETRIES + 1):
        wait = MIN_INTERVAL_SECONDS - (clock() - _last_request[0])
        if wait > 0:
            sleep(wait)
        _last_request[0] = clock()
        request = urllib.request.Request(url, headers={"User-Agent": agent})
        try:
            with urllib.request.urlopen(request, timeout=30) as response:  # noqa: S310 — 僅限固定的 https 網域
                return response.read(20 * 1024 * 1024)
        except urllib.error.HTTPError as error:
            if error.code != 429 or attempt == RETRIES:
                raise
            try:
                retry = float(error.headers.get("Retry-After", "0")) if error.headers else 0.0
            except ValueError:
                retry = 0.0
            sleep(min(MAX_RETRY_WAIT_SECONDS, max(retry, 5.0 * (attempt + 1))))
    raise RuntimeError("unreachable")


def cached_fetch(fetch: Fetch, path: Path) -> Fetch:
    """同一隻魚的維基百科 API 回應存在 work/wiki_cache.json：確認學名後繼續時不必重查，減少被限流的機會。圖片不快取。"""
    cache: dict[str, str] = {}
    if path.is_file():
        try:
            cache = json.loads(path.read_text(encoding="utf-8"))
        except json.JSONDecodeError:
            cache = {}

    def wrapped(url: str) -> bytes:
        if "/w/api.php?" not in url:
            return fetch(url)
        if url not in cache:
            cache[url] = fetch(url).decode("utf-8")
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(json.dumps(cache, ensure_ascii=False), encoding="utf-8")
        return cache[url].encode("utf-8")

    return wrapped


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


def _en_page(fetch: Fetch, title: str) -> dict | None:
    en = _api(fetch, "en.wikipedia.org", dict(action="query", titles=title, redirects=1, prop="extracts|pageimages|images",
                                             explaintext=1, exchars=8000, piprop="name", imlimit=40))
    pages = [p for p in en.get("query", {}).get("pages", []) if not p.get("missing")]
    return pages[0] if pages and pages[0].get("extract", "").strip() else None


IMAGE_FILE = re.compile(r"\.(jpe?g|png)$", re.I)
NOT_A_PHOTO = re.compile(r"map|range|distribution|icon|logo|drawing|illustration|skeleton", re.I)


def _commons_search(fetch: Fetch, scientific: str) -> list[str]:
    """維基共享資源的檔案搜尋（沒有物種條目的魚常仍有照片）。"""
    result = _api(fetch, "commons.wikimedia.org", dict(action="query", list="search", srsearch=f'"{scientific}"', srnamespace=6, srlimit=10))
    return [item["title"] for item in result.get("query", {}).get("search", [])]


def _licensed_images(fetch: Fetch, file_titles: list[str], limit: int) -> list[dict]:
    candidates = [t for t in dict.fromkeys(file_titles) if IMAGE_FILE.search(t) and not NOT_A_PHOTO.search(t)]
    if not candidates:
        return []
    # 960 px 是 Wikimedia 的標準縮圖寬度，較容易直接由 CDN 快取供應，不會打到被限流的原始伺服器。
    info = _api(fetch, "commons.wikimedia.org", dict(action="query", titles="|".join(candidates[:10]), prop="imageinfo",
                                                     iiprop="url|extmetadata", iiurlwidth=960))
    images = []
    for page in info.get("query", {}).get("pages", []):
        ii = (page.get("imageinfo") or [{}])[0]
        meta = ii.get("extmetadata", {})
        license_name = _strip_html(meta.get("LicenseShortName", {}).get("value", ""))
        if not ii.get("thumburl") or not license_name:
            continue  # 授權不明的圖不下載
        images.append(dict(url=ii["thumburl"], page=ii.get("descriptionurl"), license=license_name,
                           author=_strip_html(meta.get("Artist", {}).get("value", ""))[:200]))
        if len(images) >= limit:
            break
    return images


def wiki_research(name: str, scientific: str | None, fetch: Fetch, image_limit: int = 3) -> dict:
    """依中文名（或學名）查中英文維基百科條目；英文條目沒有照片或沒有條目時，從維基共享資源搜尋授權明確的照片。
    回傳 {articles, images}；條目可能為空（只有照片），兩者都沒有才由呼叫端判斷失敗。"""
    articles = []
    zh = _zh_page(fetch, scientific or name)
    en_title = scientific
    if zh is not None:
        articles.append(dict(lang="zh", title=zh["title"], url=f"https://zh.wikipedia.org/zh-tw/{urllib.parse.quote(zh['title'])}",
                             extract=zh.get("extract", "")))
        links = zh.get("langlinks") or []
        en_title = links[0]["title"] if links else en_title
    en = _en_page(fetch, en_title) if en_title else None
    files: list[str] = []
    if en is not None:
        articles.append(dict(lang="en", title=en["title"], url=f"https://en.wikipedia.org/wiki/{urllib.parse.quote(en['title'].replace(' ', '_'))}",
                             extract=en.get("extract", "")))
        files = ([f"File:{en['pageimage']}"] if en.get("pageimage") else []) + [i["title"] for i in en.get("images", [])]
    # 多取幾張候選：某張下載被限流（429）或失敗時換下一張。
    candidates = _licensed_images(fetch, files, image_limit + 3)
    if not candidates and scientific:
        candidates = _licensed_images(fetch, _commons_search(fetch, scientific), image_limit + 3)
    images, download_errors = [], []
    for image in candidates:
        if len(images) >= image_limit:
            break
        try:
            image["data"] = fetch(image["url"])
            images.append(image)
        except urllib.error.HTTPError as error:
            download_errors.append(error.code)
        except (urllib.error.URLError, TimeoutError) as error:
            download_errors.append(type(error).__name__)
    return dict(articles=articles, images=images, candidateCount=len(candidates), downloadErrors=download_errors)


# ---------------- prepare 步驟 ----------------

def _draft_prompt(request: CreateRequest, sources_text: str, basis: str) -> str:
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
    fallback = "  * 使用者提供的描述（未經外部來源查證）" if request.mode == "upload" else "  * 維基百科沒有此物種的條目；由 AI 依物種知識整理（未經外部來源查證）"
    refs = "\n".join(f"  * [{label}]({url})" for label, url in citations) or fallback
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
        fetch = cached_fetch(context.services.get("fetch") or (lambda url: http_fetch(url, settings.wikimediaContact)),
                             context.work / "wiki_cache.json")

        def guess_name(name: str) -> NameGuess | None:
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
            if guess.confidence < 0.5 or not guess.scientificName.strip():
                return None
            return guess

        try:
            scientific = request.scientificName
            if not scientific and _zh_page(fetch, request.nameZh) is None:
                guess = guess_name(request.nameZh)
                if guess is None:
                    raise StepFailed(f"維基百科找不到「{request.nameZh}」的條目，AI 也無法確定是哪一種魚；請填寫學名後重試，或改用「上傳照片與描述」")
                # AI 推定的學名要玩家確認後才繼續（在任何付費圖片之前暫停）。
                evidence = wiki_research(request.nameZh, guess.scientificName.strip(), fetch, image_limit=1)
                payload = dict(scientificName=guess.scientificName.strip(), englishName=guess.englishName.strip(),
                               confidence=round(guess.confidence, 2),
                               articles=[dict(title=a["title"], url=a["url"]) for a in evidence["articles"]],
                               image=None)
                if evidence["images"]:
                    image = evidence["images"][0]
                    save_image(image["data"], context.work, "candidate")
                    payload["image"] = dict(page=image.get("page") or image["url"], license=image["license"], author=image.get("author", ""))
                elif evidence["downloadErrors"]:
                    # 照片下載被限流不影響確認：仍請玩家確認學名，只是沒有照片可比對。
                    payload["imageUnavailable"] = True
                where = ("維基百科有條目：" + "、".join(a["title"] for a in evidence["articles"])) if evidence["articles"] else "維基百科沒有此物種條目"
                raise NeedsConfirmation(f"AI 推定「{request.nameZh}」是 {payload['scientificName']}（信心 {guess.confidence:.0%}；{where}），請確認", payload)
            research = wiki_research(request.nameZh, scientific, fetch)
        except urllib.error.HTTPError as exc:
            if exc.code == 429:
                raise StepFailed("維基百科暫時限制連線次數（429），請稍後再按「續跑」，或改用「上傳照片與描述」；尚未產生圖片費用") from None
            raise StepFailed(f"維基百科回應錯誤 {exc.code}；尚未產生圖片費用") from None
        except (urllib.error.URLError, TimeoutError, json.JSONDecodeError) as exc:
            raise StepFailed(f"無法連線維基百科（{type(exc).__name__}）；尚未產生圖片費用") from None
        if not research["images"] and research.get("downloadErrors"):
            raise StepFailed("維基共享資源的照片暫時無法下載（限流），請稍後按「續跑」；已查到的資料已保存，不會重複查詢")
        if not research["articles"] and not research["images"]:
            target = scientific or request.nameZh
            raise StepFailed(f"維基百科與維基共享資源都找不到「{target}」；請確認學名，或改用「上傳照片與描述」")
        citations = [(f"維基百科（{'中文' if a['lang'] == 'zh' else '英文'}）", a["url"]) for a in research["articles"]]
        if research["articles"]:
            basis = "the Wikipedia extracts below ONLY"
            sources_text = "\n\n".join(f"Wikipedia ({a['lang']}) — {a['title']}:\n{a['extract'][:7000]}" for a in research["articles"])
        else:
            basis = (f"your own knowledge of the species {scientific} and the attached licensed photos; no Wikipedia article exists, "
                     "so be conservative and write 資料不足 whenever you are not sure")
            sources_text = "No Wikipedia article is available for this species."
            context.warn("維基百科沒有此物種條目，資料由 AI 依物種知識整理，未經外部來源查證")
        if request.scientificSource == "ai":
            context.warn(f"學名 {scientific} 由 AI 推定，已經玩家確認")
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
    if request.mode == "upload":
        basis = "the user's own description and attached photos ONLY"
    draft = gemini.json(context, "prepare", Request(model=settings.models.text, prompt=_draft_prompt(request, sources_text, basis),
                                                    images=images_for_model, max_output_tokens=3000), SpeciesDraft)
    try:
        meta = SpeciesMeta(id=draft.id, nameZh=folder.name,
                           scientificName=request.scientificName or draft.scientificName,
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

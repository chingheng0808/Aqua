"""myFish 魚種資料夾（schemaVersion 1）的讀寫與驗證；規格見 fish-kit/making/myFish/README.md。

驗證結果分 error（不可進入生成）與 warning（可生成，但應處理）。舊樣本（沒有 front matter 的單一 .md）
視為 legacy，可讀取正文，但須遷移後才能生成。
"""
from __future__ import annotations

import hashlib
import json
import re
from dataclasses import dataclass, field
from datetime import datetime
from pathlib import Path
from typing import Literal

import yaml
from pydantic import BaseModel, ConfigDict, Field, ValidationError, field_validator, model_validator

SCHEMA_VERSION = 1
SPECIES_FILE = "species.md"
SOURCES_FILE = "SOURCES.json"
IMAGE_SUFFIXES = {".jpg", ".jpeg", ".png", ".webp", ".heic", ".heif", ".avif", ".tif", ".tiff"}
MAX_IMAGES = 6
LONG_EDGE_PX = 2048
ID_PATTERN = re.compile(r"^[a-z][a-z0-9_]{1,39}$")
FRONT_MATTER = re.compile(r"\A﻿?---\r?\n(.*?)\r?\n---\r?\n?(.*)\Z", re.S)

BodyShape = Literal["slender", "fusiform", "deep", "diamond", "elongated", "flat"]
# fishgen 的 width（半厚度／半高度）預設值；flat 另以 fishgen 的 flat 模式建模。
DEFAULT_WIDTH = {"slender": 0.45, "fusiform": 0.6, "deep": 0.42, "diamond": 0.45, "elongated": 0.3, "flat": 0.16}
BACKGROUND_HEX = {"dark": "#2f2f30", "light": "#77777a"}


class SpeciesMeta(BaseModel):
    """species.md 的 YAML front matter；機器只讀這段。"""

    model_config = ConfigDict(extra="forbid")

    schemaVersion: Literal[1] = 1
    id: str
    nameZh: str = Field(min_length=1, max_length=40)
    scientificName: str = Field(min_length=1, max_length=120)
    aliases: list[str] = Field(default_factory=list)
    lengthCm: float = Field(ge=0.8, le=60)
    bodyShape: BodyShape
    widthRatio: float | None = Field(default=None, ge=0.1, le=1.5)
    background: Literal["dark", "light"] = "dark"
    appearancePrompt: str = Field(min_length=20, max_length=1200)
    temperament: Literal["peaceful", "semi_aggressive", "aggressive"] = "peaceful"
    zone: Literal["top", "mid", "bottom"] = "mid"
    minGroupSize: int = Field(default=1, ge=1, le=50)
    minTankLiters: float = Field(default=20, gt=0, le=2000)
    source: Literal["user", "search", "manual"]
    updatedAt: datetime

    @field_validator("id")
    @classmethod
    def _id(cls, value: str) -> str:
        if not ID_PATTERN.match(value):
            raise ValueError("id 須為小寫英文開頭、只含小寫英數與底線，2–40 字元")
        return value

    @field_validator("appearancePrompt")
    @classmethod
    def _english(cls, value: str) -> str:
        # 生成圖片的提示必須是英文；允許學名等少量非 ASCII 字元。
        non_ascii = sum(1 for ch in value if ord(ch) > 127)
        if non_ascii > len(value) * 0.05:
            raise ValueError("appearancePrompt 須以英文描述外觀")
        return " ".join(value.split())

    @field_validator("updatedAt")
    @classmethod
    def _aware(cls, value: datetime) -> datetime:
        if value.tzinfo is None:
            raise ValueError("updatedAt 須含時區，例如 +08:00")
        return value

    @property
    def width(self) -> float:
        return self.widthRatio if self.widthRatio is not None else DEFAULT_WIDTH[self.bodyShape]

    @property
    def product_id(self) -> str:
        return f"custom.fish.{self.id}"


class SourceEntry(BaseModel):
    """images/SOURCES.json 的一筆：每張參考圖的來源與授權。"""

    model_config = ConfigDict(extra="forbid")

    file: str
    origin: Literal["user", "web", "unknown"]  # unknown：舊樣本未記錄來源
    url: str | None = None
    page: str | None = None
    license: str | None = None
    retrievedAt: datetime
    sha256: str = Field(pattern=r"^[0-9a-f]{64}$")

    @model_validator(mode="after")
    def _web_needs_url(self) -> "SourceEntry":
        if self.origin == "web" and not (self.url or self.page):
            raise ValueError("網路圖片必須記錄 url 或來源頁 page")
        if "/" in self.file or "\\" in self.file:
            raise ValueError("file 只能是 images/ 內的檔名")
        return self


@dataclass
class Report:
    errors: list[str] = field(default_factory=list)
    warnings: list[str] = field(default_factory=list)

    @property
    def ok(self) -> bool:
        return not self.errors


@dataclass
class FishFolder:
    path: Path
    meta: SpeciesMeta | None
    body: str
    markdown: Path | None
    legacy: bool
    images: list[Path]
    sources: list[SourceEntry]
    report: Report


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def split_front_matter(text: str) -> tuple[dict | None, str]:
    match = FRONT_MATTER.match(text)
    if not match:
        return None, text.lstrip("﻿")
    data = yaml.safe_load(match.group(1))
    if not isinstance(data, dict):
        raise ValueError("front matter 必須是 YAML 物件")
    return data, match.group(2).lstrip("\r\n")


def render_species(meta: SpeciesMeta, body: str) -> str:
    data = meta.model_dump(mode="json", exclude_none=True)
    head = yaml.safe_dump(data, allow_unicode=True, sort_keys=False, width=100)
    return f"---\n{head}---\n\n{body.lstrip()}"


def _find_markdown(path: Path, report: Report) -> tuple[Path | None, bool]:
    species = path / SPECIES_FILE
    if species.is_file():
        return species, False
    others = sorted(p for p in path.glob("*.md") if p.name.lower() != "readme.md")
    if len(others) == 1:
        return others[0], True
    if not others:
        report.errors.append("缺少 species.md")
    else:
        report.errors.append("有多份 .md，無法判斷哪一份是魚種描述：" + "、".join(p.name for p in others))
    return None, False


def load_folder(path: Path) -> FishFolder:
    path = Path(path)
    report = Report()
    markdown, legacy = _find_markdown(path, report)
    meta: SpeciesMeta | None = None
    body = ""
    if markdown is not None:
        try:
            data, body = split_front_matter(markdown.read_text(encoding="utf-8"))
        except (ValueError, yaml.YAMLError) as error:
            report.errors.append(f"{markdown.name} 的 front matter 無法解析：{error}")
            data = None
        if data is None:
            legacy = True
            if not report.errors:
                report.errors.append(f"{markdown.name} 沒有 front matter，須遷移為 species.md 後才能生成")
        else:
            try:
                meta = SpeciesMeta.model_validate(data)
            except ValidationError as error:
                for item in error.errors():
                    where = ".".join(str(part) for part in item["loc"]) or "front matter"
                    report.errors.append(f"{where}：{item['msg']}")
            if legacy and meta is not None:
                report.warnings.append(f"描述檔應命名為 species.md（目前為 {markdown.name}）")
    if meta is not None and meta.nameZh != path.name:
        report.errors.append(f"資料夾名稱「{path.name}」須與 nameZh「{meta.nameZh}」相同")

    images_dir = path / "images"
    images = sorted(p for p in images_dir.glob("*") if p.is_file() and p.suffix.lower() in IMAGE_SUFFIXES) if images_dir.is_dir() else []
    if not images:
        report.errors.append("images/ 至少需要一張參考照片")
    elif len(images) > MAX_IMAGES:
        report.errors.append(f"images/ 最多 {MAX_IMAGES} 張（目前 {len(images)} 張）")

    sources: list[SourceEntry] = []
    sources_path = images_dir / SOURCES_FILE
    if not sources_path.is_file():
        report.errors.append("缺少 images/SOURCES.json")
    else:
        try:
            raw = json.loads(sources_path.read_text(encoding="utf-8"))
            if not isinstance(raw, list):
                raise ValueError("SOURCES.json 必須是陣列")
            sources = [SourceEntry.model_validate(item) for item in raw]
        except (ValueError, ValidationError) as error:
            report.errors.append(f"SOURCES.json 格式錯誤：{error}")
        by_file = {entry.file: entry for entry in sources}
        if len(by_file) != len(sources):
            report.errors.append("SOURCES.json 有重複的 file")
        for image in images:
            entry = by_file.get(image.name)
            if entry is None:
                report.errors.append(f"SOURCES.json 缺少 {image.name} 的來源")
            elif entry.sha256 != sha256_file(image):
                report.errors.append(f"{image.name} 的 sha256 與 SOURCES.json 不符（檔案被替換？）")
        for name in set(by_file) - {image.name for image in images}:
            report.errors.append(f"SOURCES.json 記錄的 {name} 不存在")
        for entry in sources:
            if entry.origin == "unknown":
                report.warnings.append(f"{entry.file} 來源未記錄，只能作為生成參考")
            elif entry.origin == "web" and not entry.license:
                report.warnings.append(f"{entry.file} 授權不明，只能作為生成參考")
    return FishFolder(path, meta, body, markdown, legacy, images, sources, report)


def write_sources(path: Path, sources: list[SourceEntry]) -> None:
    data = [entry.model_dump(mode="json", exclude_none=True) for entry in sources]
    (path / "images" / SOURCES_FILE).write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def migrate_legacy(folder: FishFolder, meta: SpeciesMeta, sources: list[SourceEntry]) -> Path:
    """把舊樣本改成 species.md＋SOURCES.json；正文原樣保留，舊檔改名而不刪內容。"""
    if folder.markdown is None:
        raise ValueError("找不到要遷移的描述檔")
    target = folder.path / SPECIES_FILE
    target.write_text(render_species(meta, folder.body), encoding="utf-8")
    if folder.markdown != target:
        folder.markdown.unlink()
    write_sources(folder.path, sources)
    return target


_URL = re.compile(r"\((https?://[^)\s]+)\)")


def _unwrap(url: str) -> str:
    # 舊樣本有些連結包在 google.com/search?q= 內，取出實際網址。
    from urllib.parse import parse_qs, unquote, urlparse

    parsed = urlparse(url)
    if parsed.netloc.endswith("google.com") and parsed.path == "/search":
        query = parse_qs(parsed.query).get("q")
        if query and query[0].startswith("http"):
            return unquote(query[0])
    return url


def infer_legacy_sources(body: str, images: list[Path]) -> list[SourceEntry]:
    """依舊描述檔內的連結推回圖片來源：檔名出現在連結中才算對上，對不上的標為 unknown，不猜測。"""
    from datetime import timezone
    from urllib.parse import unquote, urlparse

    urls = [_unwrap(u) for u in _URL.findall(body)]
    entries = []
    for image in images:
        match = next((u for u in urls if Path(unquote(urlparse(u).path)).name == image.name), None)
        retrieved = datetime.fromtimestamp(image.stat().st_mtime, tz=timezone.utc).astimezone()
        entries.append(SourceEntry(file=image.name, origin="web" if match else "unknown", url=match,
                                   retrievedAt=retrieved.replace(microsecond=0), sha256=sha256_file(image)))
    return entries

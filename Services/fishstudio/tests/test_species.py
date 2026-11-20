from __future__ import annotations

import json
from pathlib import Path

import pytest

from fishstudio.myfish import DEFAULT_ROOT, main
from fishstudio.species import (SpeciesMeta, infer_legacy_sources, load_folder, migrate_legacy, render_species,
                                sha256_file, split_front_matter, write_sources)

META = dict(id="test_fish", nameZh="測試魚", scientificName="Testus fishus", lengthCm=5, bodyShape="fusiform",
            appearancePrompt="Silver fusiform body with a black spot on the caudal peduncle and clear fins.",
            source="user", updatedAt="2026-11-20T22:00:00+08:00")


def make_folder(tmp_path: Path, meta: dict | None = META, image_bytes: bytes = b"fake-jpeg") -> Path:
    folder = tmp_path / "測試魚"
    (folder / "images").mkdir(parents=True)
    (folder / "images" / "a.jpg").write_bytes(image_bytes)
    if meta is not None:
        (folder / "species.md").write_text(render_species(SpeciesMeta.model_validate(meta), "# 測試魚\n正文\n"), encoding="utf-8")
    sources = [{"file": "a.jpg", "origin": "user", "retrievedAt": "2026-11-20T22:00:00+08:00",
                "sha256": sha256_file(folder / "images" / "a.jpg")}]
    (folder / "images" / "SOURCES.json").write_text(json.dumps(sources), encoding="utf-8")
    return folder


def test_valid_folder_round_trips(tmp_path):
    folder = load_folder(make_folder(tmp_path))
    assert folder.report.ok, folder.report.errors
    assert folder.meta.product_id == "custom.fish.test_fish"
    assert folder.meta.width == 0.6
    assert folder.body.startswith("# 測試魚")


@pytest.mark.parametrize("field,value", [("id", "Bad-ID"), ("lengthCm", 0.1), ("appearancePrompt", "銀色的魚身，尾柄有黑點，透明的鰭，叉尾。這是中文描述不行"),
                                         ("updatedAt", "2026-11-20T22:00:00"), ("bodyShape", "round")])
def test_invalid_meta_is_reported(tmp_path, field, value):
    folder = make_folder(tmp_path, meta=None)
    data = dict(META, **{field: value})
    (folder / "species.md").write_text("---\n" + "\n".join(f"{k}: {json.dumps(v, ensure_ascii=False)}" for k, v in data.items()) + "\n---\nbody", encoding="utf-8")
    report = load_folder(folder).report
    assert not report.ok and any(field in error for error in report.errors)


def test_folder_name_must_match(tmp_path):
    folder = make_folder(tmp_path)
    renamed = folder.rename(tmp_path / "別的名字")
    assert any("nameZh" in e for e in load_folder(renamed).report.errors)


def test_replaced_image_fails_hash(tmp_path):
    folder = make_folder(tmp_path)
    (folder / "images" / "a.jpg").write_bytes(b"other")
    assert any("sha256" in e for e in load_folder(folder).report.errors)


def test_unlisted_and_missing_images(tmp_path):
    folder = make_folder(tmp_path)
    (folder / "images" / "b.png").write_bytes(b"x")
    (folder / "images" / "a.jpg").unlink()
    errors = load_folder(folder).report.errors
    assert any("b.png" in e for e in errors) and any("a.jpg" in e for e in errors)


def test_legacy_markdown_migrates_and_keeps_body(tmp_path):
    folder = make_folder(tmp_path, meta=None)
    body = "# 測試魚\n* [圖](https://www.google.com/search?q=https://example.org/img/a.jpg)\n"
    (folder / "testus_fishus.md").write_text(body, encoding="utf-8")
    legacy = load_folder(folder)
    assert legacy.legacy and not legacy.report.ok
    sources = infer_legacy_sources(legacy.body, legacy.images)
    assert sources[0].origin == "web" and sources[0].url == "https://example.org/img/a.jpg"
    migrate_legacy(legacy, SpeciesMeta.model_validate(META), sources)
    migrated = load_folder(folder)
    assert migrated.report.ok and not migrated.legacy
    assert not (folder / "testus_fishus.md").exists()
    assert split_front_matter((folder / "species.md").read_text(encoding="utf-8"))[1].lstrip() == body


def test_unmatched_legacy_image_is_unknown_not_guessed(tmp_path):
    folder = make_folder(tmp_path)
    entries = infer_legacy_sources("[x](https://example.org/other.jpg)", load_folder(folder).images)
    assert entries[0].origin == "unknown" and entries[0].url is None
    write_sources(folder, entries)
    assert any("來源未記錄" in w for w in load_folder(folder).report.warnings)


def test_repository_samples_pass():
    if not DEFAULT_ROOT.is_dir():
        pytest.skip("找不到 myFish 樣本")
    assert main(["validate"]) == 0

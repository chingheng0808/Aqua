"""命令列：python -m fishstudio.myfish validate [myFish 根目錄或單一魚種資料夾 ...]"""
from __future__ import annotations

import argparse
import sys
from pathlib import Path

from .species import load_folder

DEFAULT_ROOT = Path(__file__).resolve().parents[3] / "fish-kit/making/myFish"


def _folders(paths: list[Path]) -> list[Path]:
    result = []
    for path in paths:
        if (path / "images").is_dir() or any(path.glob("*.md")) and path.name != "myFish":
            result.append(path)
        else:
            result.extend(sorted(p for p in path.iterdir() if p.is_dir() and not p.name.startswith(".")))
    return result


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="檢查 myFish 魚種資料夾是否符合規格")
    parser.add_argument("command", choices=["validate"])
    parser.add_argument("paths", nargs="*", type=Path, default=[DEFAULT_ROOT])
    args = parser.parse_args(argv)
    failed = 0
    for folder in _folders(args.paths):
        if not any(folder.glob("*.md")) and (folder / "work" / "request.json").is_file():
            print(f"DRAFT {folder.name}（App 建立的草稿，生成工作的 prepare 步驟會產生 species.md）")
            continue
        report = load_folder(folder).report
        print(f"{'PASS' if report.ok else 'FAIL'} {folder.name}")
        for message in report.errors:
            print(f"  錯誤：{message}")
        for message in report.warnings:
            print(f"  提醒：{message}")
        failed += not report.ok
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())

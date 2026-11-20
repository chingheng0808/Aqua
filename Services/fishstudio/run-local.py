"""啟動本機 Fish Studio：讀取專案外的金鑰設定，產生遊戲用的本機權杖，只監聽 127.0.0.1。"""
from __future__ import annotations

import argparse
import os
import secrets
import shlex
from pathlib import Path

ROOT = Path(__file__).resolve().parent
ENV_FILES = [Path.home() / ".config/MyAqua/fishstudio.env", Path.home() / ".config/MyAqua/recognition.env"]
ALLOWED = {"GEMINI_API_KEY", "GOOGLE_API_KEY", "FS_COST_CAP_TWD", "FS_DAILY_BUDGET_TWD", "FS_USD_TO_TWD", "FS_DATA_DIR", "FS_MYFISH_ROOT"}


def load_env(path: Path) -> None:
    """只讀允許的 KEY=VALUE；不執行 shell，不輸出內容。"""
    if not path.exists():
        return
    for number, line in enumerate(path.read_text(encoding="utf-8-sig").splitlines(), 1):
        line = line.strip().removeprefix("export ").strip()
        name, sep, value = line.partition("=")
        if not sep or name.strip() not in ALLOWED:
            continue
        try:
            parts = shlex.split(value.strip(), comments=True)
        except ValueError:
            raise SystemExit(f"{path.name} 第 {number} 行格式不正確（內容不顯示）。") from None
        if len(parts) != 1:
            raise SystemExit(f"{path.name} 第 {number} 行需要單一值。")
        os.environ.setdefault(name.strip(), parts[0])


def write_token(path: Path) -> str:
    path.parent.mkdir(parents=True, exist_ok=True)
    token = path.read_text(encoding="utf-8").strip() if path.exists() else ""
    token = token or secrets.token_urlsafe(32)
    fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(fd, "w", encoding="utf-8") as handle:
        handle.write(token)
    path.chmod(0o600)
    return token


def main() -> None:
    parser = argparse.ArgumentParser(description="MyAqua Fish Studio（本機魚隻模型生成）")
    parser.add_argument("--env-file", type=Path, help="外部 .env；預設依序讀 ~/.config/MyAqua/fishstudio.env、recognition.env")
    args = parser.parse_args()
    for path in [args.env_file] if args.env_file else ENV_FILES:
        load_env(path)
    key = os.environ.get("GEMINI_API_KEY") or os.environ.get("GOOGLE_API_KEY")
    if not key:
        raise SystemExit("尚未設定 Gemini API 金鑰：請在 ~/.config/MyAqua/fishstudio.env 寫入 GEMINI_API_KEY=...（權限 600）。")
    os.environ["GEMINI_API_KEY"] = key
    os.chdir(ROOT)
    from fishstudio.config import load_settings
    from fishstudio.build import BuildError, find_blender

    settings = load_settings()
    try:
        find_blender()
    except BuildError as error:
        raise SystemExit(str(error)) from None
    os.environ["FS_DEV_TOKENS"] = write_token(settings.token_file)
    print(f"MyAqua Fish Studio：http://127.0.0.1:{settings.port}（僅限本機）", flush=True)
    print(f"每隻魚上限 NT${settings.costCapTwd:g}、每日上限 NT${settings.dailyBudgetTwd:g}；金鑰與權杖不會顯示。Ctrl+C 停止。", flush=True)
    import uvicorn

    uvicorn.run("fishstudio.service:main", factory=True, host="127.0.0.1", port=settings.port)


if __name__ == "__main__":
    main()

"""啟動本機 AI 辨識；讀取外部金鑰設定，讓服務與遊戲共用本機權杖。"""
from __future__ import annotations

import argparse
import os
from pathlib import Path
import secrets
import shlex

ROOT = Path(__file__).resolve().parent
DEFAULT_ENV = Path.home() / ".config/MyAqua/recognition.env"
DEFAULT_TOKEN = Path.home() / "Library/Application Support/DefaultCompany/My project/Reconstruction/token.txt"
ALLOWED_SETTINGS = {"GEMINI_API_KEY", "GOOGLE_API_KEY", "AQ_GEMINI_MODEL_ID", "AQ_DAILY_LIMIT", "AQ_DAILY_BUDGET_USD"}


def load_credentials(path: Path) -> None:
    """只讀取允許的 KEY=VALUE 設定；不執行 shell，不輸出內容。"""
    if not path.exists():
        return
    for number, line in enumerate(path.read_text(encoding="utf-8-sig").splitlines(), 1):
        line = line.strip()
        if line.startswith("export "):
            line = line[7:].strip()
        name, separator, value = line.partition("=")
        name = name.strip()
        if not separator or name not in ALLOWED_SETTINGS:
            continue
        try:
            parts = shlex.split(value.strip(), comments=True)
        except ValueError:
            raise SystemExit(f"金鑰設定檔第 {number} 行格式不正確（內容不會顯示）。") from None
        if len(parts) != 1:
            raise SystemExit(f"金鑰設定檔第 {number} 行需要單一值。")
        os.environ.setdefault(name, parts[0])


def validate_api_key(key: str, model_id: str, client_factory=None) -> None:
    """啟動前做一次最小推論；唯讀模型查詢成功不代表金鑰能呼叫推論。"""
    validation_config = None
    if client_factory is None:
        from google import genai
        from google.genai import types

        client_factory = genai.Client
        validation_config = types.GenerateContentConfig(
            max_output_tokens=1,
            automatic_function_calling=types.AutomaticFunctionCallingConfig(disable=True),
        )
    client = client_factory(api_key=key)
    try:
        options = {"model": model_id, "contents": "Reply with OK."}
        if validation_config is not None:
            options["config"] = validation_config
        client.models.generate_content(**options)
    except Exception as error:  # noqa: BLE001 — SDK 依狀態碼使用不同錯誤類型
        from recognition.models.gemini import _model_error_message

        raise SystemExit(_model_error_message(error)) from None
    finally:
        close = getattr(client, "close", None)
        if close:
            close()


def main() -> None:
    parser = argparse.ArgumentParser(description="MyAqua 本機 Gemini 照片辨識服務")
    parser.add_argument("--env-file", type=Path, default=DEFAULT_ENV, help="外部 .env 設定檔；不會寫入專案")
    parser.add_argument("--token-file", type=Path, default=DEFAULT_TOKEN, help="遊戲的 Reconstruction/token.txt")
    parser.add_argument("--port", type=int, default=8081)
    args = parser.parse_args()
    if not args.env_file.exists() and args.env_file != DEFAULT_ENV:
        raise SystemExit("找不到指定的金鑰設定檔。")
    load_credentials(args.env_file)
    key = os.environ.get("GEMINI_API_KEY") or os.environ.get("GOOGLE_API_KEY")
    if not key:
        raise SystemExit("尚未設定 Gemini API 金鑰。請設定 GEMINI_API_KEY，或用 --env-file 指定本機 .env 檔案。")
    os.environ["GEMINI_API_KEY"] = key
    # 本入口只提供真正的 AI，不允許設定檔意外退回 mock。
    os.environ["AQ_VISION_MODEL"] = "gemini"
    model_id = os.environ.get("AQ_GEMINI_MODEL_ID", "gemini-3.8-flash")
    validate_api_key(key, model_id)
    token_file = args.token_file.expanduser()
    token_file.parent.mkdir(parents=True, exist_ok=True)
    token = os.environ.get("AQ_RECOGNITION_TOKEN", "").strip()
    if not token and token_file.exists():
        token = token_file.read_text(encoding="utf-8").strip()
    token = token or secrets.token_urlsafe(32)
    # 建檔時即限制權限，不讓權杖短暫以預設權限出現。
    fd = os.open(token_file, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(fd, "w", encoding="utf-8") as file:
        file.write(token)
    token_file.chmod(0o600)
    os.environ["AQ_DEV_TOKENS"] = token
    os.environ["AQ_ROOT"] = str(ROOT)
    print(f"MyAqua AI 辨識：http://127.0.0.1:{args.port}（僅限本機）", flush=True)
    print("使用 Gemini API；按 Ctrl+C 停止。金鑰與權杖不會顯示。", flush=True)
    import uvicorn

    uvicorn.run("recognition.service:main", factory=True, host="127.0.0.1", port=args.port)


if __name__ == "__main__":
    main()

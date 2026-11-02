#!/bin/zsh
set -eu
cd -- "${0:A:h}"
if [[ ! -x .venv/bin/python ]]; then
    print '請先依 README 建立 Services/recognition/.venv 並安裝依賴。'
    read '?按 Enter 關閉…'
    exit 1
fi
if ! .venv/bin/python run-local.py "$@"; then
    print
    read '?AI 辨識服務啟動失敗，請依上方訊息修正後按 Enter 關閉…'
    exit 1
fi

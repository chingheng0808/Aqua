#!/bin/zsh
set -eu
cd -- "${0:A:h}"
if [[ ! -x .venv/bin/python ]]; then
    print '請先依 README 建立 Services/recognition/.venv 並安裝依賴。'
    read '?按 Enter 關閉…'
    exit 1
fi
exec .venv/bin/python run-local.py "$@"

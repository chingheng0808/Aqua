#!/bin/zsh
cd "$(dirname "$0")" || exit 1
if [ ! -x .venv/bin/python ]; then
  echo "請先安裝環境：uv venv .venv --python 3.12 && uv pip install --python .venv/bin/python -e .[dev]"
  read -k1
  exit 1
fi
# 遊戲按「重新啟動服務」時服務以結束碼 75 結束，這裡自動重新啟動並載入更新後的程式。
while true; do
  .venv/bin/python run-local.py "$@"
  code=$?
  [ $code -eq 75 ] || exit $code
  echo "重新啟動 Fish Studio…"
done

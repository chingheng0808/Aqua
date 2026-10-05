"""輸出 SceneDraft 與 /v1/recognize 回應的 JSON Schema 到 schema/（供 Unity 的資料模型參考）。"""
from __future__ import annotations

import json

from .config import ROOT
from .schemas import SceneDraft, TankInput


def main() -> None:
    folder = ROOT / "schema"
    folder.mkdir(exist_ok=True)
    for name, model in (("scene-draft", SceneDraft), ("tank-input", TankInput)):
        path = folder / f"{name}.schema.json"
        path.write_text(json.dumps(model.model_json_schema(), ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print(path)


if __name__ == "__main__":
    main()

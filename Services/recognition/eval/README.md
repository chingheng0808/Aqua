# 評估集

用來量測辨識服務的品質（AQ-163 的批次評估）。照片與模型回應快取**不進 git**（`.gitignore`）。

## 檔案

- `eval/photos/<名稱>.jpg`：評估照片（正面拍攝，見 `docs/photo-guide.md`）。
- `eval/photos/<名稱>.label.json`：人工標註，以 Unity 選單 `Aquarium/Recognition/Label Evaluation Photo` 建立。

## 標註格式（labelVersion 1）

```json
{
  "labelVersion": 1,
  "photo": "tank01.jpg",
  "license": { "provider": "提供者", "date": "2026-10-06", "evaluationUse": true },
  "tags": ["glare", "schooling", "lowLight", "nano"],
  "tank": { "innerSizeM": { "x": 0.884, "y": 0.437, "z": 0.434 }, "frontCornersPx": [[x, y], [x, y], [x, y], [x, y]], "waterLevel01": 0.92 },
  "items": [
    { "labelId": "l1", "kind": "fish", "catalogId": "fish.neon_tetra", "count": 20,
      "box01": { "xMin": 0.18, "yMin": 0.42, "xMax": 0.86, "yMax": 0.8 }, "layer": "mid", "attachedTo": "" }
  ],
  "substrate": { "catalogId": "substrate.aquasoil.dark", "frontDepthM": 0.03, "backDepthM": 0.08 },
  "look": { "colorTempK": 7000, "intensity01": 0.75, "tannin01": 0.1, "turbidity01": 0.05 }
}
```

- 座標規則與 `SceneDraft` 相同：`frontCornersPx` 是原照片的像素（左上、右上、右下、左下，y 向下）；`box01` 是透視校正後的缸內正規化座標（左下原點、y 向上）。
- `catalogId` 用辨識目錄中最接近的項目；目錄中沒有而且沒有類群可以近似的物種用 `unknown`（`catalogId` 留空），評估時應被標為 `unknown` 或 `approximate`。
- `layer`：`front`、`mid`、`back`，附生的水草用 `host` 並在 `attachedTo` 填宿主的 `labelId`。
- `license.evaluationUse` 必須為 `true`，否則評估腳本與 `Validate Evaluation Set` 都會略過這張照片。
- `tags` 用來統計涵蓋的情境：`glare`（反光）、`schooling`（群游重疊）、`lowLight`（低光）、`nano`／`large`（小缸／大缸）、`blur`、`occlusion`。

目標：20–30 張，涵蓋反光、群游、低光與不同缸型。

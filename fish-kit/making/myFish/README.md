# myFish 魚種資料夾規格（schemaVersion 1）

每個魚種一個資料夾，以**魚隻中文名稱**命名（例：`myFish/霓虹燈/`）。Fish Studio 服務、AI agent 與 Unity 匯入都只依本規格讀寫。

```
myFish/<中文名>/
├─ species.md            必要：魚種描述（YAML front matter + 固定章節）
├─ images/               必要：參考照片 1–6 張
│  ├─ <任意檔名>.jpg|png|webp|heic|avif
│  └─ SOURCES.json       必要：每張圖的來源與授權
├─ model/                產出：可匯入遊戲的模型包（見下）
└─ work/                 產出：中間檔與日誌，不進 Git、可隨時刪除重跑
```

## species.md

檔案開頭是 YAML front matter，機器只讀這段；正文給人與 AI 參考，章節沿用三個樣本。

```markdown
---
schemaVersion: 1
id: neon_tetra               # 必要，小寫 ASCII + 底線，全域唯一；遊戲商品 id 為 custom.fish.<id>
nameZh: 霓虹燈                # 必要，與資料夾名稱相同
scientificName: Paracheirodon innesi   # 必要；未知時填 unknown 並在正文說明
aliases: [霓虹脂鯉, 日光燈魚]
lengthCm: 3.5                # 必要，成魚含尾鰭全長，0.8–60
bodyShape: slender           # slender | fusiform | deep | diamond | elongated | flat
widthRatio: 0.40             # 選填，半厚度/半高度（fishgen width），預設依 bodyShape
background: dark             # dark（#2f2f30）| light（#77777a，黑色或深色魚用）
appearancePrompt: >-         # 必要，英文、只寫看得見的外觀：體色、斑紋、各鰭形狀與顏色，避免只寫俗名
  Slender body, electric blue-green stripe from eye to adipose fin, red rear half only,
  silver anterior belly, transparent forked tail.
temperament: peaceful        # peaceful | semi_aggressive | aggressive
zone: mid                    # top | mid | bottom
minGroupSize: 6
minTankLiters: 54
source: search               # user（使用者上傳）| search（AI 搜尋整理）| manual
updatedAt: 2026-11-20T22:00:00+08:00
---

# 霓虹燈（*Paracheirodon innesi*）物種資料
## 基本規格與水質建議        表格：中文俗名／學名、原產地、成魚體長、水溫、pH、硬度、建議魚缸
## 外觀特徵與辨識要點        體型體色、標誌性斑紋、公母或近似種區別
## 習性、食性與飼養注意
## 網路圖片與資料來源連結    每項事實附來源連結
```

- 正文數值必須附來源；AI 搜尋整理的內容不得捏造來源，查不到的欄位寫「資料不足」。
- 舊樣本（無 front matter、檔名為學名）仍可讀；Fish Studio 第一次處理時補上 front matter 並改名為 `species.md`，原內容保留。

## images/SOURCES.json

```json
[{ "file": "Paracheirodon-innesi-2.jpg", "origin": "web", "url": "https://...", "page": "https://...",
   "license": "unknown", "retrievedAt": "2026-11-20T22:00:00+08:00", "sha256": "..." },
 { "file": "my_photo.jpg", "origin": "user", "retrievedAt": "...", "sha256": "..." }]
```

- `origin`：`user`（使用者上傳）、`web`（須有 `url` 或來源頁 `page`）、`unknown`（舊樣本未記錄來源，只提醒、不猜測）。
- `sha256` 必須與檔案相符；替換圖片時同步更新。授權不明的圖片只作為 Gemini 生成標準側面圖的參考，不直接當貼圖。
- 新上傳或下載的圖片會自動轉正、長邊縮到 ≤ 2048 px 並移除 EXIF；舊樣本的大圖在送出前才縮圖，不改原檔。

檢查指令：`cd Services/fishstudio && .venv/bin/python -m fishstudio.myfish validate`

## model/（遊戲匯入包）

| 檔案 | 必要 | 內容 |
| --- | --- | --- |
| `manifest.json` | ✔ | 包格式版本、id、名稱、全長、檔案 SHA-256、生成器與模型版本、prompt 雜湊、費用明細、驗證結果 |
| `<Id>.motion.json` | ✔ | 沿用 `FishMotionImporter` 的 schemaVersion 1：vertices/normals/uv/rig/pivots/flutter/triangles，頭 +Z、背 +Y、公尺 |
| `<Id>_Albedo.png` | ✔ | RGBA 圖集，alpha 為魚鰭邊界 |
| `<Id>.glb` | | fish-kit 格式，給 viewer 與 Blender 檢查 |
| `preview_side.png`、`preview_threequarter.png` | ✔ | 匯入前給玩家確認 |
| `model_stats.json`、`validation.json` | ✔ | 頂點、三角形、尺寸、7 部位檢查 |

`manifest.json` 範例：

```json
{ "packageVersion": 1, "id": "neon_tetra", "nameZh": "霓虹燈", "scientificName": "Paracheirodon innesi",
  "lengthM": 0.035, "motion": "NeonTetra.motion.json", "albedo": "NeonTetra_Albedo.png",
  "sha256": { "NeonTetra.motion.json": "...", "NeonTetra_Albedo.png": "..." },
  "generator": { "fishStudio": "0.1.0", "fishgen": "<git sha>", "blender": "5.2.0" },
  "ai": [{ "step": "reference", "model": "<id>", "promptSha256": "...", "inputTokens": 0, "outputTokens": 0, "costUsd": 0.0 }],
  "costTwd": 2.41, "costCapTwd": 3.0, "status": "ready", "createdAt": "..." }
```

`status`：`ready`（可匯入）、`failed`（附原因，不可匯入）、`over_budget`（超過上限中止）。

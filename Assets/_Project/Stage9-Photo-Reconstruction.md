# 第九階段：由照片重建虛擬魚缸

玩家拍攝實體魚缸後，系統辨識魚、水草、石頭、沉木與底床，並估計燈光與水色，映射到 MyAqua 的既有資產，建立可編輯、可模擬的虛擬魚缸。平台沿用 Unity 6000.6.3f1、URP 17.6.0、macOS Apple Silicon；1 Unity unit = 1 公尺。

成功標準是「外觀與組成相似、玩家可以修正」，不是精確的數位分身。外觀相似度主要來自造景佈局與燈光水色，因此 MVP 必須包含近似位置與燈光水色。

開發採 MVP 優先：9-0 到 9-4 完成端到端流程並驗證玩家價值，9-5 以後依實測結果決定。

## MVP 範圍

納入：

- 一張正面照片；玩家輸入缸體內部尺寸，並手動拖曳前玻璃四角與水位線。
- 辨識目錄中的魚、水草、石頭、沉木與底床，包含類群通用項目。
- 每個項目的候選、信心值、辨識狀態、邊界框與圖層提示。
- 魚的數量由 AI 建議、玩家確認。
- 燈光色溫、亮度、單寧與濁度的估計值，玩家可以微調。
- 匯入的魚缸以成熟穩定狀態開始模擬。

不納入：自動偵測缸角、物件遮罩與精確數魚、深度估計、設備辨識、專屬 3D 造景模型、多張照片或影片輸入，以及在玩家電腦上執行任何模型。

## 架構

```text
Unity：選圖 → 移除 EXIF、縮圖 → 輸入尺寸 → 拖曳缸角與水位線 → 同意說明
        │
        ▼  POST /v1/recognize（同步、無狀態）
重建服務（不保存照片）
        ├── 依缸角做透視校正
        ├── Gemini 3.8 Flash：物件清單、候選、邊界框、圖層、燈光水色
        └── JSON schema 與目錄 ID 驗證
        │
        ▼  SceneDraft ＋ 校正後預覽圖
Unity：清單確認 → 位置確認 → 外觀確認
        │
        ▼  本機轉換
AquariumSceneDescription → 驗證 → 預覽 → 套用（保留還原點）→ 保存
```

AI 推論全部在伺服器端執行，玩家電腦的硬體不影響此功能。確認與轉換都在 Unity 本機完成，伺服器不保存任何狀態。

## 資料契約

AI 的推論結果（`SceneDraft`）與可直接套用的場景（`AquariumSceneDescription`）分開，不確定的推論不會直接進入存檔。

### 辨識狀態

| 狀態          | 意義                                       | 介面處理                 |
| ------------- | ------------------------------------------ | ------------------------ |
| `identified`  | 就是這個目錄項目                           | 一般顯示                 |
| `approximate` | 外觀近似，對應到最接近的項目或類群通用項目 | 標示「替代」             |
| `unknown`     | 無法對應                                   | 玩家必須選擇替代品或忽略 |

目錄需為每個主要類群提供通用項目，例如 `fish.tetra.small.generic`、`plant.stem.red.generic`、`hardscape.rock.generic`。

### `SceneDraft`

由服務產生。玩家的修訂以新的 `revision` 保存在本機，不覆寫原始推論。

```json
{
  "draftVersion": 1,
  "revision": 0,
  "pipeline": {
    "serviceVersion": "0.1.0",
    "visionModel": "gemini-3.8-flash",
    "promptVersion": "recognize-v1",
    "catalogVersion": "2026.10.1"
  },
  "input": {
    "photoId": "local-7f3a2c",
    "tankInnerSizeM": { "x": 0.9, "y": 0.45, "z": 0.45 },
    "frontCornersPx": [
      [112, 80],
      [1820, 76],
      [1834, 990],
      [104, 996]
    ],
    "waterLevel01": 0.92
  },
  "items": [
    {
      "draftId": "f1",
      "kind": "fish",
      "match": "identified",
      "candidates": [
        { "catalogId": "fish.cardinal_tetra", "confidence": 0.62 },
        { "catalogId": "fish.neon_tetra", "confidence": 0.31 },
        { "catalogId": "fish.tetra.small.generic", "confidence": 0.07 }
      ],
      "countEstimate": { "min": 15, "max": 25, "suggested": 20 },
      "box01": { "xMin": 0.18, "yMin": 0.42, "xMax": 0.86, "yMax": 0.8 }
    },
    {
      "draftId": "h1",
      "kind": "hardscape",
      "match": "approximate",
      "candidates": [
        { "catalogId": "hardscape.wood.branch.generic", "confidence": 0.55 }
      ],
      "box01": { "xMin": 0.3, "yMin": 0.08, "xMax": 0.66, "yMax": 0.62 },
      "layerHint": "mid"
    },
    {
      "draftId": "p1",
      "kind": "plant",
      "match": "identified",
      "candidates": [{ "catalogId": "plant.anubias_nana", "confidence": 0.81 }],
      "box01": { "xMin": 0.44, "yMin": 0.2, "xMax": 0.52, "yMax": 0.3 },
      "attachedTo": "h1"
    }
  ],
  "substrate": {
    "candidates": [
      { "catalogId": "substrate.aquasoil.dark", "confidence": 0.7 }
    ],
    "frontDepthM": 0.03,
    "backDepthM": 0.08
  },
  "look": {
    "colorTempK": 7000,
    "intensity01": 0.75,
    "tannin01": 0.1,
    "turbidity01": 0.05
  },
  "warnings": [
    {
      "code": "GLARE",
      "box01": { "xMin": 0.7, "yMin": 0.6, "xMax": 0.95, "yMax": 0.9 }
    }
  ]
}
```

- `box01` 已經過透視校正，座標系與缸內正規化座標的 x、y 相同（左下為原點、y 向上）。
- 魚的 `box01` 是活動範圍，不是單隻魚的位置。
- `layerHint` 為 `front`、`mid` 或 `back`；`attachedTo` 表示附生在某個造景物上。
- 玩家修訂後，每個項目加入 `review` 欄位，記錄 `accepted`、`edited` 或 `ignored` 與確認後的值。

### `AquariumSceneDescription`

由確認後的草稿在本機轉換而成。Unity 匯入器只負責驗證與建構，不再推論。同一格式也用於存檔與分享造景。

```json
{
  "schemaVersion": 1,
  "sceneId": "example-aquarium-001",
  "seed": 482913,
  "coordinateSystem": "tank-normalized-left-bottom-front",
  "tank": {
    "innerSizeM": { "x": 0.9, "y": 0.45, "z": 0.45 },
    "waterLevel01": 0.92
  },
  "substrate": {
    "catalogId": "substrate.aquasoil.dark",
    "frontDepthM": 0.03,
    "backDepthM": 0.08
  },
  "lighting": {
    "colorTempK": 7000,
    "intensity01": 0.75
  },
  "water": {
    "tannin01": 0.1,
    "turbidity01": 0.05
  },
  "simulation": {
    "initialState": "mature"
  },
  "fish": [
    {
      "catalogId": "fish.cardinal_tetra",
      "count": 18,
      "spawnRegion01": {
        "center": { "x": 0.52, "y": 0.61, "z": 0.5 },
        "size": { "x": 0.68, "y": 0.38, "z": 0.8 }
      }
    }
  ],
  "hardscape": [
    {
      "id": 1,
      "catalogId": "hardscape.wood.branch.generic",
      "generatedAssetId": null,
      "position01": { "x": 0.48, "y": 0.0, "z": 0.5 },
      "rotationDeg": { "x": 0.0, "y": 25.0, "z": 0.0 },
      "sizeScale": 1.2
    }
  ],
  "plants": [
    {
      "catalogId": "plant.anubias_nana",
      "variant": 0,
      "position01": { "x": 0.48, "y": 0.2, "z": 0.45 },
      "yawDeg": 18.0,
      "scale": 0.9,
      "hostId": 1
    }
  ]
}
```

### 規則

- 座標使用 `0..1` 的缸內正規化座標，原點為缸內左、下、前角；`x` 向右、`y` 向上、`z` 向後。匯入時依 `tank.innerSizeM` 換算成公尺。
- 水草與造景物一律貼合底床表面，有 `hostId` 時貼合宿主。底床高度由 `frontDepthM` 與 `backDepthM` 沿 z 線性內插。
- `sizeScale` 是相對於目錄素材實際尺寸（`HardscapeProfile.nominalSizeM`）的倍率。換缸時位置隨缸體縮放、物件尺寸不變；越界的物件以確定性方式推回缸內。
- 欄位名稱標示單位：`M`、`Mps`、`Deg`。
- `catalogId` 是 Unity 與服務端共用、發布後不變的識別碼。
- 相同的場景描述（含 `seed`）必須產生相同結果。

### 驗證等級

| 等級 | 例子                                                                  | 處理                 |
| ---- | --------------------------------------------------------------------- | -------------------- |
| 錯誤 | schema 不符、未知 `catalogId`、重複 `id`、`hostId` 無效、物件大於缸體 | 不可套用，原場景不變 |
| 警告 | 飼養密度過高、混養衝突、物件被推回缸內                                | 可以套用，套用前列出 |
| 資訊 | 替代品與被忽略的項目                                                  | 僅顯示               |

真實魚缸可能違反遊戲規則卻運作良好，所以遊戲規則類問題只發警告。

## 位置推定（MVP）

不使用深度模型，由規則產生近似位置，玩家再於確認介面修正。

- **x、y**：取自 `box01`。造景物用邊界框底部中點，水草叢用底部中央。
- **z**：依圖層決定範圍，在範圍內以 `seed` 產生偏移，再做碰撞分離。

| 類別                 | 預設圖層 | z 範圍（0 = 前，1 = 後） |
| -------------------- | -------- | ------------------------ |
| 前景草皮、矮小前景草 | 前       | 0.05–0.30                |
| 中景草、小型石頭     | 中       | 0.30–0.65                |
| 大型石頭、沉木主體   | 中後     | 0.40–0.80                |
| 有莖草、帶狀葉後景草 | 後       | 0.65–0.95                |
| 附生植物             | 跟隨宿主 | —                        |

- 玩家手動選擇「前／中／後」時，分別使用 0.05–0.33、0.33–0.66、0.66–0.95。
- **造景尺寸**：`sizeScale = clamp(框寬01 × 缸寬M ÷ nominalSizeM.x, 0.5, 2.0)`。
- **水草數量**：依框面積與 `PlantProfile` 的建議密度計算，在框內以 `seed` 散佈。
- **魚的活動區域**：x、y 取自邊界框，z 使用缸深的 10%–90%。

## 與 MyAqua 的整合

只需新增轉換層，不必重寫造景系統：

- 場景描述經驗證後轉成 `AquascapeLayout`，由既有的 `Apply()` 重建。
- 魚、水草、造景物分別映射到 `FishProfile`（由 `FishSpawner` 建立）、`PlantProfile`（寫入 `PlantField`）與 `HardscapeProfile`；`HardscapeProfile` 需補上 `nominalSizeM`。
- `lighting` 套用到階段 6 的燈光，`water` 套用到水體的吸收與散射參數。
- `initialState` 為 `mature` 時，階段 8 的水質系統以穩定狀態起始：硝化菌飽和、無氨與亞硝酸、藻類量低、魚隻健康滿值。
- 預覽確認後才取代目前魚缸並保留還原點；套用成功才更新 `GameSave`。

## 重建服務

### API

```text
POST /v1/recognize
  驗證：Authorization: Bearer <玩家權杖>
  請求（multipart）：
    photo             JPEG，長邊縮至 2048 px，已移除 EXIF
    tank              JSON：innerSizeM、frontCornersPx、waterLevel01
    catalogVersion    目錄版本
    clientVersion     遊戲版本
  回應 200：
    draft             SceneDraft JSON
    rectifiedPreview  校正後預覽圖（JPEG，base64）
  錯誤：
    400 輸入不合法     401 驗證失敗      413 檔案過大
    429 超過次數上限   502 模型服務錯誤  504 處理逾時
```

Unity 端逾時 90 秒；遇到 502、504 時，可在玩家同意後重試一次。服務以 Python（FastAPI、OpenCV）實作，部署在一般容器或 serverless 環境，不需要 GPU。

### 處理流程

1. 驗證權杖與次數上限。
2. 依缸角做透視校正並裁切到前玻璃範圍。
3. 呼叫 Gemini 3.8 Flash。提示包含目錄清單（`catalogId`、名稱、類群、外觀描述）、輸出 schema、座標規則與三種辨識狀態。
4. 驗證 schema 與目錄 ID；不合格時附上錯誤重試一次，仍失敗則回傳 502。
5. 把邊界框轉成 `box01`，回傳草稿與預覽圖。

Gemini 的邊界框格式為 `[ymin, xmin, ymax, xmax]`，範圍 0–1000、y 軸向下。轉換方式：`xMin = xmin / 1000`、`xMax = xmax / 1000`、`yMin = 1 − ymax / 1000`、`yMax = 1 − ymin / 1000`。模型 ID 寫在設定檔，不寫死在程式裡。

### 隱私與成本

- 照片只在記憶體中處理，回應後即丟棄；日誌只記錄中繼資料，不記錄影像。
- Unity 上傳前移除 EXIF（含 GPS）並縮圖；同意說明寫明照片會傳給 Google 的 Gemini API 處理。
- 一律使用 Gemini API 付費方案。免費方案的輸入內容會被用於改善 Google 的產品，不得用於玩家照片。
- API 金鑰只放在伺服器環境變數；正式版以平台帳號（例如 Steam 工作階段票證）驗證身分。
- 每位玩家設每日次數上限，服務設全域每日預算上限。
- 單次成本粗估約 0.02 美元；Gemini 3.8 Flash 自 2027 年 1 月 1 日起調價為兩倍。實際數字以 9-2 的量測為準。

## 階段規劃

每個子階段對應一個 Linear Milestone。

### 9-0：目錄範圍與評估集

- 定義 MVP 支援的目錄並加入類群通用項目；每個項目補上簡短外觀描述，供提示使用。
- 撰寫拍攝引導（正面拍攝、開缸燈、關室內燈、不用閃光燈）與同意說明。
- 建立 20–30 張評估照片並取得使用許可，涵蓋反光、群游、低光與不同缸型。
- 人工標註物種、數量、缸角，以及主要造景物與水草叢的邊界框和圖層。

驗收：每張照片都有標註與使用許可；支援與不支援的範圍有明確清單。

### 9-1：場景 JSON 與確定性重建

完全不依賴 AI，用手寫 JSON 驗證重建管線。

- 建立 `AquariumSceneDescription`、版本升級器與 schema 驗證器，並為所有資產加入 `catalogId`。
- 實作貼合表面、越界推回、碰撞分離與三級驗證。
- 分為「驗證 → 預覽 → 套用」三步，套用為原子操作。

驗收：

- 手寫 JSON 可以重建含魚、石頭、沉木、斜坡底床與附生水草的魚缸，重複匯入結果一致。
- 改變缸體尺寸後，位置正確縮放、物件尺寸不變。
- 以 `mature` 狀態匯入後模擬 7 個遊戲日，水質維持穩定。
- 非法欄位產生明確錯誤，原場景不變。

### 9-2：辨識服務

- 實作 `POST /v1/recognize`、透視校正、提示、輸出驗證、權杖驗證，以及次數與預算上限。
- 撰寫批次評估腳本，對 9-0 評估集量測物種 Top-3 準確率、邊界框 IoU、JSON 一次通過率、單次成本與延遲，作為 MVP 的基準值。

驗收：

- 所有評估照片都能產生合法的 `SceneDraft`。
- 不支援的物種標為 `approximate` 或 `unknown`，不會以 `identified` 對應到錯誤的項目。
- 模糊、反光或遮擋嚴重時，降低信心值並附加警告。

### 9-3：確認介面

四個畫面，可以前後切換而不遺失修訂：

1. **照片與缸角**（上傳前）：輸入尺寸，拖曳四角與水位線。
2. **清單確認**：在預覽圖上顯示邊界框、辨識狀態與候選前三名；可以修改物種、用 +／− 調整數量、刪除誤判、新增遺漏；`unknown` 必須處理。
3. **位置確認**：拖曳調整位置，用「前／中／後」選擇圖層，調整造景的大小與朝向。
4. **外觀確認**：用滑桿調整色溫、亮度、單寧與濁度，與原照片並排預覽。

驗收：所有項目都能在流程內修正；完成後沒有未處理的 `unknown`；返回或重新辨識不遺失修訂。

### 9-4：端到端流程

- 串接從選圖到套用的完整流程。狀態依序為 `Calibrating`、`Recognizing`、`AwaitingInventoryReview`、`AwaitingPlacementReview`、`AwaitingLookReview`、`ReadyForPreview`、`Applied`，任一步都可能進入 `Failed` 或 `Cancelled`。
- 辨識中顯示目前步驟，不顯示虛假的百分比；逾時、錯誤、次數上限與取消都有回復方式。
- 在獨立的預覽魚缸顯示結果；套用前列出將建立、替代、忽略的項目與警告。

驗收：正常流程可以完成套用；任何失敗都不修改目前的魚缸；還原點可以完整復原。

### MVP 評估關卡

至少請 5 位測試者用自己的魚缸走完流程，再依結果決定方向：

- 主要時間花在修正位置與圖層 → 9-6。
- 主要時間花在修正物種或數量 → 9-5。
- 抱怨造景形狀不像 → 9-7。
- 相似度與完成率都低且原因不屬於以上三項 → 重新檢討功能定位。

### MVP 之後

- **9-5 分割與計數**：用託管的 SAM 3 API（例如 fal）以文字提示分割物件，逐隻找出魚後再判斷物種；可加入短影片輸入。
- **9-6 深度與多視角**：以 Depth Anything 3 推估相對深度，支援多張照片。處理時間變長後改為非同步工作 API，同意說明與資料保存流程同步更新。
- **9-7 專屬石頭與沉木 Beta**：用託管的 SAM 3D Objects 為玩家選擇的造景物生成 GLB，再做網格簡化、碰撞代理、LOD 與失敗回退；產品化前審查 SAM License。

## 品質指標

門檻在第一輪量測後才設定。

| 指標              | 說明                                       |
| ----------------- | ------------------------------------------ |
| 物種 Top-3 準確率 | 正確答案在候選前三名的比例                 |
| 玩家修正時間      | 清單、位置、外觀三個畫面各自的時間         |
| 流程完成率        | 從開始到成功套用的比例，以及各步驟的放棄率 |
| 套用失敗率        | 驗證或套用失敗的比例，以及還原成功率       |
| 主觀相似度        | 「像不像我的缸」1–5 分                     |

另外監控單次成本、延遲、錯誤率，以及替代與未知項目的比例（作為擴充目錄的依據）。

## 主要風險

| 風險                       | 緩解方式                                             |
| -------------------------- | ---------------------------------------------------- |
| 群游重疊、外觀相近的物種   | 數量由玩家確認；三種辨識狀態與類群通用項目           |
| 邊界框不精確、反光與折射   | 透視校正、拍攝引導、位置與外觀確認畫面               |
| 模型產生不存在的物種       | 受限目錄輸出與服務端 ID 驗證                         |
| 匯入後模擬崩潰             | 以成熟穩定狀態起始                                   |
| API 費用被濫用、供應商調價 | 權杖驗證、次數與預算上限；評估腳本可快速驗證替代模型 |
| 照片隱私                   | 移除 EXIF、不保存照片、使用付費方案、明確同意        |
| 套用失敗破壞存檔           | 預覽、原子套用與還原點                               |

## 參考

- [Gemini API 影像理解](https://ai.google.dev/gemini-api/docs/image-understanding)：物件偵測與邊界框格式。
- [Gemini API 價格](https://ai.google.dev/gemini-api/docs/pricing)：價格與各方案的資料使用條款。
- [Meta SAM 3](https://ai.meta.com/blog/segment-anything-model-3/)、[fal 託管 SAM 3](https://fal.ai/models/fal-ai/sam-3/image)：9-5。
- [Depth Anything 3](https://github.com/ByteDance-Seed/Depth-Anything-3)：9-6。
- [SAM 3D Objects](https://github.com/facebookresearch/sam-3d-objects)：9-7。

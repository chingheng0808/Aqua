# MyAqua 照片重建服務

階段 9 的辨識服務：接收實體魚缸的正面照片與缸體參數，回傳 `SceneDraft`（物件清單、候選、邊界框、圖層、燈光水色）與透視校正後的預覽圖。同步、無狀態，**不保存照片**。

## 本機執行

遊戲預設連到 `http://127.0.0.1:8081`，使用真正的 Gemini 辨識。

完成下方環境安裝後，把付費方案金鑰設定在環境變數 `GEMINI_API_KEY`，或放在專案外的 `~/.config/MyAqua/recognition.env`（設定檔權限建議 `600`）：

```dotenv
GEMINI_API_KEY=你的金鑰
```

雙擊本目錄的 **Start AI Recognition.command** 啟動，保持終端機開啟。啟動器會先做一次極小的真實推論，檢查金鑰與模型存取權；若金鑰無效、API 未啟用或配額不足，終端機會直接顯示可處理的原因，而不是等到 App 只出現 `MODEL_ERROR`。也可以指定既有設定檔：

```bash
cd Services/recognition
.venv/bin/python run-local.py --env-file /你的/設定檔.env
```

啟動器僅監聽本機，自動產生本機驗證權杖並寫到遊戲的 `Reconstruction/token.txt`（目前預設為 `~/Library/Application Support/DefaultCompany/My project/Reconstruction/token.txt`），不必把 Gemini 金鑰放進 Unity 或 `.app`。檢查 `http://127.0.0.1:8081/healthz` 應看到 `visionModel: gemini-3.8-flash`；按 Ctrl+C 停止。

### 安裝環境與直接啟動

```bash
cd Services/recognition
uv venv .venv --python 3.12
uv pip install --python .venv/bin/python -e ".[dev]"
.venv/bin/python -m pytest            # 全部測試
.venv/bin/python run-local.py
```

```bash
curl -H "Authorization: Bearer <啟動器產生的本機權杖，或直接啟動時的 AQ_DEV_TOKENS>" \
  -F photo=@tank.jpg -F 'tank={"innerSizeM":{"x":0.884,"y":0.437,"z":0.434},"frontCornersPx":[[144,80],[1080,112],[1032,704],[120,736]],"waterLevel01":0.92}' \
  -F catalogVersion=2026.10.2 -F clientVersion=dev http://127.0.0.1:8081/v1/recognize
```

容器：`docker build -t myaqua-recognition . && docker run -p 8080:8080 -e AQ_DEV_TOKENS=... myaqua-recognition`（不需要 GPU）。

## API

`POST /v1/recognize`（multipart）

| 欄位 | 內容 |
| --- | --- |
| `photo` | JPEG，長邊 ≤ 2048 px，已移除 EXIF（Unity 上傳前處理；服務仍會檢查並只記錄「有沒有」） |
| `tank` | JSON：`innerSizeM`（公尺，支援內部 28～178 × 19～79 × 18～78 cm）、`frontCornersPx`（左上、右上、右下、左下，像素、y 向下，須為凸四邊形）、`waterLevel01` |
| `catalogVersion` | 遊戲的辨識目錄版本，必須與服務的 `catalog/catalog-<版本>.json` 相同 |
| `clientVersion` | 遊戲版本（只記錄） |

驗證：`Authorization: Bearer <權杖>`。開發期比對 `config/service.json` 的 `devTokens`（或環境變數 `AQ_DEV_TOKENS`）；正式版以平台帳號實作 `recognition/auth.py` 的 `Authenticator`。

回應 200：`{"draft": SceneDraft, "rectifiedPreview": "<base64 JPEG>"}`；`SceneDraft` 的 JSON Schema 在 `schema/scene-draft.schema.json`（`python -m recognition.export_schema` 重新產生）。

| 狀態 | 代碼 | 說明 |
| --- | --- | --- |
| 400 | `INVALID_PHOTO`、`PHOTO_TOO_LARGE`、`INVALID_TANK`、`INVALID_CORNERS`、`CATALOG_MISMATCH` | 輸入不合法；不計入次數與預算 |
| 401 | `UNAUTHORIZED` | 權杖無效 |
| 413 | `PAYLOAD_TOO_LARGE` | 檔案超過 `maxUploadBytes` |
| 429 | `RATE_LIMITED` | 超過每位玩家每日次數（`dailyLimitPerPlayer`）或全域每日預算（`dailyBudgetUsd`） |
| 502 | `MODEL_ERROR`、`INVALID_MODEL_OUTPUT` | 模型服務錯誤；或輸出不合格，附上錯誤重試一次後仍不合格 |
| 504 | `MODEL_TIMEOUT` | 超過 `modelTimeoutSeconds` |

## 處理流程

1. 權杖與次數、預算上限（計數器在記憶體中，重啟歸零；多個執行個體時換成 Redis）。
2. 檢查 JPEG、長邊、EXIF、缸體參數與缸角。
3. 依四角做透視校正，裁切到前玻璃範圍（寬高比為缸寬 ÷ 缸高，長邊 ≤ `rectifiedLongEdgePx`）。
4. 呼叫視覺模型（`config/service.json` 的 `visionModel`；`mock` 不連網、依照片雜湊回傳固定結果），以 Pydantic schema 與目錄 ID 驗證；不合格時附上錯誤重試一次。
5. 回傳草稿與校正預覽圖。

## Gemini（AQ-162）

```bash
export GEMINI_API_KEY=...            # 付費方案的金鑰；只放環境變數，不寫進 repo
AQ_VISION_MODEL=gemini AQ_DEV_TOKENS=dev-token .venv/bin/uvicorn recognition.service:main --factory --host 127.0.0.1 --port 8081
```

| 設定（config/service.json） | 說明 |
| --- | --- |
| `visionModel` | 預設 `gemini`；`mock` 僅供明確指定的離線測試，環境變數 `AQ_VISION_MODEL` 可覆寫 |
| `geminiModelId` | 模型 ID（預設 `gemini-3.8-flash`）；環境變數 `AQ_GEMINI_MODEL_ID` 可覆寫 |
| `promptVersion` | 提示檔 `prompts/<版本>.md`，版本寫入 `pipeline.promptVersion` |
| `inputUsdPerMTok`、`outputUsdPerMTok` | 價格（美元／百萬 token），以 Gemini API 價格頁為準；Gemini 3.8 Flash 自 2027-01-01 起調價為兩倍時更新 |
| `estimatedCostUsd` | 每次呼叫預扣的成本，呼叫後以實際 token 數結算 |
| `dailyLimitPerPlayer`、`dailyBudgetUsd` | 每位玩家每日次數、全域每日預算 |

**一律使用付費方案**：免費方案的輸入會被用於改善 Google 的產品，不得用於玩家照片。

模型以結構化輸出回傳 `box_2d`（`[ymin, xmin, ymax, xmax]`、0–1000、y 向下），服務轉成 `box01` 後做後處理：
反光（GLARE）、模糊（BLUR）、遮擋（OCCLUSION）區域內的項目信心值 ×0.7；只有一個低信心（< 0.5）候選的 `identified` 與類群通用項目一律降為 `approximate`。
輸出不合格（ID 不在目錄、種類不符、不是 JSON…）時把錯誤附在提示中重試一次，仍不合格回傳 502。
測試以 `tests/replays/` 的錄製回應重播，不連網。

## 隱私

- 照片只在記憶體中處理，回應後即丟棄；日誌只記錄中繼資料（大小、尺寸、是否有 EXIF、耗時、狀態碼、token 用量），測試確認日誌不含影像或權杖。
- 一律使用 Gemini API 的付費方案（免費方案的輸入會被用於改善 Google 的產品，不得用於玩家照片）。API 金鑰只放在伺服器的環境變數。

## 目錄

`catalog/` 由 Unity 選單 `Aquarium/Setup/Build Content`（或 `Aquarium/Recognition/Export Recognition Catalog`）產生，請勿手動修改。支援範圍見 `catalog/SUPPORTED.md`。

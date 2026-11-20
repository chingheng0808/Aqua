# MyAqua Fish Studio

一鍵生成魚隻 3D 模型的本機服務。輸入照片＋描述，或只輸入魚名（從維基百科／Commons 取資料），產生符合 [myFish 規格](../../fish-kit/making/myFish/README.md)的資料夾，並以 Gemini＋Blender（fish-kit fishgen）建出可匯入遊戲的模型包。設計見 [Docs/FishStudio/Design.md](../../Docs/FishStudio/Design.md)。

## 安裝與啟動

需要 Blender 5（`/opt/homebrew/bin/blender` 或 `/Applications/Blender.app`，或以 `FISHSTUDIO_BLENDER` 指定）與付費方案的 Gemini 金鑰。

```bash
cd Services/fishstudio
uv venv .venv --python 3.12 && uv pip install --python .venv/bin/python -e ".[dev]"
.venv/bin/python -m pytest          # 離線測試，不連網、不計費
```

金鑰放在專案外的 `~/.config/MyAqua/fishstudio.env`（或沿用 `recognition.env`），權限 600：`GEMINI_API_KEY=...`。雙擊 **Start Fish Studio.command** 啟動，服務只監聽 `http://127.0.0.1:8082`，本機權杖寫到遊戲資料夾的 `FishStudio/token.txt`。`/healthz` 應顯示 `blender: true`、`geminiKey: true`。

## 在遊戲中使用

1. Unity 執行一次 `Aquarium/Setup/Add Fish Studio to Game Scene`（Build Game Scene 也會加入），再建置 app。服務沒開時，「新增魚種」畫面標題列會顯示「啟動服務」，按下即開啟 `Start Fish Studio.command`（Terminal 視窗保持開啟；關閉即停止服務），畫面每 5 秒自動重試連線。
2. 遊戲左上角「新增魚種」：選「上傳照片與描述」或「只輸入魚名」，按「開始生成」；右側顯示步驟與 NT$ 花費。
3. 完成後在「可匯入的魚」看預覽，按「匯入遊戲」：下載並核對雜湊，存到 `persistentDataPath/CustomFish/<id>/`，立即出現在商店生物分類，重開遊戲自動載入。

## 流程與費用

`prepare → validate → reference → nofins → vision → build → qa → package`

| 步驟 | 內容 | 模型 |
| --- | --- | --- |
| prepare | 建立 species.md／images／SOURCES.json（已有 species.md 則跳過） | gemini-3.1-flash-lite（search 模式先查維基百科，免費） |
| reference | 標準側面展鰭圖，檢查背景、構圖、裁切 | gemini-3.1-flash-lite-image |
| nofins | 去鰭編輯圖，檢查與原圖對齊 | gemini-3.1-flash-lite-image |
| vision | 胸鰭輪廓、眼睛位置（不合理時改用自動偵測） | gemini-3.1-flash-lite |
| build | Blender 建模、motion.json、預覽、驗證 | — |
| qa | 比對預覽與參考圖，只提醒 | gemini-3.1-flash-lite |
| package | manifest（雜湊、AI 紀錄、費用）並發布到 model/ | — |

- 每次付費呼叫前以最壞估計向帳本（`dataDir/ledger.jsonl`）預留；超過每隻魚上限（預設 NT$3，同一資料夾的所有工作合計）或每日上限（NT$30）就停止，狀態 `over_budget`。正常情況最壞約 NT$2.7，2026-11-20 實測霓虹燈 NT$2.35、28 秒。
- 已送出但失敗的呼叫以預留額記帳；4xx 拒絕不記帳。重啟後未結算的預留視為已花費。付費圖片不自動重試。
- 價格、匯率、模型 ID 在 `config/service.json`；調價或換模型只改設定檔。
- 不使用 Google Search grounding：查詢次數由模型決定、每次另計費，無法保證上限。維基百科可能限制匿名用戶端（429），可在設定檔 `wikimediaContact` 填網址或信箱提高配額。
- `model/` 若已有非 Fish Studio 產生的檔案，不會覆寫；舊的 Fish Studio 產物移到 `work/previous_model_*`。

## API（`Authorization: Bearer <本機權杖>`）

| 方法 | 路徑 | 說明 |
| --- | --- | --- |
| GET | `/healthz` | 不需權杖 |
| POST | `/v1/species` | multipart：`mode`（upload／search）、`nameZh`、`description`、`scientificName`、`lengthCm`、`images[]`；建立資料夾並排入工作，回傳工作 |
| POST | `/v1/jobs` | `{"folder": "<中文名>"}`：為既有資料夾生成 |
| GET | `/v1/jobs`、`/v1/jobs/{id}` | 狀態、步驟、提醒、`costTwd` |
| POST | `/v1/jobs/{id}/resume` | 續跑失敗或中斷的工作（已完成步驟不重做，仍受同一上限） |
| GET | `/v1/packages`、`/v1/packages/{folder}/manifest` | 可匯入的模型包 |
| GET | `/v1/packages/{folder}/files/{name}` | 只提供 manifest 列出且雜湊相符的檔案 |

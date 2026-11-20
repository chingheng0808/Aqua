# Fish Studio：一鍵生成並匯入魚隻 3D 模型（設計稿）

狀態：2026-11-20 使用者確認；#1–#10 已實作（2026-11-21）。Unity 端在 Editor Play Mode 驗證，尚未以 Build and Open macOS App 實機驗證。

## 已確認決策

| 項目 | 決定 |
| --- | --- |
| 匯入位置 | 已建置的 MyAqua.app 執行中直接匯入（runtime），存檔保留自訂魚種 |
| 費用 | 沿用 fish-kit 兩張圖（展鰭圖＋去鰭編輯圖），每隻上限 **NT$3**（原 NT$2 不足以支付兩張圖）；實測霓虹燈 NT$2.35 |
| 人工檢查 | 全自動；完成後顯示預覽，玩家按「匯入」才加入遊戲 |
| 執行位置 | 新的本機服務 `Services/fishstudio`，沿用辨識服務的金鑰與本機權杖機制，headless 呼叫 Blender |
| AI 供應商 | 只用 Gemini；fish-kit 原本的 Codex 步驟全部改為 Gemini |

## 流程

```
App「新增魚種」
 ├─ A. 上傳照片＋描述 ──┐
 └─ B. 只輸入魚名 ──────┤  (B) Gemini Flash-Lite + Google Search grounding 整理 species.md、抓 1–3 張參考圖
                        ▼
  myFish/<中文名>/ species.md + images/          ← 規格見 fish-kit/making/myFish/README.md
                        ▼
  1 參考圖：Flash-Lite Image 以 images 為參考生成 1672×941 真橫側展鰭圖
  2 去鰭圖：同模型編輯 1 → 去鰭圖
  3 Blender fishgen.py 建模（LOD0）＋自動分析圖
  4 Flash-Lite 視覺：胸鰭、眼睛、鰓蓋範圍（結構化 JSON，取代 ask_*.sh）→ 重建
  5 匯出 motion.json＋Albedo、Blender 重匯入驗證、渲染預覽
  6 Flash-Lite 視覺 QA：比對預覽與 species.md 外觀（不合格則標示，不自動重試圖片）
                        ▼
  model/manifest.json status=ready → App 顯示預覽 → 玩家按匯入
                        ▼
  App 複製包到 persistentDataPath/CustomFish/<id>/，runtime 建 Mesh/Material/FishProfile/商品
```

## 費用預算（每隻，匯率與單價寫在設定檔，實作時以官方價格頁重新核對）

| 步驟 | 模型 | 估計 USD |
| --- | --- | --- |
| 資料整理 | Flash-Lite（維基百科摘要＋照片），不使用 Search grounding | 0.002–0.006 |
| 參考圖＋去鰭圖 | Gemini 3.1 Flash Lite Image（約 $0.0336/張 @1K） | 0.067 |
| 視覺問答 ×3＋QA | Flash-Lite | 0.003–0.006 |
| 合計 | | 最壞約 0.082（NT$2.72）；實測 0.071（NT$2.35） |

- 每次呼叫前以「已花費＋本步最壞估計」檢查上限，超過就停止並寫 `status: over_budget`，不得超支。
- 實際花費以回應的 usage metadata 計算，寫入 manifest 與服務端持久化帳本（重啟不歸零）。
- 失敗步驟不自動重試付費圖片；玩家可明確按「重跑」並另計費。

## 主要風險

- Flash-Lite Image 的去鰭編輯可能改變構圖；第 2 步後檢查兩圖的魚體對齊（輪廓 IoU、口與尾柄位置），不合格就停止並標示失敗。
- fish-kit 腳本目前為 Windows 專用（`cygpath`、`codex.exe`），需改寫成跨平台 Python。
- 遊戲目前以 ScriptableObject 資產定義魚種、商品與圖鑑；runtime 魚種需要新的註冊層，並在找不到模型包時保留存檔紀錄、不刪除魚。
- 網路圖片授權不明：只當生成參考，不直接進貼圖，來源記錄在 SOURCES.json。

## Issue 拆分（待確認後建立於 Linear，標籤沿用）

| # | 標題 | 標籤 | 驗收 |
| --- | --- | --- | --- |
| 1 | myFish 規格與三個樣本遷移（species.md front matter、SOURCES.json） | 工具 | 驗證腳本讀三個樣本皆通過；原內容保留 |
| 2 | fishgen 跨平台化，Codex 步驟抽成可替換的影像供應介面 | 工具 | macOS 用既有 refs 重建一隻 fish-kit 魚，輸出與原版一致 |
| 3 | Services/fishstudio 骨架：本機權杖、工作佇列、持久化費用帳本、健康檢查 | 系統 | pytest；重啟後帳本保留；超支前中止 |
| 4 | Gemini 參考圖／去鰭圖生成＋對齊檢查 | 魚類 | 錄製回應的離線測試；一次真實生成（需使用者授權費用） |
| 5 | Gemini 視覺問答取代 ask_pects/eyes/heads，輸出 fishgen 所需 JSON | 魚類 | 以三個樣本比對既有 pect/eye json 的誤差 |
| 6 | 建模、motion.json 匯出、驗證與預覽，產出 model/manifest.json | 魚類 | 霓虹燈全流程產出 ready 包 |
| 7 | 魚名搜尋整理：grounding 產生 species.md 與參考圖下載 | 工具 | 來源連結可查、缺資料標示「資料不足」 |
| 8 | Unity runtime 載入器：由模型包建立 Mesh/Material/FishProfile（無 UnityEditor 依賴） | 魚類 | 與 Editor 匯入的霓虹燈 Mesh 頂點／部位一致 |
| 9 | 自訂魚種註冊：商品、圖鑑、存檔、缺包容錯 | 系統 | 匯入→購買→存檔→重開 app 仍在；刪包後存檔不損壞 |
| 10 | App「新增魚種」介面：上傳／搜尋、進度、費用、預覽與匯入 | 系統 | Build and Open macOS App 後完整走一次 |

順序：1→2→3→4/5→6→8→9→10，7 可在 3 之後並行。

## 實作紀錄（2026-11-20）

- 不使用 Google Search grounding：查詢次數由模型決定且每次另計 US$0.014，無法保證每隻魚上限；改用維基百科／Commons（附授權）。
- fish-kit 的 `head_rig.py pectgrid/grid` 依賴套件中沒有的 `grid.py`；改為讓 Gemini 以 0–1000 正規化座標回答，不需格線圖。
- 遊戲只使用 7 部位 motion.json，不使用 fish-kit 的鰓蓋／下顎動畫，因此不生成鰓部照片（省一張圖）。
- 正三角燈原始 `build_model.py` 的胸鰭位移條件（`_FIN.x > 3.5`）也包含眼球（部位 6）；新驅動只移動部位 4。以既有參考圖重建時，魚身與各鰭頂點、UV、部位與原版逐一相同。

## Unity 端（2026-11-21）

- `Scripts/Fish/FishMotionData.cs`：motion.json 解析與網格寫入移到 Runtime；Editor 的 FishMotionImporter 委派給它（Validate Pearl and Neon Models、Validate Fish Kit Motion 仍 PASS）。
- `Scripts/CustomFish/`：`CustomFishManifest`（manifest 驗證與 SHA-256）、`CustomFishLibrary`（persistentDataPath/CustomFish/<id>，暫存資料夾安裝後替換）、`CustomFishSpecies`（執行期 Mesh／貼圖／材質／FishProfile／商品，範本：7 cm 以下霓虹燈、以上珍珠馬甲，速度依體長縮放）、`CustomFishRegistry`（DefaultExecutionOrder -400，存檔載入前註冊）、`FishStudioClient`、`FishStudioUI`（`Art/UI/FishStudioUI.uxml`／`.uss`）。
- `ShopCatalog` 新增執行期商品（不序列化、不寫回資產，場景結束時移除）；商品 id `custom.fish.<id>`，FishProfile 名稱 `Custom_<id>`，價格每公分 15 元（30–600）。
- `GameSave`：找不到的 `Custom_*` 魚與 `custom.fish.*` 庫存原樣保留並在下次存檔寫回，模型包恢復後即可再出現。
- 選單 `Aquarium/Setup/Add Fish Studio to Game Scene` 可重複執行；Build Game Scene 也會加入。
- 費用上限改以「每隻魚」計（資料夾 `work/.budget_key`），同一隻魚的所有工作共用 NT$3；刪除資料夾重建視為新魚。

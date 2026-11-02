# MyAqua — Codex 專案指引

本檔為 Codex 在此專案的主要工作指引，適用於整個儲存庫。`CLAUDE.md` 保留供 Claude Code 使用；Codex 的專案規範以本檔為準。使用者當次明確指示優先於本檔；子目錄若有更具體的 `AGENTS.md`，依其適用範圍遵循。

## 專案目標與溝通

- 開發以視覺擬真為第一優先的水族箱模擬器，玩家可購買觀賞魚、水草與設備。水質等模擬為次要，主要用來驅動視覺變化。
- 效能目標為 M1 等級晶片 60 fps；沒有實際量測時，不宣稱已達成目標。
- 回覆、程式註解與驗收說明使用繁體中文；識別名稱沿用既有英文命名。
- 一次聚焦一個 issue 或小步驟，動手前簡短說明計畫，完成已授權的實作與驗證。一般實作細節自行判斷，不逐步要求確認。
- 完成後說明修改內容、驗證結果、要按哪個 Unity 選單、預期看到什麼，以及尚未驗證或需要手動操作的項目。

## 技術環境

- Unity 6.6，目前為 `6000.6.3f1`，以 `ProjectSettings/ProjectVersion.txt` 為準。
- URP `17.6.0`，Forward+、Linear 色彩空間；版本以 `Packages/manifest.json` 與 `Packages/packages-lock.json` 為準。
- macOS Apple Silicon、Metal、C#，編輯器為 VS Code。
- 輸入使用新版 Input System，不使用舊版 Input Manager。
- 長度單位：1 Unity unit = 1 公尺；速度以公尺／秒表示。

## 目錄與修改範圍

| 路徑 | 用途 |
| --- | --- |
| `Assets/_Project/Scripts/` | Runtime 程式；`Aquarium.Runtime.asmdef`，根命名空間 `Aquarium` |
| `Assets/_Project/Editor/` | Editor 工具；`Aquarium.Editor.asmdef`，根命名空間 `Aquarium.Editor`，僅限 Editor |
| `Assets/_Project/Shaders/` | 手寫 URP Shader 與共用 HLSL |
| `Assets/_Project/Art/` | 材質、網格與美術資產 |
| `Assets/_Project/Scenes/` | 專案場景，測試場景為 `AquariumTest.unity` |
| `Assets/_Project/Data/` | ScriptableObject 等設定資產 |
| `Assets/SourceFiles/Settings/` | 既有 URP 設定資產，由 Configure URP 工具維護 |
| `Screenshots/` | 截圖輸出，已由 Git 忽略 |

- 一般功能修改限於 `Assets/_Project/`。已知例外為 Configure URP 維護的 `Assets/SourceFiles/Settings/`、截圖工具輸出的 `Screenshots/`，以及使用者明確要求的根目錄文件（例如本檔）。
- 需要新增套件或修改其他範圍時，先說明原因與影響；使用者已明確授權的範圍不必重複詢問。不要順便升級 Unity 或套件。
- 不手動修改 `Library/`、`Temp/`、`Logs/`、`obj/`、`UserSettings/`、自動產生的 `.csproj`／`.sln` 或套件快取。
- 保留資產的 `.meta` 與 GUID；移動或改名資產時連同 `.meta` 處理。新增資產優先由 Unity 產生 `.meta`，不可複製其他資產的 GUID。
- 優先透過 Editor API 修改場景、材質、Prefab 與 ScriptableObject；避免大量手改序列化 YAML 造成參照遺失。

## 程式與渲染規範

- URP Renderer Feature 一律使用 Render Graph API（`RecordRenderGraph`）；禁止使用舊式 `Execute()` 渲染流程與 `cmd.Blit`。
- 使用 Unity 6 API，例如 `FindFirstObjectByType`、`Rigidbody.linearVelocity`；不引入已淘汰的 API。
- 自訂 Shader 一律手寫 URP 相容的 `.shader`／`.hlsl`，不新增 `.shadergraph`。
- Runtime 不依賴 `UnityEditor`；Editor 工具放在 Editor assembly，沿用既有命名空間與四空白縮排風格。
- 可調整的行為數值用 `[SerializeField]` 或 ScriptableObject 暴露；沿用 `FishProfile` 這類資料與行為分離方式。
- 避免在每幀迴圈重複搜尋物件、配置暫存集合或建立材質。修改渲染與魚群行為時留意 CPU、GPU 與 GC 成本。
- 正式的設定與測試場景建立流程寫成 `Aquarium/` 選單下可重複執行的 Editor 工具，不只留下臨時的場景操作。

## 現有工具與模組

| 選單 | 功能與驗收入口 |
| --- | --- |
| `Aquarium/Setup/Configure URP` | 開啟 RP Asset 的 Depth Texture、Opaque Texture、HDR，Renderer 設為 Forward+；檢查 Console 的變更或「已是目標狀態」訊息 |
| `Aquarium/Setup/Build Test Scene` | 重建 `Assets/_Project/Scenes/AquariumTest.unity`，包含 90×45×45 公分魚缸、缸架、房間、燈具與攝影機 |
| `Aquarium/Setup/Generate Fish Mesh` | 產生／更新 `Assets/_Project/Art/Meshes/Fish_Basic.asset`；魚體長 5 公分，不含尾鰭 |
| `Aquarium/Capture Screenshot` | 擷取 Game 畫面至 `Screenshots/`，更新 `Screenshots/latest.png`；快捷鍵 Cmd+Alt+S |

- 工具實作位於 `Assets/_Project/Editor/Setup/` 與 `Assets/_Project/Editor/CaptureScreenshot.cs`。修改後仍須可重跑，不累積重複物件或資產。
- Build Test Scene 會覆蓋測試場景；執行前檢查是否有需保留的手動修改。現有生成器只建立基礎魚缸環境，不保證自動加入魚類物件。
- `Scripts/Fish/FishProfile.cs`：魚體尺寸、速度、擺尾與轉向參數；預設資料位於 `Data/FishProfile_Default.asset`。
- `Scripts/Fish/FishMotor.cs`：衝刺／滑行、轉向與擺尾相位；外部導航透過 `DesiredForward` 控制方向。不要把尚未實作的缸內導航視為現成功能。
- `Shaders/FishSwim.shader` 與 `Shaders/FishDeform.hlsl`：魚體變形。魚頭朝本地 +Z；`FishMotor` 以 MaterialPropertyBlock 傳入 `_Phase`、`_Amplitude`、`_TurnBend`。修改時維持 C# 與 Shader 的契約。
- 魚體變形須在 ForwardLit、ShadowCaster、DepthOnly pass 保持一致，並同步處理法線與切線。擺尾相位由 C# 累加，不以 Shader `_Time` 直接替代。
- 上述內容是接手入口，實際狀態仍須讀取當前檔案與 Git 差異確認，不據此推定 issue 已完成。

## Unity 操作與驗證

- 專案已安裝 `com.coplaydev.unity-mcp`，但這不代表目前 Codex 工作階段已連接 Unity。先確認本次實際可用的工具；不要假設 `.claude/settings.json` 的外掛設定適用於 Codex。
- Unity MCP 可用時，修改程式後觸發或等待 Unity refresh／編譯完成，再讀取 Console。修正本次變更造成的 C# 或 Shader 編譯錯誤後重新確認；既有錯誤須另外說明。
- 可以用 MCP 建立或調整 GameObject、元件做實驗；需保留的設定應回寫到 Editor 生成工具或正式資產。
- 判斷畫面時，先執行 `Aquarium/Capture Screenshot`，確認產生本次截圖，再讀取 `Screenshots/latest.png`；不要用舊截圖推斷新結果。動態行為另需在 Play Mode 觀察。
- 依變更選擇驗證：程式改動確認編譯與相關行為；Shader 改動檢查材質、光照、陰影與深度效果；生成器改動確認重跑結果。
- 目前沒有專案自有的自動化測試套件或 CLI 建置腳本。不要編造測試命令，或以一般 `dotnet build` 取代 Unity 驗證；新增測試基礎設施前先確認任務需求與套件限制。
- MCP 不可用時，仍完成可做的程式修改與靜態檢查，清楚標示「未經 Unity 編譯／執行驗證」，並列出具體手動步驟、選單、需指派的元件／資產與預期結果。不可宣稱 Console 無錯誤或畫面已通過驗收。
- 純文件修改只需核對內容、路徑與差異，不需要重建場景或啟動 Unity。

## 已知渲染細節

以下沿用專案在 Unity `6000.6.3f1`／URP `17.6.0` 的實作紀錄；升版後需重新確認。

- URP 透明材質設定 `_Surface` 與 `_Blend`；MaterialPostprocessor 在 import 時會重算混合狀態、關鍵字與 renderQueue，手寫 `_SrcBlend` 可能被覆蓋。`_ALPHAPREMULTIPLY_ON` 搭配 `_SrcBlend=One` 是 preserve specular lighting 的預期結果，不要直接當成 bug。
- 現有測試場景水族燈強度為 3 candela，見 `BuildTestScene.cs`。透明高光不隨 alpha 衰減，多層透明面會累加，調光時以實際畫面為準。
- URP Rectangle Area Light 僅支援 Baked；需照亮動態物件的矩形燈具使用 emissive mesh 搭配 Spot Light。
- `AssetDatabase.FindAssets` 可能找到 `Packages/` 內的唯讀資產；修改前以 `path.StartsWith("Assets/")` 過濾，並遵守本檔的修改範圍。

## Linear 工作流程

- 團隊：Aquarium（代號 `AQ`）；專案：擬真水族箱模擬器。開發階段 0–8 對應專案 Milestones。
- 使用者指定 issue 時，先讀取內容與驗收條件。開始處理時改為 `In Progress`。
- 開始新階段時，先拆成每個可在一次對話完成的 issue，列出清單讓使用者確認後再建立。
- 每個 issue 寫清楚目標、實作重點、驗收方式（選單、操作與預期畫面）。標籤沿用：視覺、魚類、水體、水草造景、系統、工具、Bug。
- 完成後在 issue 留言記錄修改檔案、驗證方式與結果、已知限制，再設為 `In Review`。不要自行設為 `Done`，畫面效果由使用者確認後關閉。
- 發現與當前 issue 無關的問題不要順手修改，另建 issue 放入 `Backlog`；不要刪除任何 issue。
- Linear 工具不可用時，提供待建立或更新的文字內容，說明未同步；不要虛構 issue 編號、狀態或留言成功。已明確的本機任務可繼續完成。

## Git 與交付

- 開始前用 `git status --short` 與相關 diff 確認現況；保留使用者與其他工具留下的未提交、未追蹤檔案，不覆寫或清除無關內容。
- 完成前檢查差異與 `git diff --check`；新增且尚未追蹤的檔案也需另外檢查，確保沒有意外資產或設定變動。
- 只在使用者要求時 commit／push；commit 訊息以實際 issue 編號開頭，例如 `AQ-12 新增焦散 shader`，沒有 issue 時不要捏造編號。
- 不直接修改 `.git/`，不執行破壞性的 reset、clean 或批次刪除。若寫入 Git 或其他操作受環境權限阻擋，說明限制並提供使用者可自行執行的精確指令，不繞過限制。
- 交付區分「已實作」「已驗證」與「待使用者確認」，尤其不要將編譯成功等同於視覺驗收完成。

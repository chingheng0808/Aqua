# 專案：擬真水族箱模擬器

## 目標
以視覺擬真為第一優先的水族箱模擬器，玩家可購買觀賞魚、水草、設備器材。
水質等系統模擬為次要，主要用途是驅動視覺變化。

## 技術環境
- Unity 6.6、URP（Forward+）、macOS Apple Silicon（Metal）
- C#，編輯器為 VS Code
- 輸入使用 Input System（新版），不使用舊版 Input Manager
- 單位：1 unit = 1 公尺

## 必須遵守
- URP Renderer Feature 一律使用 Render Graph API（RecordRenderGraph），禁止使用舊的 Execute() 與 cmd.Blit 寫法
- 使用 Unity 6 API（例如 FindFirstObjectByType、Rigidbody.linearVelocity），不使用已淘汰的舊 API
- Shader 一律手寫 URP 相容的 HLSL（.shader / .hlsl），不產生 .shadergraph
- 程式放在 Assets/_Project/，依 Scripts、Shaders、Editor、Art、Scenes、Data 分類；Runtime 與 Editor 使用各自的 asmdef
- 可調整數值用 [SerializeField] 或 ScriptableObject 公開，方便在 Inspector 調整
- 不修改 Assets/_Project/ 以外的檔案；需要新增套件時先告訴我
- 無法用程式或 MCP 完成的設定，請列出我要手動操作的步驟

## Unity MCP
- 本專案已連接 Unity MCP
- 修改程式後，透過 MCP 讀取 Console 確認沒有編譯錯誤；有錯誤就自行修正，再次確認
- 可以透過 MCP 直接建立、修改 GameObject 與調整元件數值來做實驗
- 專案設定與測試場景的產生仍寫成 Editor 腳本（選單「Aquarium/」），可重複執行重建
- 需要判斷畫面時，先截圖，再讀取 Screenshots/latest.png

## 專案管理（Linear）
- 使用 Linear 管理所有工作，團隊為「Aquarium」（代號 AQ），專案為「擬真水族箱模擬器」
- 開發階段 0–8 對應 Linear 專案的 Milestones
- 開始新階段時，先把階段內容拆解成多個 issue（每個 issue 可在一次對話內完成），列出清單給我確認後再建立
- 每個 issue 要寫清楚：目標、實作重點、驗收方式（要按哪個選單、預期看到什麼）
- 標籤：視覺、魚類、水體、水草造景、系統、工具、Bug
- 開始處理 issue 時，狀態改為 In Progress
- 完成後在 issue 留言：修改了哪些檔案、如何驗證、已知限制，然後狀態改為 In Review
- 不要自行把 issue 標為 Done；畫面效果由我確認後再關閉
- git commit 訊息開頭加上 issue 編號，例如「AQ-12 新增焦散 shader」
- 開發中發現與目前 issue 無關的問題或改進點，不要順手修改，另外建立 issue 放進 Backlog
- 不要刪除任何 issue

## 工作方式
- 一次只做一個小步驟，動手前先簡短說明計畫
- 完成後告訴我：要按哪個選單、預期會看到什麼
- 效能目標：M1 等級晶片 60 fps
- 用繁體中文回覆，程式註解也用繁體中文
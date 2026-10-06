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
- 使用 Unity 6 API（例如 FindAnyObjectByType、Rigidbody.linearVelocity），不使用已淘汰的舊 API（Unity 6.6 起 FindFirstObjectByType 也已淘汰）
- Shader 一律手寫 URP 相容的 HLSL（.shader / .hlsl），不產生 .shadergraph
- 程式放在 Assets/_Project/，依 Scripts、Shaders、Editor、Art、Scenes、Data 分類；Runtime 與 Editor 使用各自的 asmdef
- 可調整數值用 [SerializeField] 或 ScriptableObject 公開，方便在 Inspector 調整
- 不修改 Assets/_Project/ 以外的檔案；需要新增套件時先告訴我
  - 已知例外：URP 設定資產位於 Assets/SourceFiles/Settings/，由「Aquarium/Setup/Configure URP」維護
  - 已知例外：階段 9 的辨識服務（Python）放在 repo 根目錄的 Services/recognition/；其中 catalog/ 的目錄匯出檔由 Unity 選單產生。修改服務後執行 `cd Services/recognition && .venv/bin/python -m pytest`（環境建立見該目錄的 README）
- 無法用程式或 MCP 完成的設定，請列出我要手動操作的步驟
- 批次刪除大量檔案會被權限機制擋下，這類一樣列出指令給我自己執行

## Unity MCP
- 本專案已連接 Unity MCP
- 修改程式後，透過 MCP 讀取 Console 確認沒有編譯錯誤；有錯誤就自行修正，再次確認
- 可以透過 MCP 直接建立、修改 GameObject 與調整元件數值來做實驗
- 專案設定與測試場景的產生仍寫成 Editor 腳本（選單「Aquarium/」），可重複執行重建
- 需要判斷畫面時，先執行選單「Aquarium/Capture Screenshot」，再讀取 Screenshots/latest.png

## 現有選單工具（Aquarium/）
以下皆可重複執行，重跑結果一致
- `Aquarium/Setup/Configure URP` — 校正所有 RP Asset 的 Depth/Opaque Texture、HDR、HDR 調色（Color Grading Mode = High Dynamic Range、LUT 32），以及 Renderer 的 Forward+ 與 Renderer Feature（水中光學、半透明魚鰭），並關閉 URP Global Settings 的「剝除未使用的後製」（景深在執行期才加進 Volume，否則建置版沒有景深）
- `Aquarium/Setup/Build Test Scene` — 重建 Assets/_Project/Scenes/AquariumTest.unity（90×45×45 公分魚缸與四角矽利康接縫、前低後高的高度場底砂與水草泥材質、缸架、房間、燈具、攝影機）；內容與既有檔案只差 fileID 時保留原檔，不產生 git diff
- `Aquarium/Setup/Build Atmosphere Scene` — 以 Build Test Scene 的流程重建 Assets/_Project/Scenes/AquariumAtmosphere.unity，再加入階段 4 氛圍與光柱；同樣只差 fileID 時保留原檔
- `Aquarium/Setup/Build Aquascape Scene` — 以 Build Atmosphere Scene 的流程重建 Assets/_Project/Scenes/AquariumAquascape.unity（14 條燈科魚），再以固定種子加入示範造景物與水草（後景苦草、中景紅蝴蝶、前景牛毛氈、沉木上的莫絲）、魚推開水草的擾動場，以及造景模式（Tab 切換、擺放工具、水草筆刷（Ctrl 擦除、Alt 修剪）、復原／重做、自動存讀檔）；階段 5 的驗收場景，同樣只差 fileID 時保留原檔
- `Aquarium/Setup/Build Showcase Scene` — 以 Build Aquascape Scene 的流程重建 Assets/_Project/Scenes/AquariumShowcase.unity，再加入階段 6 的觀賞攝影機（Cinemachine：1 正面觀賞、2 微距、3 跟拍、C 循環、F 換目標魚；造景模式時暫停 Brain）、後製（ACES、Bloom、底片顆粒、暗角、依燈具色溫的白平衡、微距景深）與燈具日夜週期（] 加速、[ 減速、P 暫停；Inspector 可直接設定時刻），並在同一個魚群加入 5 條鼠魚（外部模型，起始位置避開造景物）；階段 6 的驗收場景，同樣只差 fileID 時保留原檔
- `Aquarium/Setup/Build Game Scene` — 以 Build Showcase Scene 的流程重建 Assets/_Project/Scenes/AquariumGame.unity，再加入階段 8 的遊戲狀態（AquariumGame：錢包、庫存）與商店 UI（B 開關、分類分頁、購買；與造景模式互斥，開啟時只啟用 Shop action map），買活體時由魚群上的 FishSpawner 從水面附近放入；活體商品卡顯示入缸建議（StockingAdvisor：FishProfile 的建議群體數、泳層、最低水量、負載倍率與性格標籤，計算買完後的群體數與生物負載），群體不足、接近／超過承載量、缸太小或咬鰭與長鰭不相容時先警告，再按一次「仍要購買」才購買；造景模式的調色盤只列出擁有的造景材料與水草並顯示剩餘數量（擁有數 − 缸中已有）；造景模式 Alt＋拖曳修剪接近成株的水草，插枝與分株加進擁有數、可重新種植，復原時收回；場景原有的示範魚與示範造景計入庫存；設備（EquipmentController）依已安裝的過濾器、燈具、打氣石切換出水口與流速、燈具亮度（AquariumDayCycle.LampScale，0 = 沒有燈）、打氣石與水質因子，新遊戲只附贈標準水族燈（EconomySettings.startingItems）；維護面板（M，MaintenanceUI，內容可捲動）顯示水族箱評分（AquariumRatingMonitor 每秒重算：健康、水質、飼養數量、水草、造景五個分項 0～100 與改善原因，參數 Data/Simulation/AquariumRating_Default.asset 每次重設）與水質並可餵食（水面撒下 FoodFlakes，漂浮、下沉、沉到底砂停留後淡出；FishSchool.Food 讓魚追飼料：中上層的魚吃離底砂 6 cm 以上的、鼠魚吃底砂上的，每條一餐一片，吃到即消失）、使用活性碳與除藻劑、換水 30%、刷玻璃，畫面在約 1 秒內漸變；點魚選取（FishSelection：射線對頭尾膠囊、點到魚不敲玻璃）與個體資訊卡（FishInfoUI：暱稱與命名（最多 12 字，輸入時暫停快捷鍵）、物種與個體 ID、健康、進食、目前行為、入缸時間，可跟拍與切換下一條同種魚，魚死亡或撈出時自動關閉）；水草生長（PlantGrowth：遊戲中新種下的水草從 35% 大小開始，依燈具光照與水中養分在 PlantProfile 的 growthHours 內長成，條件不足時停止並褪色；以 64 個生長階段原地重寫 GPU 資料，示範水草為成株）；攝影模式（K，PhotoMode：暫停時間、隱藏所有 UI，右側面板切換視角、視野角、景深（對焦、光圈）、曝光、時刻預覽、凍結動作；空白鍵拍照，含後製不含 UI，存到 persistentDataPath/Photos；K／Esc 離開後全部還原，不修改場景或 URP 資產）；相簿與攝影挑戰（L 或右上角「相簿」，PhotoAlbum／PhotoAlbumUI：攝影模式拍下的相片登記索引與 320 寬縮圖，檢查燈科魚特寫、群游構圖、日落與夜景、健康水族箱全景四個挑戰並發放一次性獎勵；縮圖點開可預覽、開啟原圖、刪除，檔案遺失時略過）；生物圖鑑（N 或右上角「圖鑑」，Encyclopedia／EncyclopediaUI：項目由商店目錄的活體、水草、設備產生，未發現為剪影；魚與水草在缸中出現或拍到時發現、設備擁有時發現，累計成功飼養天數與拍攝次數，飼養滿 24 遊戲小時或拍過一次後解鎖 FishProfile／PlantProfile 的飼養資料；與商店面板互斥）；委託（J 或右上角「委託」，CommissionBoard／CommissionUI：分數類維持一段遊戲時間、魚群與水草數量、維護次數，可有期限；完成時提示，在左側面板領取獎勵，每個只能領一次）；遊戲存讀檔 GameSave（多存檔槽（AQ-138，G 或右上角「存檔」，SaveSlots／SaveSlotUI）：每個槽是 persistentDataPath/Game/<id>.json，索引 Game/slots.json 記錄名稱、摘要（存檔時間、金錢、魚數、水草數、遊戲天數）與目前的槽；可新增（從起始狀態開始）、載入（先存目前的槽再原地套用目標槽，不重新載入場景）、重新命名、刪除（按兩次確認，使用中的槽不能刪）；舊版 game.json 原地成為「預設存檔」；讀取失敗的存檔備份成 <id>.corrupt-時間.json 後從起始狀態開始，損壞的索引由存檔重建；多魚缸（AQ-139，存檔面板上方）：同一個存檔可有多座魚缸，魚、庫存（含已安裝的設備）、水質、時間、造景與死亡紀錄屬於魚缸，金錢、委託、相簿、圖鑑屬於整個存檔；新魚缸是空的（只有附贈的標準燈）；切換時先收起目前魚缸再原地套用目標魚缸並立即存檔；可改名、刪除（使用中的不能刪）；版本 2 加入委託進度、版本 3 加入魚的個體 ID、暱稱與入缸時間，舊存檔補發 ID；版本 4 加入水草生長進度，舊存檔為成株；版本 5 加入相簿索引與攝影挑戰；版本 6 加入圖鑑進度，舊存檔依缸中內容重新發現；版本 7 加入多魚缸（上層欄位是目前的魚缸，其他魚缸在 tanks），舊存檔為單一的「魚缸 1」；persistentDataPath/Game/game.json：金錢、庫存、魚、水質、時間與造景；變動後延遲、每分鐘、停止 Play 時自動存檔；Game 場景的 AquascapeSave 關閉，layout.json 留給 Aquascape／Showcase）；魚的死亡（健康低於 deathHealth 持續 deathHours 遊戲小時：FishCorpse 移出魚群、翻肚沉底、腐敗增加養分，留置 corpseHours 且畫面停留 minCorpseSeconds 後移除；庫存同步、上方提示、死亡紀錄寫進存檔）；水質模型 WaterQuality（濁度、藻類、單寧、玻璃髒污、每條魚的 FishHealth（FishSchool 每幀讀取：健康低於 0.9 時限制速度，並寫入 FishSwim 的 _Health 讓體色變淡、虹彩變弱、魚鰭變混濁），參數 Data/Simulation/WaterQuality_Default.asset 每次重設）與日夜週期共用時間倍率與暫停；WaterAppearance 依水質覆寫水的吸收與濃度、給日夜週期散射色調（綠水、茶水、混濁），並以全域 _AquaGlassDirt／_AquaGlassLight 讓 TankGlass 在水面下的玻璃內側長出藻斑與藻膜（GlassAlgae.hlsl）；Esc 暫停選單（AQ-142，PauseMenuUI）：觀賞模式按 Esc 先關閉開著的面板或取消選魚，都沒有時開啟選單並暫停日夜週期（關閉時還原），可繼續、開設定、開存檔與魚缸、存檔並離開遊戲（Editor 中停止 Play）；畫質與幀率設定（O 或右上角「設定」，PlayerGraphicsSettings／GraphicsSettingsUI）：畫質低／中／高（render scale 75／85／100%、SSAO、燈具陰影、體積光取樣與光柱；MSAA 2× 全部保留）與幀率上限 30／60／無限制，以及主音量、環境、設備、介面音量與靜音（PlayerAudioSettings，套到 AquariumMixer 的公開參數），都存在 PlayerPrefs；聲景（AquariumSoundscape：啟用時建立固定 6 個 AudioSource，房間底噪與水流、過濾器與打氣石的 3D 設備聲依已安裝的設備淡入淡出，維護動作與 UI 按鈕播放一次性音效）；執行期修改的 URP 資產與 SSAO 在停止 Play 時還原，遊戲中的幀率上限優先於 Dev/Frame Limit；階段 8 的遊戲場景，同樣只差 fileID 時保留原檔
- `Aquarium/Setup/Build Content` — 內容擴充管線（AQ-137）：依序執行 Build Plant Species、Build Fish Species、Build Aquascape Assets、Build Shop Catalog、Build Recognition Catalog，最後執行 Validate Content Catalog 與 Validate Recognition Catalog。新增水草在 BuildPlantSpecies.Catalog 加一列（PlantProfile 作者值、網格族、調色盤順序與商品）、新增魚在 BuildFishSpecies.Catalog 加一列（含商品；外部模型先放 Art/Models/Fish/ 並執行 Import Fish Models），執行這個選單後商店、造景調色盤與圖鑑都會帶到新內容；重跑結果一致
- `Aquarium/Setup/Build Recognition Catalog` — 照片重建的辨識目錄（AQ-154）：產生 Data/Substrates/ 的底床素材 SubstrateProfile（水草泥、淺色細砂；以 MaterialPropertyBlock 套到 Substrate shader）與 Data/Recognition/RecognitionCatalog.asset（具體項目＋類群通用項目 *.generic，通用項目以 standInId 的素材替代），並匯出 Services/recognition/catalog/catalog-<版本>.json 與 SUPPORTED.md（內容相同時不重寫）。具體項目的 catalogId（與商品 id 相同，同一種造景材料的變體共用）、類群、英文外觀描述與預設圖層寫在 BuildFishSpecies／BuildPlantSpecies 的 Catalog 與 BuildAquascapeAssets；通用項目、底床與不支援清單寫在 BuildRecognitionCatalog；catalogId 發布後不要改，目錄內容改變時把 Version 的序號加一；`Aquarium/Recognition/Export Recognition Catalog` 只重新匯出
- `Aquarium/Setup/Build Aquascape Assets` — 產生石頭、沉木的佔位網格與 HardscapeProfile、造景目錄 Data/Aquascape/AquascapeCatalog.asset、造景 UI 的 PanelSettings 與選取圈材質；覆寫既有資產並保留 GUID
- `Aquarium/Setup/Build Audio` — 產生聲景資產（AQ-135）：Art/Audio/ 下以固定種子程序合成的佔位音檔（房間底噪、水流、過濾器、氣泡、餵食、換水、刷玻璃、加藥、按鈕；循環音頭尾交叉淡化）、Data/Audio/AquariumMixer.mixer（Master 底下 Ambience／Equipment／UI，公開 MasterVolume、AmbienceVolume、EquipmentVolume、UIVolume；Unity 沒有公開 API，以反射呼叫編輯器內部的 AudioMixerController，已存在且結構正確時保留）與 Data/Audio/AquariumAudio.asset（AquariumAudioProfile，換正式音檔時直接替換引用）；重跑結果一致
- `Aquarium/Setup/Build Shop Catalog` — 產生／覆寫 Data/Shop/ 下的示範商品 ProductDefinition（活體與水草取自 Build Fish Species／Build Plant Species 的規格表，加上設備、造景材料、耗材，共 18 項；引用既有的 FishProfile／PlantProfile／HardscapeProfile）與商店目錄 ShopCatalog；商品 id 是存檔的對應鍵，發布後不要改；覆寫既有資產並保留 GUID，重跑結果一致
- `Aquarium/Setup/Build Commissions` — 產生／覆寫 Data/Commissions/ 下的首批委託 CommissionDefinition（換水、清澈的水、健康的魚、燈科魚群、紅蝴蝶草叢、展示級水族箱）與 CommissionCatalog；委託 id 是存檔的對應鍵，發布後不要改；覆寫既有資產並保留 GUID
- `Aquarium/Build/Build macOS App` — 把 AquariumGame 建置成 Builds/macOS/<產品名稱>.app（AQ-141）：場景清單直接傳給 BuildPipeline，不修改 Build Settings、PlayerSettings；建置前檢查場景、編譯錯誤與水中光學 Renderer Feature 的 shader 引用；建置時 URP 會改寫 Assets/SourceFiles/Settings 的設定資產（shader 預篩選旗標、全域設定清單、預設 Volume 的元件預設值），建置後自動還原，不產生 git diff；Console 輸出大小、耗時與最大的資產。建置版與 Editor 共用 persistentDataPath（公司／產品名稱決定），存檔互通
- `Aquarium/Recognition/Import Scene Description...`（AQ-159）— AquariumGame 的 Play 中選擇場景描述 JSON：驗證 → 列出報告 → 預覽摘要 → 確認後取代目前魚缸的內容（SceneImporter：先在存檔資料夾寫 restore-時間.json 還原點，只保留最近一份；任何一步失敗都回復；成功後立即存檔；匯入的內容直接成為擁有的物品，設備為標準燈與圓桶過濾器）；`Aquarium/Recognition/Restore Before Import` 以最近的還原點回到匯入前
- 照片重建的遊戲畫面（AQ-164～170，PhotoReconstructionUI，AquariumGame 左上角「照片重建」）：照片與缸角（選圖、EXIF 方向旋正與移除、縮到 2048、尺寸、拖曳四角與水位線、同意說明）→ 辨識中（PhotoReconstructionFlow 狀態機、RecognitionClient；服務設定 Data/Reconstruction/ReconstructionService.asset，預設 mock 回傳範例草稿，useMock 關閉後連 serviceUrl，權杖讀環境變數 AQ_RECOGNITION_TOKEN 或 persistentDataPath/Reconstruction/token.txt）→ 清單確認（修訂存成 persistentDataPath/Reconstruction/<photoId>/draft-r<n>.json）→ 位置確認 → 外觀確認 → 預覽與套用（取代目前的魚缸或建立為新的魚缸、還原、相似度評分；評估紀錄 metrics.jsonl）；預覽在目前的缸上原地顯示並暫停存檔（ScenePreviewSession、GameSave.SavingSuspended），取消或失敗完全還原
- `Aquarium/Recognition/Label Evaluation Photo`（AQ-155）— 評估照片的標註視窗：開啟 Services/recognition/eval/photos/ 的照片（不進 git），拖曳前玻璃四角與水位線、在透視校正預覽上拉出邊界框並選 catalogId、數量、圖層與附生，填使用許可與情境標籤，存成照片旁的 <名稱>.label.json（格式見 Services/recognition/eval/README.md）；`Aquarium/Validation/Validate Evaluation Set` 先以合成照片自我檢查，再列出缺少標註或許可、ID 或框不合法的照片並統計情境
- `Aquarium/Game/Clear Saved Game` — 刪除目前使用中的存檔槽的存檔（槽保留），下次 Play 回到起始狀態（示範缸、5000 元、一盞標準燈）；`Aquarium/Game/Clear All Saved Games` 確認後刪除所有存檔槽、索引與損壞備份；Play 中都不可執行
- `Aquarium/Aquascape/Clear Saved Layout` — 刪除造景存檔（persistentDataPath/Aquascape/layout.json），下次 Play 回到示範造景；Play 中不可執行
- `Aquarium/Setup/Setup Stage 4 Atmosphere` — 在目前場景刪除並重建 Stage4_Atmosphere（流場、過濾器出水管、打氣石、氣泡、懸浮微粒、鼠魚翻土揚起的細砂），重套 Atmosphere_* 材質參數
- `Aquarium/Setup/Setup Light Shafts` — 在目前場景刪除並重建 LightShafts（水面上方往下照的 Spot Light 產生噪點光柱），重套 Atmosphere_LightShafts 材質參數
- `Aquarium/Setup/Build Flock Test Scene` — 開啟視窗指定魚數、物種、障礙物後重建場景（固定亂數種子，同設定結果一致）；**輸出路徑與 Build Test Scene 相同，會覆寫 AquariumTest.unity**
- `Aquarium/Setup/Set Underwater Reflection View` — 把 Main Camera 移到水下反射的驗收視角
- `Aquarium/Setup/Setup Fish Motor Test` — 在開啟中的 AquariumTest 加入（或重設）單條測試魚 __FishMotorTest，不存檔
- `Aquarium/Setup/Generate Fish Mesh` — 產生程序化魚體網格：共用的 Art/Meshes/Fish_Basic.asset，以及燈科魚專屬的 Fish_NeonTetra（細長、全長 3.5 cm、有脂鰭與臀鰭）與同名 FishSwim 材質（沿用 Fish_Basic 材質設定、依網格寫入頭尾範圍）；覆寫既有資產並保留 GUID
- `Aquarium/Setup/Build Fish Species` — 產生／覆寫 Data/ 下的物種 FishProfile（燈科魚、孔雀魚、鼠魚、綠蓮燈）的所有欄位；燈科魚使用 Generate Fish Mesh 的 Fish_NeonTetra，綠蓮燈（AQ-144）以 0.8 倍沿用同一個網格（藍綠色帶較寬較長、紅色只在腹部後段下緣、背部暗橄欖色，群游更緊密）、鼠魚在已執行 Import Fish Models 時改用 Fish_Corydoras 網格與材質（FishProfile 的 mesh／material，Build 場景時優先使用）；FishAppearance 含花紋色帶與斑點（燈科魚後半身紅色、鼠魚體側斑點）；鼠魚開啟底棲行為（貼底滑行、翻土、吸附缸壁、偶爾上浮換氣）；個體差異（AQ-146，FishProfile.variation：體長、速度、色相、飽和度、明度、花紋位移與寬度、魚鰭長度的標準差，夾在 ±2.5σ；燈科魚差異小、孔雀魚色彩與尾鰭差異大；新建的 Profile 預設沒有差異）；飼養建議（燈科魚 8 條／中層／40 L、孔雀魚 3 條／上層／30 L／長鰭、鼠魚 5 條／底層／60 L、綠蓮燈 10 條／中層／40 L）；自己調的數值請另存資產
- `Aquarium/Setup/Generate Plant Meshes` — 產生程序化水草網格 Art/Meshes/Plants/（紅蝴蝶 4、苦草 3、牛毛氈 4、莫絲 3 個變體），覆寫既有資產並保留 GUID
- `Aquarium/Setup/Build Plant Species` — 產生／覆寫 Data/Plants/ 下的水草 PlantProfile（規格表 Catalog：紅蝴蝶、苦草、牛毛氈、附生的莫絲、珍珠草）的所有欄位（含生長所需時數、光照與養分需求，以及修剪門檻、修剪後高度與繁殖方式：紅蝴蝶插枝、牛毛氈分株、苦草與莫絲只修剪），並建立共用材質 Art/Materials/Plant_Default.mat；自己調的數值請另存資產
- `Aquarium/Setup/Import Fish Models` — 把 Art/Models/Fish/ 下的 FBX 轉成專案慣例的魚（主軸分析自動校正成頭 +Z、背 +Y，原點在包圍盒中心；推估魚鰭遮罩寫入 UV2.x；鏡像建模造成的反向繞向會自動翻正）：產生 Art/Meshes/Fish_<名稱>.asset、FishSwim 材質（頭尾範圍、同名貼圖）與 FishAppearance（已存在則保留）；重跑結果一致。每個模型可放同名的 <名稱>.fish.json 設定：finSubmeshes（直接標成魚鰭的子網格）、totalLength（全長，公尺）、headAxis／dorsalAxis（主軸分析判斷錯時指定來源座標的頭、背方向）、flipHead／flipDorsal；目前有 Corydoras（青銅鼠魚，由 GLB 以 Blender 轉成 FBX）
- `Aquarium/Setup/Import Guppy Fish` — 以 Import Fish Models 的轉換處理 Art/Models/Guppy.fbx，產生 Guppy_Mesh 與 Guppy 材質、設定貼圖匯入，並把開啟中場景的 Fish_* 改用孔雀魚（不存檔）
- `Aquarium/Validation/`（Validate Atmosphere、Fish Motor、Fish Navigation、Fish Responses、Fish Schooling、Neighbor Grid、Plant Sway、Plant Fish Interaction、Aquascape、Camera Modes、Day Cycle、Fish Skin、Fish Import、Shop、Fish Spawner、Water Quality、Game Save、Graphics Settings、Fish Feeding、Fish Death、Aquarium Rating、Commissions、Fish Inspection、Fish Identity、Plant Growth、Photo Mode、Photo Album、Stocking Advice、Plant Trimming、Audio Settings、Encyclopedia、Content Catalog、Save Slots、Tanks、Pause Menu、Fish Variation、Swim Style、Recognition Catalog、Scene Description、Scene Build、Scene Look、Scene Import、Tank Dimensions、Evaluation Set、Draft Conversion、Reconstruction Flow、Photo Calibration、Inventory Review、Reconstruction Apply）與 `Aquarium/Setup/Validate Fish Flock`（10～200 魚各 60 秒的群游指標）— 停止 Play 後執行的固定步長驗證，結果輸出到 Console，不更動場景與資產
- `Aquarium/Capture Screenshot`（Cmd+Alt+S）— 擷取 Game 視窗，存到 Screenshots/ 並覆寫 latest.png
- `Aquarium/Dev/Frame Limit/`（30 fps、60 fps、不限制）— 限制 Editor Play 模式的幀率，降低主機發熱；預設 60，存在 EditorPrefs（只在本機，不寫入 ProjectSettings），Play 中切換立即生效。量效能前先切到「不限制」（AquariumGame 中由遊戲內設定的幀率上限取代）

- `Aquarium/Dev/Water Quality Preset/`（乾淨、綠水、茶水、混濁；玻璃：乾淨、輕度 0.4、重度 0.8）— AquariumGame 的 Play 中直接設定水質，比較水色；只改執行期數值

量測工具（結果隨機器與負載而異）
- `Aquarium/Validation/Profile Fish Flock (Play Mode)` — Play 中執行，Editor 須在前景；暖機 120 幀後量測 600 幀的 FishSchool 主執行緒時間、Job 等待與 GC，結果輸出到 Console
- `Aquarium/Validation/Profile Aquascape (Play Mode)` — 在 AquariumAquascape 的 Play 中執行：先把執行期場景補到階段 5 滿載配置（300 有莖草、100 苦草、3,000 草皮、100 魚，不存檔），暫時不限幀率，暖機 120 幀後量測 600 幀的幀間隔、各系統主執行緒時間與 GC；驗收看不限幀率幀間隔的 p95（≤ 16.7 ms），鎖 60 fps 的掉幀只做參考（Editor 限幀器抖動大）；超過 1 秒的長幀排除並提示，前後半 p50 上升超過 15% 提示升溫降頻。判斷回退時冷機後量一次，不要連續重跑；須關閉 Frame Debugger 視窗

## 已知技術細節
以下為實作時踩過的坑，對照 Unity 6000.6.3f1 / URP 17.6.0 驗證；升版後請重新確認
- URP 透明材質只需設定 `_Surface` 與 `_Blend`；混合狀態、關鍵字、renderQueue 由 MaterialPostprocessor 在 import 時重算，手寫 `_SrcBlend` 會被覆蓋。因此 `_ALPHAPREMULTIPLY_ON` + `_SrcBlend=One` 是 preserve specular lighting 的正確結果，不是 bug
- 燈光強度單位是 Candela。透明材質的高光不隨 alpha 衰減、多層透明面會累加，所以實際值遠低於直覺：測試場景的水族燈為 3 candela（見 BuildTestScene.cs）
- URP 的 Rectangle Area Light 只支援 Baked，照不亮會動的物件；矩形燈具用 emissive mesh + Spot Light 模擬
- `AssetDatabase.FindAssets` 會連 Packages/ 下套件內建的唯讀資產一起找出來，需以 `path.StartsWith("Assets/")` 過濾
- 專案為 Linear 色彩空間
- Editor 沒有焦點時 Play 模式不推進幀。透過 MCP 在 Play 中量測時可設 `Application.runInBackground = true`，但在 Editor 裡這會直接寫回 ProjectSettings.asset 的 `runInBackground`，量完要用 `PlayerSettings.runInBackground = false` 還原
- 執行期切換 `BurstCompiler.Options.EnableBurstCompilation` 對已經排程過的 Job 無效（仍跑 Burst 版本），不能拿來做 Mono／Burst 的效能對照
- Editor（Metal）中 FrameTimingManager 的 GPU 時間與 ProfilerRecorder 的 GPU recorder 都不可靠（常為 0 或大於幀間隔），以幀間隔判斷；開著 Frame Debugger 視窗會讓每幀多十幾毫秒。比較兩種設定時在同一次 Play 中每 60 幀交替切換量測，避免溫度與前後次差異
- 建置版（AQ-143）：景深等後製若只在執行期加進 Volume，URP 的「剝除未使用的後製」會把 shader 從建置中移除，Player.log 出現「Shader 'Hidden/Universal Render Pipeline/GaussianDepthOfField' is not supported or has been stripped」；已由 Configure URP 關閉該剝除。建置時 URP 會改寫 Assets/SourceFiles/Settings 下的設定資產，Build macOS App 建置後自動還原。建置版的 Player.log 在 ~/Library/Logs/<公司>/<產品>/Player.log
- 魚的個體差異（AQ-146）：FishIndividual 由 FishAgent 的種子（已在存檔中）以 Box–Muller 抽常態分布，不需要新的存檔欄位。體長倍率在 shader 的 DeformVertex 擺動之後才乘上（_Individual2.z），不改 Transform；導航（FishSteeringParams）與游泳（FishMotorParams）以同一倍率縮放，驗證中檢查魚體與底砂、水面距離時要用 FishMotor.BodyLength（實際體長），不是 FishProfile.BodyLength。魚鰭遮罩（UV2.x）是 0.5（鰭根）～1（鰭尖）的漸層，魚鰭延伸只移動鰭尖
- 游泳風格（AQ-153，FishProfile 的 bodyHalfHeight／tailReach／maxPitch／rigidFront，0 = 沿用預設）：導航原本把所有魚當成細長魚（半高 0.32 體長、頭尾距離 0.9、最小水平留白 1.1 體長、俯仰 25°），高身或圓盤形的魚要設定自己的比例，否則留白過大、缸中只剩窄通道而一直煞車與大轉彎；最小水平留白依頭尾距離／0.9 的比例縮放。rigidFront 讓 shader 的擺動與轉彎彎曲從前段末端才開始（圓盤形的魚只擺尾）。新增物種在驗證中檢查魚體距離時，要用 FishProfile 的 BodyHalfHeightBodyLengths／TailReachBodyLengths
- 沿用其他物種的網格（AQ-144）：FishProfile.meshScale 是網格的繪製倍率，乘在 shader 的體長倍率（_Individual2.z）上；bodyLength 是實際體長，導航與游泳只看 bodyLength。Build Fish Species 的擺幅與轉彎彎曲以網格本身的長度（bodyLength ÷ meshScale）換算，因為擺動在網格空間計算
- 照片重建的場景描述（AQ-156，Scripts/Reconstruction/）：AquariumSceneDescription 以自製的 JsonNode 解析（JsonUtility 分不出缺少欄位與 0、也不回報未知欄位），SceneDescriptionJson 讀寫（固定欄位順序與 InvariantCulture 的 float "R" 格式，往返逐位元相同），SceneDescriptionUpgrader 在 JSON 樹上逐版升級，SceneDescriptionValidator 回報三級（錯誤不可套用、警告可套用、資訊）並附欄位路徑；範例在 Data/SceneDescriptions/Examples/（example-complete 與每個只改一處的 invalid-*／warning-*／info-*，期望值寫在 ValidateSceneDescription）。造景變體由 HardscapeVariantIndex(seed, id) 決定，驗證與建構共用
- 場景描述的建構（AQ-157，SceneBuilder.Build）只產生純資料（AquascapeLayout、魚的起始位置、底床參數與警告），不改場景：底床是前後厚度的線性坡（SubstrateHeightfield.ConfigureSlope 指數 1、無起伏，SurfaceHeight 與網格取樣一致）；造景物以 HardscapeObject.Place 相同的規則（底部中心對齊接觸點後沉入 buryFraction）計算矩陣，旋轉後的 XZ 包圍盒先推回缸內（離玻璃 5 mm）再依 id 分離（容許 20% 交疊，id 較大的移動）；附生水草貼在宿主網格上最近的非底面點（宿主網格空間）；sizeScale 以 HardscapeProfile.nominalSizeM（Build Aquascape Assets 寫入）為基準
- 場景描述的燈光與水色（AQ-158，SceneLook）：colorTempK 夾在 4000～10000 K 成為白天燈光的色溫，AquariumDayCycle.SetLampLook 把整條日夜曲線在 mired 空間平移（DayCycleProfile.Evaluate(hour, kelvin, brightness)，預設 (0, 1) 時與原本逐位元相同），intensity01 = 0.75 對應原本的亮度；燈光外觀存在 GameSave 版本 8 的 lampKelvin／lampBrightness（每座魚缸）。mature 起始狀態以水質模型與這座缸的外部條件模擬 30 天（每天 9 時餵食，最後一次餵食包含在狀態中），單寧與濁度固定為照片的值；假設有圓桶過濾器的過濾量（SceneLook.MatureFiltration）。水質模型沒有氨與亞硝酸，穩定指的是養分、藻類、濁度
- 照片重建的匯入（AQ-159）：GameSave 版本 9 加入每座魚缸的底床（素材 catalogId 與高度場坡度，GameSave.SetSubstrate），舊存檔與新魚缸使用起始狀態（場景原本）的底床；GameSave.ApplySynced 是切換魚缸、匯入與還原共用的「原地套用＋同步庫存」。AquascapeLayout.Capture 只列出缸中有水草的物種（PlantField 清空後物種表仍保留，否則同樣的缸存出不同的資料）。編輯模式的驗證中 AquascapeStock 不會自動 OnEnable，要呼叫 Bind()
- 可變缸體尺寸（AQ-160）：Tank 上的 TankDimensions 是缸體尺寸的唯一來源，Build Test Scene 只接上參考（不移動物件），Resize 以相同公式擺放玻璃、矽利康、缸架、底床、水體、水面、SwimBounds、燈具與兩盞燈（燈具高度依缸高比例，45 cm 時正好是 22 cm）；過濾器出水口與打氣石（anchored，各軸比例）、觀賞攝影機（framed，寬高較大的比例等比）與背板（panels）跟著移動；其他系統每次讀 WorldBounds。承載量依容積相對 90×45×45 縮放（WaterQuality.Capacity，原本的缸正好 ×1）。GameSave 版本 10 存每座魚缸的外部尺寸與水位，舊存檔為場景原本的缸。支援外部 30～180 × 20～80 × 20～80 cm
- 照片重建的草稿（AQ-166，SceneDraft／DraftConverter）：草稿的原始推論不覆寫，玩家的修改寫在每個項目的 review（狀態、catalogId、數量、圖層、位置、尺寸、朝向）與 substrateReview／lookReview；轉換依階段 9 文件的位置推定規則（z 範圍：目錄預設圖層的四段，AI layerHint 與玩家選擇的前／中／後三等分）、seed 由 photoId 決定；造景 sizeScale 依框寬但再限制在放得進缸內；水草叢數 = 框面積 × PlantProfile.ClumpsPerSquareMeter（0 時由 minSpacing 推算）
- 執行期另建的 UIDocument 若與其他面板共用同一個 PanelSettings，根元素不會自動撐滿畫面，要設成 absolute 並四邊為 0；`Aquarium/Capture Screenshot` 只渲染攝影機、不含 UI，要截 UI 時在 Play 中用 ScreenCapture.CaptureScreenshot
- 程序化焦散逐像素計算是 3 色 × 2 層 × 9 格 Voronoi，很貴；表面焦散改由 WaterGlobalsPass 每幀烘焙成可平鋪的 RG 貼圖（CausticsBake.shader），`AquaCausticsModulation` 只取樣貼圖。光柱與體積光仍直接呼叫 `AquaCausticsPattern`（參數不同）

## 專案管理（Linear）
- 使用 Linear 管理所有工作，團隊為「Aquarium」（代號 AQ），專案為「擬真水族箱模擬器」
- 開發階段 0–8 對應 Linear 專案的 Milestones
- 開始新階段時，先把階段內容拆解成多個 issue（每個 issue 可在一次對話內完成），列出清單給我確認後再建立
- 每個 issue 要寫清楚：目標、實作重點、驗收方式（要按哪個選單、預期看到什麼）
- 標籤：視覺、魚類、水體、水草造景、系統、工具、Bug
- 開始處理 issue 時，狀態改為 In Progress
- 完成後在 issue 留言：修改了哪些檔案、如何驗證、已知限制，然後狀態改為 In Review
- 不要自行把 issue 標為 Done；畫面效果由我確認後再關閉
- 開發中發現與目前 issue 無關的問題或改進點，不要順手修改，另外建立 issue 放進 Backlog
- 不要刪除任何 issue

## Git
- remote 為 origin（GitHub），直接在 main 上開發
- 每個 issue 改為 In Review 時，自行 commit 該 issue 的變更並 push 到 origin/main
- commit 訊息開頭加上 issue 編號，例如「AQ-12 新增焦散 shader」；多個 issue 改到同一批檔案、無法拆開時一起列出，例如「AQ-24 AQ-25 …」
- 只 add 與該 issue 相關的檔案；.claude/、AGENTS.md 等個人檔案不要加入
- commit 前先看 git status；有預期外的變更（例如執行期設定被寫回 ProjectSettings）要先查清楚，不要一起 commit
- 不改寫已 push 的歷史：不 force push，不對已 push 的 commit 做 rebase 或 amend

## 工作方式
- 一次只做一個小步驟，動手前先簡短說明計畫
- 完成後告訴我：要按哪個選單、預期會看到什麼
- 效能目標：M3 等級晶片 60 fps（階段 5 滿載配置以 Profile Aquascape 量測）
- 用繁體中文回覆，程式註解也用繁體中文
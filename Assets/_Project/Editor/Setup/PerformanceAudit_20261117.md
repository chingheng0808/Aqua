# MyAqua 全專案效能稽核 — 2026-11-17

## 結論與範圍

有優化空間。現有魚群已具 Burst/Jobs、NativeArray 重用、鄰居網格，水草已批次繪製；不建議先重寫整個動畫或導航。
本輪使用 superpowers:systematic-debugging、dispatching-parallel-agents、verification-before-completion，分開審查魚群/模擬、渲染/資產與 UI/存檔/重建系統，再用 Unity 實測核對。
只新增本報告與 Screenshots 中的量測證據，沒有實作優化、儲存壓力測試場景或變更玩家存檔。所有待改進項目仍是建議，未同步建立 Linear issues。

先修正量測可信度，再處理逐幀 GC、魚的合批與高密度模型；渲染特效與大型內容流程需另做對照量測。

## 實測條件與結果

- Apple M3 / 16 GB RAM，Metal；Unity 6000.6.3f1 Editor、High、Game View 1690×920、vSync=0。不是 M1，也不是獨立 App。
- 場景：SharedFishAquariumPreview，GameSave 已停用。原始為 6 正三角燈＋6 孔雀魚、1002 株草、6 件造景。
- 使用既有 ProfileAquascape：每次暖機 120 幀，取不限幀率 600 幀；另暖機 60 幀、鎖 60 FPS 取 600 幀。
- 發現遊戲設定會覆寫 targetFrameRate，捨棄第一次受干擾的量測；以下兩次量測都暫時解除 PlayerGraphicsSettings 的幀率所有權，不改 PlayerPrefs 或畫質，完成後還原。
- 滿載僅在 Play 暫時補植株及複製魚，停止 Play 後全部移除。3419 株而非3400，是既有其他草種也保留。

| 指標 | 基準：12 魚／1002 草 | 壓力：100 魚／3419 草 |
| --- | ---: | ---: |
| 不限幀率 P50 | 4.10 ms | 13.56 ms |
| 不限幀率 P95 | 13.16 ms | 21.80 ms |
| 不限幀率 P99 | 13.79 ms | 28.98 ms |
| 不限幀率平均 | 6.55 ms | 14.09 ms |
| FishSchool Update＋LateUpdate 平均 | 0.106 ms | 0.849 ms |
| PlantField Submit 平均 | 0.018 ms | 0.052 ms |
| WaterFlow Rebuild＋Upload 平均 | 0.041 ms | 0.253 ms |
| FrameTiming Render 執行緒平均（Editor參考） | 1.48 ms | 8.62 ms |
| Editor 全幀 GC counter 平均 | 9861.1 B | 10013.9 B |

60 FPS 每幀預算為16.67 ms。壓力組的P95超出預算，顯示有優化需求；不能把平均71 FPS當成穩定60 FPS。
兩組同時改變魚與草的數量，不能由此單獨歸因於魚動畫、水草或GPU。此為各一次量測，壓力組後半P50較前半慢12%；溫度、Editor與螢幕等待仍可能干擾，沒有宣稱統計顯著回退。
FrameTiming GPU 回傳值及 Main Thread marker 在 Metal Editor 可能混入等待，不以它們斷言GPU瓶頸。Editor GC 包含編輯器、MCP與工具，不能全算成遊戲GC。

原始證據：

- [基準原始輸出](/Users/chingheng/Desktop/MyAqua/Screenshots/PerformanceAudit_20261117/baseline.txt)
- [滿載原始輸出](/Users/chingheng/Desktop/MyAqua/Screenshots/PerformanceAudit_20261117/full_load.txt)
- [滿載截圖](/Users/chingheng/Desktop/MyAqua/Screenshots/PerformanceAudit_20261117/full_load.png)
- [GC 正控制](/Users/chingheng/Desktop/MyAqua/Screenshots/PerformanceAudit_20261117/gc_counter_control.txt)
- [GC.Alloc 事件驗證](/Users/chingheng/Desktop/MyAqua/Screenshots/PerformanceAudit_20261117/gc_alloc_events.txt)

## 優先處理清單

### 1. 先修效能驗收工具：幀率控制衝突與失效的零GC判斷（已重現）

[PlayerGraphicsSettings.cs:148](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Settings/PlayerGraphicsSettings.cs:148) 每幀把 Application.targetFrameRate 改回玩家上限；[ProfileAquascape.cs:105](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Editor/Setup/ProfileAquascape.cs:105) 只設定一次 -1。現場 Begin(false) 後 target 確實回到60，儘管工具將該段標作「不限幀率」。建議提供可還原的 profiling override，而非讓兩者互搶。

另外本機 `GC.GetAllocatedBytesForCurrentThread()` 正控制：保留100個1024-byte陣列，至少102400 bytes payload，delta仍為0。這不能證明零配置；原因尚未定位，不能擴大推論所有Unity環境都不支援此API。API本意是累積目前執行緒配置量，見 [Microsoft API 文件](https://learn.microsoft.com/en-us/dotnet/api/system.gc.getallocatedbytesforcurrentthread)。

受影響的判斷包含 [FishSchool.cs:530](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Fish/FishSchool.cs:530)、[PlantField.cs:500](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Plants/PlantField.cs:500) 與 [ValidateFishAnimation.cs:62](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Editor/Setup/ValidateFishAnimation.cs:62)。既有「自身GC=0」在本環境未通過計數器正控制，應標為無法驗證，不能當作零GC驗收。

使用 ProfilerRecorder 的 GC.Alloc 事件正控制則捕捉101個事件（外層陣列＋100個內層陣列），可用於檢查是否配置；事件marker在本次回報的unit是TimeNanoseconds，不能把Value當bytes。建議新增每次量測前的正／負控制，並以支援的Profiler記錄驗收。

### 2. 兩個逐幀小額GC來源（事件數已量測）

- [PlantFishPush.cs:105](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Plants/PlantFishPush.cs:105)：`SetInts(id,x,y,z,0)` 建立 params int[]。暖機後100次 Step(0,0) 捕捉100個 GC.Alloc 事件。建議重用四元素陣列，並只在解析度改變時更新靜態網格參數。
- [WaterQuality.cs:275](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Simulation/WaterQuality.cs:275) 與281：IReadOnlyList<T> 的 foreach 產生介面列舉器。暖機後100次 GatherInputs 捕捉200個 GC.Alloc 事件。改為索引迴圈可避免此種列舉配置。
- 以上在暫停中的100魚/6造景場景測量，使用CollectOnlyOnCurrentThread，沒有把MCP整幀GC算入。只報事件數，未宣稱精確bytes或FPS收益。
- ProfileAquascape 的 ownGc 僅加總 FishSchool＋PlantField（[201行](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Editor/Setup/ProfileAquascape.cs:201)），即使計數器可用也未涵蓋這兩個系統。

這些配置值得清除，但目前不足以判定為滿載P95的主要來源。

### 3. 魚的合批契約不完整（靜態高信心候選，合批尚未證實）

[FishMotor.cs:255](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Fish/FishMotor.cs:255) 將 _Individual、_Individual2、_FinRootZ、_RigidFront 寫入逐魚MPB，417行每幀寫_Health；但 [FishSwim.shader:124](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Shaders/FishSwim.shader:124) 仍把它們放在UnityPerMaterial，instancing buffer只包含部分泳姿。
材質enableInstancing為true不足以保證這些draw會合批。建議把逐魚資料完整改為instanced properties或buffer，物種共通資料維持共享；保留每條魚的外觀與動畫差異。
本次Frame Debugger工具回傳0 events，Render stats也回傳0 draw calls，故無法可靠判定batch break reason。應在可用的Frame Debugger或Player capture核對instance count，做前後比較，不先承諾節省多少draw或毫秒。

### 4. 鼠魚高密度網格缺少距離LOD（靜態確定，收益待測）

[Fish_Corydoras.asset:14](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Art/Meshes/Fish_Corydoras.asset:14)：24592頂點、45920三角形；NeonTetra約298頂點、507三角形。正式Showcase/Game生成器加入5隻鼠魚，但單一MeshRenderer沒有距離LOD。
[FishFinFeature.cs:67](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Rendering/FishFinFeature.cs:67) 的魚鰭/深度pass仍提交網格，fragment裁切無法省掉已執行的整份頂點變形，陰影也有成本。
建議依螢幕佔比提供中遠距簡化網格，近拍保留原網格與UV2鰭遮罩。注意本次基準/壓力場景只有孔雀魚與正三角燈，沒有鼠魚；不能把本輪P95歸因於鼠魚。

### 5. 水質低頻積分卻每幀重收集（靜態確定，絕對成本小）

[WaterQuality.cs:142](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Simulation/WaterQuality.cs:142) 在累積步長判斷之前執行GatherInputs及CollectFish，重掃魚、元件、造景與死魚。
預設0.25遊戲小時步長、時間倍率60時，60FPS約900幀才積分一次，收集卻每幀執行。
本次100魚場景GatherInputs暖機後1000次約18.0ms（單次約0.018ms），只涵蓋該方法，不含CollectFish；可見它有多餘成本，但不是已證明的主要瓶頸。
建議在真正積分時收集，或透過魚/造景變更維護快取；須保留健康元件建立、死魚停留時間與評分讀取語意。

### 6. 障礙資料每幀重烘，遠處障礙仍多點精確測試（待比較）

[FishSchool.cs:658](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Fish/FishSchool.cs:658) 每幀BakeObstacles，865–880行逐群組重排，約O(B×G)。[SwimObstacle.cs:32](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Tank/SwimObstacle.cs:32) 的owner fallback反覆GetComponentInParent，正式造景建立時沒有設定明確群組。
[FishSteering.cs:1002](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Fish/FishSteering.cs:1002) 對每魚、每盒先算一次Distance，再做五次前向Distance，缺少保守的遠距排除。SpiderWood每件含12盒；若4石＋2木共28盒、100魚，單此路徑推算約16800次Distance/幀（不是實測呼叫計數）。
建議快取靜態owner/群組/世界盒資料，以dirty更新；用保守群組bounds做broadphase，再保留精確避障。Burst/Jobs已存在，不能把這些迴圈直接等同卡頓；本次整個FishSchool主執行緒平均0.849ms，是仍可優化但尚未分解的範圍。

### 7. 渲染特效與水草剔除（有條件候選，GPU成本未分解）

- [UnderwaterVolumetric.shader:90](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Shaders/UnderwaterVolumetric.shader:90)：每個raymarch step計算兩層3×3 Voronoi焦散；High設定8steps時每有效低解析度像素最多144格評估。已採1/4寬高，不是全解析度raymarch。建議針對體積光獨立參數預烘圖案；不能直接套用不同時間/銳利度的既有底砂焦散貼圖。Upsample另有全解析度4×4取樣，也應量測。
- [PlantField.cs:552](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Plants/PlantField.cs:552)：批次只依物種/變體；603行把同批所有植株合成一個bounds。近拍只看到部分植株時仍可能提交整批。建議測試空間分塊，平衡額外draw與節省的vertices；維持陰影視錐及既有草皮距離淡出。
- [TankGlass.shader:156](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Shaders/TankGlass.shader:156)、[WaterSurface.shader:276](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Shaders/WaterSurface.shader:276)：清晰預設折射強度0仍計算部分重建/投影。可加零折射快捷路徑；Metal可能已省掉部分工作，收益待GPU工具驗證。保留Fresnel、全反射、吸收及必要背景取樣，不直接移除Opaque Texture。

### 8. 內容增長後的操作尖峰（非每幀，未做大型資料實測）

| 流程與位置 | 現有節流與成本 | 建議 |
| --- | --- | --- |
| [GameSave.cs:592](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Shop/GameSave.cs:592)、686、827 | 變更後1秒合併、60秒定期存檔；同步Capture、對非當前魚缸JSON深拷貝、整份序列化及寫檔 | 分段計時；快取未改魚缸快照；安全地把純資料編碼/寫入與Unity主執行緒分離 |
| [PhotoAlbumUI.cs:110](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Shop/PhotoAlbumUI.cs:110)、128、145 | 開啟/變更才全量Rebuild，但每次銷毀快取、解碼所有縮圖及建立UI；缺縮圖會讀全圖 | 分頁/可見區懶載入、縮圖快取、增量UI |
| [PhotoReconstructionUI.Review.cs:256](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Reconstruction/UI/PhotoReconstructionUI.Review.cs:256)、[ScenePreviewSession.cs:36](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Reconstruction/ScenePreviewSession.cs:36) | 已0.3秒debounce；僅改外觀也經完整Apply，重新生成魚與造景 | 外觀直接更新，結構變更才完整重建，位置採差異更新 |
| [PhotoMode.cs:367](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Viewing/PhotoMode.cs:367)、371、393 | 每次拍照一次；同步GPU讀回、PNG編碼/寫入、逐像素縮圖、JPG編碼/寫入 | 量測4K尖峰，分離讀回/縮圖/壓縮/寫入 |
| [WallpaperController.cs:147](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Wallpaper/WallpaperController.cs:147)、[WallpaperSceneExport.cs:55](/Users/chingheng/Desktop/MyAqua/Assets/_Project/Scripts/Wallpaper/WallpaperSceneExport.cs:55)、97、203 | 僅桌布啟用且變更後0.3秒合併；重做網格/圖集/JSON，兩次1080p Render/ReadPixels/PNG | 跨匯出快取，靜態背景與動態小資料分離 |

## 不建議現在重做的項目

- 魚群已有Burst Job依賴鏈、Persistent NativeArray、Profile版本快取；鄰居網格有128魚門檻、4096格上限與最近鄰提前停止。
- 水草buffer/覆蓋格只在dirty時重建；成長有量化更新。不是每株一個GameObject逐幀動畫。
- ReflectionProbe是OnAwake/128/IndividualFaces，非每幀六面重畫。
- 一般水下焦散已每幀一次共用512貼圖；藻模糊、色散、玻璃邊緣額外取樣預設已關閉。
- SSAO、陰影、體積光已有畫質分級；可作A/B量測項，不必先關掉所有擬真效果。
- 相機、圖鑑、維護/魚資訊UI已有節流或快取；照片辨識請求已非同步。
- 魚CPU可讀網格供FinRootZ和桌布匯出使用；不應未預烘metadata就全部關閉read/write。

## 下一輪建議驗收順序

1. 修正profiling override及GC正控制，建立獨立Player、M1/目標解析度的可重複基準。
2. 清除已證實的兩個逐幀配置；驗收GC.Alloc事件消失且行為不變，不預先承諾幀率收益。
3. 核對並修正魚的instancing契約；配合鼠魚LOD，保持近拍品質，量測draw/vertex/RenderThread。
4. 對體積光、空間水草批次、避障broadphase分別做單變因比較；先看收益再擴大改造。
5. 使用100+照片、多魚缸與4K拍照資料，量測使用者操作的P95/最差延遲，再決定非同步與快取策略。

## 限制與還原

本輪沒有獨立Player、M1、4K或大型相簿資料；所有候選不代表所有情境都會成為瓶頸。
Frame Debugger/Render stats工具在本次取不到有效事件/draw資料；沒有填入猜測的draw數。
高負載及單幀集中Compute微測試之後Console出現Graphics Ring Buffer警告，未能單獨定位觸發來源；不能直接歸因正式遊戲或據此調高啟動參數。該微測試在基準/壓力兩次幀率量測完成後才進行。
測試後關閉Frame Debugger、解除暫停、還原幀率所有權，停止滿載Play以移除臨時物件，回到原SharedFishAnimationPreview；沒有儲存壓力物件或修改玩家設定。

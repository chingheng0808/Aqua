# 桌面動態背景架構與階段

## 現況與選擇

主程式為 Unity 6000.6.3f1／URP 17.6.0、Metal、Linear、Forward+。魚群使用 FishSchool／FishMotor 與 Burst Jobs、FishDeform.hlsl；水草使用 GraphicsBuffer instancing 與頂點搖擺；WaterParticleBatch 批次管理粒子。AquariumSoundscape 管理環境循環與事件音效；GameSave 的 v10 資料包含多魚缸，沿用既有原子寫入機制。

目前渲染元件可重用資料與資產，但場景生命週期、TankTapInput、InputActions、UI、選取與 Physics 命中有耦合。直接啟動第二個完整 Unity Player，會載入不需要的引擎、互動和模擬，不容易符合 CPU 3%、GPU 5% 目標。

已接受方案：保留 Unity 主程式，另建 macOS 13+ Swift／AppKit／Metal helper；透過匯出的魚缸視覺快照及資產呈現視覺等效場景。背景不載入 Unity、不改存檔、不執行餵食、佈置、完整碰撞或 UI。主程式既有 macOS 最低版本不在此階段改動。Windows 是後續平台。

## 階段與檔案邊界

| Issue | 交付 | 主要位置 |
| --- | --- | --- |
| AQ-177 | 靜態桌面視窗、穿透、不聚焦、單一實例、安全退出、點擊可行性探針 | `Native/macOS/MyAquaWallpaper` |
| AQ-178 | Unity 快照／資產匯出，Metal 魚、水草、粒子與水光，早期效能關卡 | `Assets/_Project/Editor`、`Native/macOS` |
| AQ-179 | 事件驅動 IPC、主程式設定、序列化與重連 | `Assets/_Project/Scripts`、原生 core |
| AQ-180 | AVAudioEngine、解碼快取、低音量無縫循環 | 原生音訊模組 |
| AQ-181 | 正式桌面單擊分類、隱私設定、漣漪／敲擊音／魚受驚、池化與連點遞減 | 原生輸入及 renderer |
| AQ-182 | FPS 上限、畫質、自動暫停、降頻與完整單元測試 | 原生排程與狀態機 |
| AQ-183 | 多螢幕與例外強化、系統選單、SMAppService、長跑與效能報告 | 原生 host、發佈與文件 |

主螢幕／全部／UUID 選擇、螢幕變動重建、正式設定、每屏節能與選單列控制已接入；多屏實機驗收及登入啟動註冊尚未通過。各階段實際狀態見 [進度](Progress.md)。

## 階段 2 的視覺資料

`Scripts/Wallpaper/WallpaperSceneExport.cs` 匯出 `scene.json`、`atlas.png`、`background.png`、`reference.png`。JSON v1 包含相機 viewProjection（column-major，Unity CPU projection）、缸內邊界、共用網格及實例矩陣／顏色／atlas rect／動畫參數。每頂點 16 個 float：位置與草高、法線、UV 與遮罩、色彩；原生將 OpenGL clip Z 轉成 Metal 0～1，貼圖原點採 top-left。快照上限 32 MB、500,000 共用頂點、8,192 實例，超限或非有限值拒絕載入。

匯出器暫時關閉魚 renderer 與 PlantField，擷取靜態缸景，再還原並擷取完整參考圖；`finally` 還原相機、元件及 RenderTexture，正常匯出不儲存場景。原生以靜態不透明網格建立一次深度快取；每幀先還原背景色與深度，再批次繪製魚、水草、instanced 泡泡。沒有完整水體折射、動態陰影、植物間碰撞或 Unity 遊戲模擬。

`AquariumRenderer` 使用可取消 Dispatch timer，MTKView 的內建自動動畫關閉，最多兩幀在 GPU 中，不等待 GPU 的忙迴圈。離屏 PNG 僅用於驗證，正常動畫不回讀 GPU。關屏／睡眠／切換使用者時取消排程；遮擋與節能策略見 [Energy](Energy.md)。初步 CPU 尚未達標，性能門檻仍開放，不能視為已通過。

## 已實作的平台層

`DesktopWindow` 使用 borderless NSWindow，拒絕 key/main focus、`ignoresMouseEvents = true`，層級介於 desktopWindow 與 desktopIconWindow；NSApplication accessory 與 bundle 的 LSUIElement 隱藏 Dock／Cmd+Tab。靜態畫面由 AppKit 按需繪製，沒有動畫 timer 或 busy loop。跨 Spaces 的 collectionBehavior 仍須各系統版本實測。

`WallpaperCore` 將 Quartz 全域左上座標轉為螢幕本地 point，事件為 `{ screenId, x, y, timestamp }`；渲染時才乘該螢幕 backing scale，timestamp 為單調開機秒數，不是 Unix 日期。螢幕 ID 為 CoreGraphics 顯示器 UUID。

`SingleInstanceLock` 以 `flock` 保護主狀態目錄，拒絕鎖檔符號連結；正常退出解除監聽、通知、一次性 timer、signal source、狀態列與所有視窗。SIGKILL 時由系統回收程序視窗與鎖，原始桌布從未被替換。此階段沒有程序重啟看門狗。

## 已實作的 IPC 契約

使用使用者私有目錄內 Unix domain socket，限制本機同一使用者；UInt32 big-endian 長度前綴、JSON 上限 65,536 bytes，包含 version、type、session、revision、settings、snapshot。初次／重連傳完整最新狀態，之後僅在 Unity 狀態變更時傳送；ACK 與 revision 排除過期更新。禁止輪詢存檔、傳送逐幀魚座標與背景回寫遊戲狀態。完整欄位與錯誤回覆見 [IPC v1](IPC.md)，常駐與故障策略見 [生命週期](Lifecycle.md)。

背景以低頻更新魚行為、每幀插值，Metal instancing、texture atlas、物件池、靜態背景快取。FPS 預設 30，可選 15／24／30／60；不得僅依 preferredFramesPerSecond 的硬體取整行為，需有可取消的排程器。暫停時停止排程、音訊串流與輸入監聽。

## 限制與風險

- 原生 renderer 不能直接執行 URP shader／MonoBehaviour；須轉換素材與視覺邏輯，階段 2 需先比對觀感與效能。
- 完全遮擋與全螢幕偵測在透明視窗、Spaces、Stage Manager 下沒有單一可靠訊號；採每屏可見區域／視窗資訊保守判定並提供設定，需實機驗證。
- 空白 Finder 桌面命中依賴 AX 權限與各版 Finder 的語意樹；無權限／無法辨識時關閉敲擊，背景照常運作。不能以全域左鍵事件本身當成桌面點擊。
- 經使用者確認後，正式功能加入 dragged 取消旗標及延遲單擊確認，不讀拖曳座標；實際 Finder AX 命中仍須實機驗收。見 [Tap](Tap.md)。
- 60 FPS、多屏及高 DPI 不保證與 1080p 單屏 30 FPS 有相同功耗；需要各自報告。
- 未取得實機數據前，不保證硬性效能目標；8 小時驗收必須真正執行。
- Windows 應新增對應 host、DesktopClickSource、音訊及平台生命週期實作，保持事件座標與快照／IPC 契約；本輪不加入 Windows hook。

## Apple 參考

- [被動全域事件觀察](https://developer.apple.com/documentation/appkit/nsevent/addglobalmonitorforevents(matching:handler:))
- [AX 座標命中](https://developer.apple.com/documentation/applicationservices/1462077-axuielementcopyelementatposition)
- [視窗輸入穿透](https://developer.apple.com/documentation/appkit/nswindow/ignoresmouseevents)
- [SMAppService](https://developer.apple.com/documentation/servicemanagement/smappservice)

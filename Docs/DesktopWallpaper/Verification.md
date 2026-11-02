# 桌面背景驗證紀錄

## 2026-11-01：AQ-178 原生渲染初測

Unity MCP 已連線，`AquariumGame.unity` 匯出成功：26 個共用網格、1,045 實例（19 魚、1,002 草、24 靜態深度物件），JSON 約 10.5 MB。Unity 無 Wallpaper 相關編譯錯誤，匯出前後場景 `isDirty=false`。既有 Console 有未知呼叫堆疊的 leak 訊息，不能據此宣稱整個 Unity Console 無錯誤。

原生 Metal 離屏 0／5 秒 PNG 已檢視：缸景與造景相符，魚／水草可見且有動畫；原生照明與水草彎曲採便宜實作，未與 URP 逐像素等同。共用貼圖集、16 個動態網格批次、靜態色與深度快取，沒有 Unity 引擎或一般互動邏輯。Release 建置成功，Swift 共 8 個 XCTest 通過；另提供實際 GPU self-test。

本機 Apple M3、macOS 26、1080p 基準／30 FPS，每組暖機 **5 秒、取樣 20 秒**，屬早期調查；不是正式 120 秒暖機／600 秒取樣，也不是 8 小時。CPU 使用 `proc_pid_rusage` 的 user+system Mach ticks 差值，以 `mach_timebase_info` 轉秒，再除真實時間；已用 Python `getrusage` 忙碌迴圈交叉確認 125/3 時間換算，100% 為一核心。

| 畫質 | 平均 CPU | helper 最大 footprint | GPU 指令時間／幀 | CPU ≤3% |
| --- | --- | --- | --- | --- |
| 低 | 4.04% | 137.4 MB | 0.74 ms | 未達 |
| 中 | 4.02% | 156.6 MB | 1.54 ms | 未達 |
| 高 | 4.09% | 178.8 MB | 2.19 ms | 未達 |
| 自動（本次基準固定為中） | 4.11% | 156.2 MB | 1.16 ms | 未達 |

各組約 811 幀、failedFrames=0；footprint 取樣期間變化約 -0.02～+0.62 MB，短時間數據不足以判定無洩漏。GPU 數值來自 `gpuEndTime-gpuStartTime`，**不是裝置利用率**；Unity／其他桌面 app 仍開著，不以整機 GPU 數字當此 helper 負載。記憶體為 helper 絕對 physical footprint，尚未包含 WindowServer 增量；不能視為完整 ≤300 MB 驗收。

原始數據：[2026-11-01-stage2.json](Measurements/2026-11-01-stage2.json)。CPU 優化與正式量測保留於 AQ-182；GPU ≤5%、30 秒連點、8 小時皆未驗收。場景程式可進行後續 IPC 整合，但效能門檻仍未通過，不能關閉相關驗收。

## 2026-11-01：AQ-177 靜態平台層

環境：本機 Apple Silicon、Swift 6.2.1、單螢幕 1470×956 point、Retina 2×。此紀錄不是 1080p 動態水族箱的效能驗收。

- `swift test`：6 個 XCTest 通過，包含不同 Retina 倍率／負座標／上方螢幕轉換、邊界、長按／拖曳終點／多重點擊、取消、鎖重複取得與釋放、符號連結拒絕。
- Release `.app` 建置成功，本機 ad-hoc 簽章；整合腳本會再次驗證簽章。
- `--self-test --screens all`：1 個視窗、accessory policy、點擊診斷關閉；不可聚焦、borderless、滑鼠穿透、視窗層級檢查通過。
- 重複啟動不新增實例；SIGTERM 後可重啟；SIGKILL 後鎖可重新取得。自我檢查為屬性與程序生命週期測試，不替代桌面視覺驗收。
- 沒有自動授予輔助使用權限，未實測 AX 空白／圖示點擊分類。
- UI 工具未獲此新程式的操作授權；以下桌面外觀與操作項目保留人工驗收，不繞過工具限制。

## 階段 1 手動清單

每次記錄 macOS 版本、機型、螢幕排列／倍率與結果。以下尚未人工通過。

- [ ] 啟動後圖示在靜態畫面之上；Dock／Cmd+Tab 無 helper；主 app 和其他視窗焦點不被搶走。
- [ ] 左鍵空白、圖示雙擊、右鍵桌面選單、拖曳框選／圖示移動、Dock 操作與原桌面相同。
- [ ] 主螢幕、全部、UUID 選擇正確；左右／上下排列與不同倍率無缺邊／座標偏移。
- [ ] 改解析度／縮放、插拔螢幕，視窗重建且不遺留舊視窗；指定螢幕拔除時安全等待。
- [ ] 切換 Spaces、Stage Manager、全螢幕 app，背景不浮到一般視窗前。
- [ ] 選單結束後原桌布恢復、選單列消失、無殘留視窗；再次啟動成功。
- [ ] 由使用者啟用診斷並授予 AX：空白桌面才增加計數；圖示、Widgets、Dock、其他 app／Finder 視窗不增加。
- [ ] 未授權／撤銷 AX 時不觸發、不阻礙滑鼠；關閉診斷後無事件回呼。
- [ ] 啟用診斷後睡眠／螢幕休眠／切換使用者，監聽停止；所有暫停原因解除後才恢復。

## 後續完整功能驗收（AQ-178～183）

- [ ] 主 app 操作透過狀態變更事件同步；背景不修改存檔；重連及版本不符安全處理。
- [ ] 低／中／高／自動畫質、15／24／30／60 上限正確；無 busy loop。
- [ ] 全螢幕遊戲、完全遮擋、鎖定、關閉螢幕、睡眠會暫停；暫停時沒有 render timer／音訊串流／點擊監聽。
- [ ] 電池／省電及閒置降到 15 FPS，恢復後回到使用者設定。
- [ ] 環境音無接縫且僅解碼一次；低預設音量、靜音、多屏無重複播放。
- [ ] 空白單擊有漣漪、少量泡泡、隨機玻璃音／微調音高、附近魚受驚 1～2 秒恢復。
- [ ] 圖示、拖曳（含回原點）、雙擊、右鍵與其他視窗不誤觸；連點冷卻／遞減生效、不永久升 FPS。
- [ ] 主視窗關閉仍可從選單列開啟／暫停／繼續／退出；開機啟動預設關閉且可取消。
- [ ] 多屏、DPI 變更、使用者切換、睡眠喚醒、renderer 故障與程序崩潰後無黑桌面或殘留視窗／hook。
- [ ] 真正完成 8 小時長跑、快速點擊 30 秒、所有畫質效能量測。

## 效能量測方法與尚未取得的數據

固定 1080p、單螢幕、中階內顯筆電、30 FPS，紀錄硬體、OS、電源、場景魚／粒子數、解析度比例、暖機時間。主 app 關閉、helper 常駐；另測主 app 開啟。先量一般桌面基線，再分別量低／中／高／自動，每組暖機 2 分鐘、量測至少 10 分鐘。使用 Instruments Time Profiler／Metal System Trace／VM Tracker，並以 Activity Monitor 記錄程序 CPU、GPU 與記憶體；CPU 100% 定義為一個核心，GPU 百分比需明記工具與分母，不以 GPU frame duration 冒充利用率。

記憶體報告 resident 與 physical footprint，硬性增量以同一測試流程前後的總 footprint 差值評估，包含所有新增 helper／agent。8 小時記錄每分鐘 footprint、allocation 趨勢與 pause/resume 次數；使用 Allocations／Leaks 檢查持續成長。快速點擊 30 秒另量平均與峰值 CPU，確認 ≤5.25%（更新後 3.5% 目標的 1.5 倍）；需實際事件路徑與池化效果，不只呼叫空函式。

| 畫質 | 平均 CPU ≤3.5% | GPU ≤5% | 記憶體增量 ≤300 MB | 8 小時 | 30 秒連點 CPU ≤5.25% |
| --- | --- | --- | --- | --- | --- |
| 低 | 未量測 | 未量測 | 未量測 | 未執行 | 未執行 |
| 中 | 未量測 | 未量測 | 未量測 | 未執行 | 未執行 |
| 高 | 未量測 | 未量測 | 未量測 | 未執行 | 未執行 |
| 自動 | 未量測 | 未量測 | 未量測 | 未執行 | 未執行 |

階段 1 的靜態畫面沒有魚、音訊與定期渲染，不能拿靜態程序的瞬時 `ps` 數字填入上表。AQ-178 的早期量測若不達標，先降低解析度／粒子／光影成本，再決定後續整合。

## 2026-11-01：生命週期與量測有效性

後續累計 24 個 Swift XCTest 通過；Release／codesign、平台層單例／SIGTERM／SIGKILL 後重啟，以及 Unity 實際 C#→Swift ACK、正常退出與 SIGKILL 結束通知通過。敲擊 shader 再次離屏編譯與輸出成功，合成漣漪 PNG 已檢視。詳細的登入啟動限制與人工步驟見 [Lifecycle](Lifecycle.md)。

移除本次新增程式使用的 obsolete 搜尋 API 後，完整 macOS Player 建置為 0 errors、1 warning（既有 Pipeline RuntimePipelineConfig 未設定）。最後僅更新內嵌 helper 的增量建置為 0 errors、2 warnings，另包含 Editor 未編譯程式變更提醒；已用 SHA-256 確認 kernel 程序提示修正確實內嵌，codesign 與實際 Player 場景的 Metal 載入通過，不以建置成功取代內容檢查。

CLI 一次匯出曾在 40 秒逾時；專案 runInBackground=false，使無焦點的驗證 coroutine 無法正常完成。只在明確的 `--wallpaper-validate` 模式設定 Application.runInBackground=true 後，Player 已成功匯出場景並正常退出，不改一般玩家模式。

Player 啟動既有遺失腳本／系統中文字型找不到警告另建 AQ-184（Backlog），未把它們誤判為此次逾時的已證實根因，也沒有修改無關場景／字型資產。

目前實機螢幕鎖定／關閉，renderer 正確為零幀且不播放音訊。量測腳本把此情況標為 `validMeasurement=false`；2026-11-01 的 display-link 實驗與 trace 格式短測均不得當作 CPU 達標。macOS 14 display-link 與 unretained command path 保持預設關閉，待解鎖後驗證。

`profile-renderer.py` 現在每分鐘另外寫入各畫質 JSONL（elapsedSeconds、CPU、resident、footprint），中斷時仍保留已 flush 的原始樣本；只有結束報告才檢查動畫幀與暫停有效性。固定場景 8 小時追蹤命令見 Lifecycle，尚未執行；原始樣本不等於無洩漏判定，也不包含 WindowServer 增量、正式全域點擊與音訊交接。

## 2026-11-02：正式敲擊與靜態計算快取

使用者允許額外的 dragged 取消旗標後，正式來源已接上效果、首次同意 v2 與一鍵關閉。27 個 Swift XCTest 通過；`verify-tap-privacy.py` 在隔離且手動暫停的 helper 中驗證舊同意拒絕、新設定往返、無隱式權限要求、重送、停用、無 hook／敲擊音，以及等待首次設定逾時退出與 socket 清理。Unity 的 C# v2 設定驗證／實際 Swift ACK／退出通知通過。macOS Player 建置 0 errors、1 個既有 Pipeline 警告；敲擊音離線 DSP 為 4 buffers／2 players，peak 約 0.07512。真實 Finder AX、權限授予／撤回、30 秒連點及多屏仍待驗收。

AQ-182 另將固定相機矩陣與魚缸八角投影移到場景載入時計算，每幀只建立一次共用 uniform；同一快照、時間 5 秒、含合成漣漪的修改前後 PNG，`cmp` 完全一致。這證明該案例的畫面等效，未證明 CPU／GPU 已達標。螢幕鎖定時不進行有效效能採樣，8 小時驗收仍未執行。

## 2026-11-02：更新 CPU 目標與雙幀提交

使用者接受 CPU ≤3.5%，bugs 優先；8 小時連續動畫驗收延期。原始歷史表中的 3% 為當時目標。

預設每次提交兩幀、垂直同步並依 FPS 分別定時呈現。1080p 輸出、中畫質 drawable 1440×810、30 FPS 上限，暖機 5 秒／取樣 20 秒：CPU 3.4319%、實際 presented FPS 29.385、helper footprint 162.46 MB、GPU 指令時間 1.215 ms／幀、failedFrames=0、pauseTransitions=0。最近 63 個呈現間隔為 33.33～50.00 ms，異常間隔 0。音訊與敲擊關閉；只代表該單畫質短測達更新 CPU 目標，尚非正式全畫質／GPU 利用率／完整記憶體增量驗收。

原始數據：[雙幀提交短測](Measurements/performance-2026-11-02-framepair-paced.json)。34 個 Swift XCTest 通過，含所有 FPS 選項的成對排程、呈現時序及 GPU 無進度看門狗。

鎖定診斷曾把缺少 CGSSessionScreenIsLocked 欄位預設為 true，這個診斷結論已更正；缺少欄位應為 unknown，並交叉檢查實際幀數／暫停原因。helper 的正式暫停邏輯沒有這個錯誤預設值。`scripts/session-status.swift` 提供修正後唯讀檢查。

AQ-184 已修復照片重建 ScriptableObject 遺失腳本參照及系統中文字型／字重選擇。實際 macOS Player 診斷匯出 exit=0，無遺失腳本／字型找不到警告，字形檢查 PASS: Heiti TC / Medium。完整重編譯另有既有套件／Shader 警告，不宣稱整個專案零警告；焦散除零警告獨立由 AQ-185 處理。

## 2026-11-02：AQ-185／186 Bug 驗證

焦散 period=0 的除零已修正，Player 完整 Shader 重編譯 0 errors、628 warnings，其中沒有焦散／除零訊息；其餘既有警告未隱藏。隨後內嵌最新 helper 的增量建置 build-3ee2034679 為 0 errors、1 warning。實際 Player 匯出 exit=0，原生 Metal 可載入並輸出 PNG；最新 Unity 截圖已檢視。

helper 改從 app 的 Contents/Resources 取得 Shader／音訊，打包模式不再退回開發機 .build 絕對路徑。音訊缺失重現曾在 3.2 秒內失敗 6 次；加入失敗鎖存後，只在設定變更、裝置設定通知或暫停後恢復時重試。

`python3 scripts/verify-bundle-resources.py` 使用暫存 app 副本，通過搬移後渲染、內嵌 Shader 缺檔安全失敗／復原、損壞 WAV 在 1Hz 評估及相同設定的新版本下只失敗一次、修復後切換靜音恢復播放（固定 2 PCM／2 播放器），並確認動畫有幀、failedFrames=0、無 hook。音訊完全離線。測試只改暫存副本；未修改使用者權限、登入項目或原 app 資源。新增檔案的同程序恢復可能受 Bundle 資源目錄快取影響，缺檔修復後可重新啟動；損壞檔案的原路徑恢復已驗證。

34 個 Swift XCTest、Release 與內嵌 helper 的 codesign --verify --strict 通過，內嵌執行檔 SHA-256 與最新產物一致。這些驗證不替代實際多屏、全域敲擊、登入核准或 GPU 故障注入。

最新 `verify-audio.py` 與 `verify-tap-privacy.py` 通過。音訊測試原本受真實前景／遮擋影響而未取得播放權；現在只在隔離測試設定中關閉可選 pauseOccluded／pauseFullscreen，固定播放權測試前提，不變更正式預設或強制系統暫停。敲擊驗證仍無權限要求、無 hook，等待設定逾時可安全退出。

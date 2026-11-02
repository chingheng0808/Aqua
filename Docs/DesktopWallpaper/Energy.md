# 排程與節能

`FrameSchedule` 依單調時鐘限制 15／24／30／60 FPS，不追趕遺失幀，不因快速暫停／恢復而連續補幀。正式路徑重用 DispatchSourceTimer，採單次 deadline 排程；取消後不留下重複動畫 timer。macOS 14+ 的 CAMetalDisplayLink／unretained command 路徑目前僅供 `--display-link-experiment` 驗證，預設不啟用，不能用未渲染的結果宣稱優化成功。

每個螢幕獨立判斷：系統暫停優先，之後才是前景全螢幕與 `NSWindow.occlusionState` 的完全遮擋。全螢幕以同前景 PID、normal level、覆蓋該螢幕的 window bounds 判斷，不取得視窗標題、截圖或鍵盤事件。透明視窗、Spaces／Stage Manager 等判定仍需各版 macOS 實測，使用者可關閉這兩個選項。

電池／省電與 120 秒閒置會將上限降至 15 FPS，且不高於使用者原上限。電源來自 IOKit 通知與 ProcessInfo；閒置只讀合併的系統秒數，不訂閱或讀取鍵盤內容。執行時每秒重新評估；全部暫停時取消評估 timer、所有 render scheduler、環境音串流與點擊監聽。保留工作階段／電源／Spaces／視窗遮擋等通知以便恢復，不用暫停中的輪詢。

自動畫質預設中，以已暖機 GPU 指令時間做保守啟發式調整，30 秒遲滯避免反覆重建；低畫質降低解析度、草／魚／粒子數，並關閉動態水光取樣。GPU 指令時間不是裝置利用率，此控制器不能取代 GPU ≤5% 的量測。

2026-11-01 的鎖定狀態下，實機 helper 停止渲染、零幀；效能腳本已將這類資料標記 invalid，並要求實際幀率至少達基準的90%，避免把暫停或低幀率當作30FPS效能達標。先前約4% CPU的未達標結論仍保留，正式CPU/GPU/記憶體與8小時驗收尚未完成。

2026-11-02：CPU 目標依使用者調整為 ≤3.5%；中畫質雙幀提交短測為 3.43%，詳見 Verification。正式排程每次提交兩幀，分別按 FPS 時間呈現；timer 喚醒頻率為 FPS／2，不增加 FPS 上限。GPU 待辦連續 5 秒無完成進度會安全退出；暫停／睡眠重設寬限，沿用現有評估 timer，不另加輪詢。8 小時驗收延期。

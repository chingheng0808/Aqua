# 空白桌面敲擊與隱私

## 啟用與關閉

Unity 先執行 `Aquarium/Wallpaper/Build macOS Helper`，進入 Play，從「設定 → 桌面動態背景」啟用背景並套用。首次選取「空白桌面單擊敲魚缸」會顯示同意說明；按「同意並選取敲擊功能」後再套用。可調敲擊音效開關／音量與魚受驚開關。「立即關閉桌面敲擊」只停用敲擊，立刻送出 IPC，不需再按套用。

系統的「輔助使用」權限供 helper 以 AX 辨識 Finder 空白桌面／圖示使用。使用者仍須在系統設定 → 隱私權與安全性 → 輔助使用中自行允許 MyAquaWallpaper；未授權時照常播放背景，敲擊不啟用。授權後返回主程式，重新套用或按「檢查桌面敲擊權限」。本機 ad-hoc 重建或移動 helper 後，系統可能要求重新授權。

明確的啟用／檢查權限動作附 UUID `tapPermissionRequest`，helper 成功存入 `lastTapPermissionRequest` 後才允許提示一次。一般啟動、焦點／場景同步、相同訊息重送及 helper 重啟不重複要求權限。同意版本為 `tapConsentVersion=2`，涵蓋左鍵按下／放開及是否拖曳；舊版同意不啟用新增觀察。程式不會自動授予權限。

## 輸入範圍與判定

`DesktopClickSource` 的事件仍為 `{ screenId, x, y, timestamp }`：每屏本地 point、左上原點，timestamp 為開機單調秒數。`updateActiveScreens` 只讓選中且仍在渲染的螢幕進入命中測試，暫停或移除螢幕會取消待確認點擊。

`NSEvent.addGlobalMonitorForEvents` 被動觀察 leftMouseDown／leftMouseUp／leftMouseDragged。拖曳分支在取得 cgEvent、location 或其他屬性前返回，只取消狀態；即使拖出再回原點也不觸發。沒有鍵盤／滑鼠移動監聽、不攔截／重發輸入、不記錄或上傳座標，也不截取桌面。

有效按下／放開須同屏、400 ms 內、距離不超過 4 point，且 clickCount=1。接著延後系統雙擊間隔加 20 ms 確認；期間的新左鍵按下、拖曳、暫停、停用或螢幕變動會取消。採保守策略，極快的獨立點擊也可能被忽略。雙擊排除因此有約一個系統雙擊間隔的可見延遲。

命中測試在單一背景佇列進行；最多一個在途工作，250 ms 限流，起點與終點都須命中 Finder desktop-icon 層與 AXScrollArea 白名單。一般視窗、圖示、Dock、選單、Widgets、未知角色及 AX 超時全部拒絕。helper 自己的選單也會阻擋命中，不會穿透選單誤觸背景。回覆再檢查來源世代與輸入世代，防止取消後的晚到回覆觸發。

## 效果與資源

附近魚退避約 2 秒、同心漣漪與少量氣泡使用固定八槽。renderer 有 250 ms 冷卻與連點遞減，敲擊不寫存檔、不提高 FPS。四版玻璃聲預先合成一次，兩個固定播放器，音高微調 ±4%；播放後 600 ms 停止串流。只保留一個單擊確認 timer，空閒排到 distantFuture；暫停／關閉時取消釋放 timer、全域監聽與敲擊音串流。

## 驗證狀態

2026-11-02：27 個 Swift XCTest 通過，包含拖曳回原點、延遲單擊／雙擊取消、10,000 次待確認替換、座標、冷卻與衰減、設定與 IPC。`python3 scripts/verify-tap-privacy.py` 在隔離且強制手動暫停的 helper 中驗證舊同意拒絕、新設定往返、無隱式權限要求、相同訊息重送、關閉與暫停時無 hook／音訊；不提示或授予 AX。音效離線 DSP 與合成 PNG 屬獨立驗證，不等於實際桌面測試。

仍須由使用者首次授權並實測：空白單擊、圖示／Dock／Widgets／其他視窗不觸發、雙擊不觸發、拖曳含回原點不觸發、撤權與關閉無殘留、跨屏／不同 DPI、暫停恢復，以及真實連點 30 秒 CPU ≤4.5%。Finder AX 語意依 macOS 版本可能不同，保守拒絕時不降低命中安全條件。完整效能與 8 小時驗收仍開放。

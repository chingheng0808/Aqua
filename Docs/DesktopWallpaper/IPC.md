# 桌面背景 IPC v1

主程式使用 `WallpaperController`，背景使用 `WallpaperIPCServer`。正常 helper 啟動預設停用背景，不建立動畫視窗；`--static-preview` 才是平台層的靜態預覽。

## 傳輸與狀態

使用 `~/Library/Application Support/MyAqua/Wallpaper/control.sock`（Unix stream socket）。狀態目錄 0700、socket 0600，服務端以 `getpeereid` 限同一使用者；單例鎖取得後才清理自己留下的舊 socket。每次一個 peer、每個 ACK 前一個請求，讀取靠 Dispatch source，不輪詢存檔。主程式在背景執行緒等待通知，待送訊息只保留最新一份；連線失敗最多六次退避重試，socket 重建事件可喚醒重送。

每個訊息為四個 bytes 的 big-endian UInt32 長度，加 UTF-8 JSON；JSON 上限 65,536 bytes。錯誤 framing／版本／序號會斷線，合法請求套用失敗則回 `type=error`。範例：

```json
{"version":1,"type":"state","session":"UUID","revision":1,"settings":{"enabled":true,"fps":30,"quality":"medium"},"snapshot":"UUID"}
```

`settings` 缺少的欄位使用版本 1 預設值；錯誤型別、不合法範圍與未知設定版本拒絕。`snapshot` 省略、null 或空字串代表保留上次快照，啟用前必須已有有效快照。每次主程式啟動產生新 session UUID，revision 單調遞增。背景保留最近八個 session 的序號／SHA-256；跨重連的過期序號拒絕，同序號同內容只補 ACK，不重複套用，同序號不同內容拒絕。helper 重啟後由主程式傳送完整最新狀態。

ACK 回覆 `version/type/session/revision`、選擇性的 `snapshot`，以及 `displays`（id、name、width、height）、實際 `settings`、`helperPID`、`loginStatus`、`mainActive`、`audio`。套用失敗的 error 也附實際設定，主程式還原被拒絕的選項。只有成功套用並原子寫入 `helper-state.json` 後才 ACK，套用失敗不前進 revision。關閉主程式不關閉 helper；重啟 helper 從自己的最後快照與設定還原，不讀寫遊戲存檔。

敲擊增加 `tapStatus` 回覆：off／permissionRequired／paused／listening／monitorUnavailable。`tapPermissionRequest` 為明確使用者操作產生的 UUID，不隨設定持久化到 PlayerPrefs；helper 先保存 `lastTapPermissionRequest` 再提示權限，相同請求、重送與重啟不重複提示。`tapEnabled=true` 必須有 `tapConsentVersion=2`，首次同意與輸入範圍見 [Tap](Tap.md)。

由 Unity 啟動 helper 時傳 `--wait-for-state`：首次完整狀態成功套用前不顯示舊背景、不播放音訊或註冊監聽；10 秒未收到有效狀態即安全退出。已在執行的 helper 正常接收更新；登入啟動未帶此參數，仍從最後成功設定還原。

主程式可送 `projectPath`，僅供 Unity Editor 的「開啟主程式」帶入有效專案路徑；helper 透過 kernel `LOCAL_PEERPID` 取得來源 PID，再讀取實際 app bundle／kernel 程序啟動時間，從不接受訊息指定可執行檔。持久化復原提示包含 PID、啟動時間、bundle path 與前景音訊播放權；重啟時必須匹配同一程序，防止 PID 重用與雙重環境音。主程式退出用 Dispatch process source 偵測，IPC EOF 也會釋放播放權。

Unity 以 `Process.Exited` 與 socket 建立／刪除通知追蹤 helper，不輪詢。helper 結束後恢復主程式音訊、停止自動重啟；只有重新套用設定才啟動。socket 重建會事件式重送，場景已變更則先更新快照。SIGKILL 留下 socket 時仍能收到程序退出事件。

## 視覺快照

大型素材不放進 socket。Unity 先匯出到 `Snapshots/.staging-UUID`，完成後 rename 為 `Snapshots/UUID`，再送識別碼。背景只接受 UUID，拒絕路徑越界與快照／必要素材的符號連結，並驗證 JSON／貼圖大小。此處是可重建的純視覺快取，不是 GameSave。主程式在 ACK 後清理未引用且超過一分鐘的舊 UUID 快取，保留最新待送與 ACK 引用。

魚群成員、造景操作／復原、手動水質操作、量化水草生長、燈具外觀及讀檔完成觸發變更通知，300 ms 合併後擷取。金錢／圖鑑變動與逐幀魚座標不觸發匯出。主程式設定存於自己的 PlayerPrefs；helper 只保存自己的設定及視覺資料。

## 使用與驗證

Unity：先執行 `Aquarium/Wallpaper/Build macOS Helper`，Play 後從「設定 → 桌面動態背景」讀取螢幕、選擇設定並按「套用桌面設定」。首次啟用預設仍關閉敲擊、登入啟動；音訊與節能已接入，登入註冊只在使用者變更並套用該選項時呼叫。詳見 [生命週期與登入啟動](Lifecycle.md)。

macOS Player 建置自動內嵌 helper。建置時只在場景副本複製不可讀網格並保留 Read/Write，來源資產與 GUID 不變；避免 Editor 可以讀取、Player 卻匯出失敗。正式發佈仍須完整簽章／notarization。

`swift test` 驗證協定與設定；`python3 scripts/verify-ipc.py` 驗證原生 socket／Metal／重啟。`Aquarium.Editor.ValidateWallpaperIPC.Validate(暫存目錄)` 可由 Unity 驗證 C# JsonUtility 與 Swift ACK。Player 支援明確的 `--wallpaper-validate 絕對輸出路徑`：停用 GameSave、不啟動 helper，匯出完即退出，用來確認正式執行環境可以讀取網格。實際設定頁外觀、背景常駐的視覺結果仍列人工驗收。

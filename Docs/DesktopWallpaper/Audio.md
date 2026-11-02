# 環境音與播放權

原生 helper 共用一個 AVAudioEngine、兩個 AVAudioPlayerNode，重用專案的 WaterFlow.wav／Bubbles.wav。第一次播放時解碼 Float32 PCM，40 ms 平滑交叉淡化形成循環，之後 scheduleBuffer(.loops) 重用 PCM；沒有循環 timer 或每次重解碼。多個螢幕共用一份聲景。環境音預設 10%，水流／氣泡內部相對音量為 0.65／0.3。

靜音、零音量、停用、無選定螢幕、暫停或主視窗持有播放權時，同時 stop players 與 engine，停止音訊串流；PCM 保留以便低成本恢復。只有停止播放器並不會停止底層硬體，故明確停止引擎，見 [Apple AVAudioPlayerNode.stop](https://developer.apple.com/documentation/avfaudio/avaudioplayernode/stop%28%29)。裝置配置變更通知會停止並重新評估，啟動失敗則保留畫面、不播放聲音，不用重試忙迴圈。

## 主程式交接

IPC 保留一條連線作為播放權租約。主程式送 `mainActive=true` 前先停止自身四組環境循環；helper 停止環境音後才 ACK，ACK 的 audio 狀態確認沒有播放，主程式才恢復自身環境音。主視窗失去焦點時立即停止自身環境音，再送 `mainActive=false` 交還 helper。設定停用後主程式仍需等 ACK 再恢復，避免短暫雙重播放。UI／維護一次性音效不受此環境音交接影響。

程序退出、當機或結束 Unity Play Mode 都會關閉 socket；helper 從 EOF 收回播放權，不靠輪詢或假設 Unity Editor PID 已結束。`mainActive` 為瞬時狀態，不寫入 helper 持久設定。helper 當機重啟時會還原背景；主程式在 socket 重建通知後補送完整狀態。重啟交接的瞬時音訊與主程式卡死等例外仍列 AQ-183 手動驗收，不宣稱所有故障時序已驗證。

## 系統暫停與限制

使用 NSWorkspace 的睡眠、螢幕休眠、使用者切換通知，以及鎖定／解鎖 distributed 通知。啟動時讀取 Window Server session，非 console／無 GUI session 保守暫停；所有螢幕休眠也暫停。鎖定的 `com.apple.screenIsLocked`／`screenIsUnlocked` 與 `CGSSessionScreenIsLocked` 並非 Apple 公開承諾的穩定介面，macOS 13+ 各版的實際鎖定／解鎖、Fast User Switching、睡眠喚醒仍需人工驗收。完整全螢幕／遮擋策略屬 AQ-182。

## 自動驗證

```sh
swift test
zsh build-app.sh
dist/MyAquaWallpaper.app/Contents/MacOS/MyAquaWallpaper --audio-self-test
python3 scripts/verify-audio.py
```

`--audio-self-test` 使用 AVAudioEngine 離線 DSP，四次開始／停止、每次產生超過單個循環長度的樣本，確認非零輸出、固定兩次解碼及兩個播放器。`verify-audio.py` 使用隔離狀態目錄與 `--audio-offline-validation`，確認播放權、靜音、零音量、恢復與未傳關閉訊息時的 EOF 收回。這些測試都不向揚聲器播放，也不請求麥克風權限。

2026-11-01：離線測試通過，peak=0.019217、cycles=4、decodeCount=2、players=2；音訊／IPC 整合測試通過。主程式 C# 編譯通過。實際耳聽無縫程度、硬體輸出／藍牙裝置切換及真實鎖定睡眠仍待人工驗收。

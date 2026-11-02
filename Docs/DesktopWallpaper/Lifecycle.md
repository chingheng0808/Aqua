# 常駐、登入啟動與安全清理

## 選單列

正式設定模式提供「暫停／繼續」「開啟主程式」「登入啟動設定…」「結束並還原桌面」。手動暫停獨立持久化，會停止各屏排程、環境音串流與點擊來源；繼續仍尊重鎖定／睡眠等暫停條件。主程式未連線過或其位置失效時，「開啟主程式」停用。

主程式的 PID 取自同使用者 Unix peer，bundle 路徑取自 NSRunningApplication、啟動時間取自 kernel 的 proc_pidinfo。Editor 模式可附有效專案目錄。重新開啟時直接使用 NSWorkspace 與引數陣列，不經 shell；已在執行則啟用原視窗。

Unity 啟動 helper 使用 `--wait-for-state`，在首次完整設定成功前不建立舊背景／音訊／監聽；10 秒未收到有效設定則清理退出。這避免按「立即關閉敲擊」或停用背景時，重開的 helper 短暫沿用先前啟用狀態。正常登入啟動不帶此旗標，維持離線還原。

## 登入啟動

預設關閉。只有使用者在主程式改變「登入時自動啟動」並套用，才呼叫 SMAppService.mainApp register／unregister；一般啟動、IPC 重送與測試不會註冊。需要系統核准時回覆 requiresApproval，介面顯示白話提示，選單可開啟系統登入項目設定。系統拒絕會回覆錯誤並還原設定；持久化失敗會嘗試還原本次服務變更。

正式發佈必須將 App 安裝在穩定位置，完整簽署 Unity app 與內嵌 helper、notarize，再實際驗證核准與取消。現有本機產物只有 ad-hoc 簽章；尚未宣稱登入註冊可用於正式散佈。從嵌入位置啟動的是 helper 本身，登入後只還原已啟用的背景，不啟動 Unity。測試未改變使用者登入項目。

## 故障處理

從未改變系統桌布，只在其上建立桌面層視窗。正常退出會關閉視窗、音訊、通知、timer、socket、輸入來源與狀態列；SIGKILL／當機由 WindowServer 回收視窗、kernel 釋放 flock。再次啟動會清理自己舊的 socket。GPU command 失敗或 encode 失敗採安全退出，還原原桌面；不持續重啟故障的 renderer。另有 GPU 進度看門狗：存在已提交工作、連續 5 秒沒有完成進度時安全退出；暫停／睡眠及長排程間隔會重設寬限期。已通過策略單元測試，尚未做真實驅動故障注入。這是安全清理策略，不自動重啟；顯卡重置後可從主程式重新啟動。

Unity 以程序退出事件偵測 helper 消失，包含 SIGKILL 殘留 socket 的情況；恢復主程式環境音並停止因一般場景事件自動重啟。helper 重啟時若原主程式仍持有前景音訊權，會保留該權到重連或原程序退出，避免兩邊同時播放。只有 PID 與 kernel 啟動時間／bundle 同時吻合才採用復原提示。

熱插拔／解析度變更透過 AppKit 螢幕通知重建；重建成功後才替換舊視窗，指定螢幕缺席時不改選其他螢幕。不同 backing scale 的 drawable 依各屏比例建立。以上程式路徑仍須多實體螢幕、Spaces、Stage Manager、睡眠喚醒與不同 macOS 版本驗收。

## 已驗證與手動步驟

2026-11-01：24 個 Swift XCTest、Release／codesign、單例與 SIGTERM／SIGKILL 後重啟通過。Unity 實際 C# JsonUtility／Unix socket 收到含 settings、helperPID、loginStatus 的 ACK，正常退出與 SIGKILL 都收到結束通知。第一次生命週期測試將 helper 設為 15 秒退出，超過測試的 10 秒等待而逾時；改為 6 秒退出後通過，並另驗證 SIGKILL。修正 kernel 啟動時間後，實際確認 trusted Unity PID、啟動時間與專案提示已保存。

重現 C# 測試：啟動獨立暫存 state-directory 的 helper，指定 `--exit-after 6`，隨即從 Unity MCP 執行 `Aquarium.Editor.ValidateWallpaperIPC.Validate(暫存目錄, true)`。不要使用正式狀態目錄或手動結束使用者的背景程序。

- [ ] 正式簽章安裝後開啟／核准登入項目；登出登入只啟動 helper；取消後下次登入不啟動。
- [ ] 手動暫停後 CPU／音訊／hook 停止；重啟仍暫停；繼續受系統鎖定條件約束。
- [ ] 關閉主視窗後從選單重新開啟正確 Player／Editor 專案；不新增第二個 instance。
- [ ] helper 結束後主程式恢復環境音，造景／切換焦點不自動重啟；重新套用才啟動。
- [ ] 主程式當機／helper 當機／GPU 故障後無黑桌面、殘留 hook 或重複音訊。
- [ ] 完成 Verification.md 的多屏、DPI、全螢幕、睡眠與 8 小時清單。

8 小時 CPU／footprint 初步追蹤可用 `python3 scripts/profile-renderer.py --qualities medium --warmup 120 --seconds 28800 --output dist/soak-medium.json`；這是固定場景 renderer 追蹤，不能取代正式敲擊、音訊交接與 pause/resume 長跑，也不能證明 Allocations／Leaks 沒有洩漏。不得在鎖定或零動畫幀時判為通過。

本機 Unity 的 NSRunningApplication.launchDate 實際為 nil；因此不依賴此欄位，使用 proc_pidinfo(PROC_PIDTBSDINFO) 的秒／微秒啟動時間做 PID 身分核對。

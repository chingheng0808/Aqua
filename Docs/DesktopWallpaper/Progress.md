# 實作進度與未完成驗收

- AQ-177：In Review，原生靜態桌面層、穿透、單例、退出。實際多螢幕／桌面操作待人工驗收。
- AQ-178：In Review，場景匯出及 Metal 渲染接入。使用者已接受 CPU ≤3.5%；最新中畫質雙幀提交短測 3.43%，約 29.39 presented FPS；GPU 利用率、完整記憶體增量與長跑未驗收。
- AQ-179：In Review，Unity 設定頁、事件式 IPC、設定／快照持久化，含實際 Player 匯出與內嵌 helper 驗證。UI 外觀待驗收。
- AQ-180：In Review，水流／氣泡循環、播放權、暫停釋放串流、固定 PCM。離線 DSP／IPC 交接測試通過，真實聽感與鎖定／睡眠待驗收。
- AQ-181：In Review。正式來源已接到漣漪／泡泡／受驚與玻璃音；新增不讀座標的 dragged 取消、延遲單擊確認、首次同意 v2、權限提示去重、設定與一鍵關閉。34 個核心測試及隔離隱私整合通過。實際 Finder AX 分類、首次授權、30 秒連點與多屏驗收仍開放；見 [Tap](Tap.md)。
- AQ-182：In Review。固定相機／缸界投影快取及每幀 uniform 共用已接入，前後合成 PNG 完全相同。FPS 單調時鐘上限、macOS 13 單次排程、每屏遮擋／全螢幕與電源／閒置策略、自動畫質遲滯已建立。累計 34 個核心測試；預設每次 GPU 提交兩幀，依 FPS 間隔呈現；有效中畫質短測 CPU 3.43%，符合更新的 3.5% 目標。macOS 14+ display-link 實驗仍關閉。正式各畫質、音訊／連點與 GPU 利用率驗收仍開放。
- AQ-183：In Review。已實作正式選單列暫停／繼續／開啟主程式／結束、SMAppService 明確套用才註冊、trusted peer PID 主程式位置與退出事件、helper 結束通知、GPU 失效及無進度看門狗安全退出。34 個核心測試、Release 簽章、C#→Swift ACK／正常退出與 SIGKILL 通知、單例／退出重啟通過。多屏實機、登入註冊／核准、GPU 故障注入與硬性效能驗收仍開放；8 小時依使用者指示延期。

## 已確認的輸入範圍

2026-11-02 使用者明確允許額外被動偵測「有無左鍵拖曳」。已加入取消判定，不讀取拖曳座標、不攔截事件。正式功能的首次使用者同意版本為 2。後續交叉確認發現診斷命令錯把缺少鎖定欄位預設為 true；已修正為 unknown，並以實際動畫幀數與暫停原因判斷。helper 本身沒有此錯誤預設值，現已取得有效量測。

實際授予輔助使用權限仍由使用者在首次啟用時操作，不由 Codex 自動授權。桌面 UI 工具先前未獲 helper 操作授權，沒有繞過此限制。

## 敲擊效果的獨立驗證

```sh
swift test
zsh build-app.sh
dist/MyAquaWallpaper.app/Contents/MacOS/MyAquaWallpaper --scene dist/Scene --render-preview dist/Scene/tap-preview.png --tap-preview --preview-time 1
dist/MyAquaWallpaper.app/Contents/MacOS/MyAquaWallpaper --tap-audio-self-test
```

目前 34 個 Swift XCTest 通過（含 30,000 次合成請求的冷卻上限、10,000 次插入維持八槽、音效版本／邊界、節能排程與復原設定）；最新合成漣漪 PNG 已重新輸出並檢視；敲擊音離線 DSP 固定四個 buffer／兩個播放器、peak 約 0.07512。這些不是實際全域監聽或 30 秒桌面連點效能驗收。

既有 SourceFiles 二進位變動及 URP 設定差異保留，沒有批次還原或納入桌面背景提交。提交與推送狀態以 Git 紀錄為準。

## 目前驗收安排

依使用者最新指示，8 小時連續動畫驗收延期，不執行該長跑；其餘桌面背景 issues 繼續。螢幕休眠而系統未睡眠時，可繼續開發／單元測試與暫停恢復驗證，但不能把暫停時間當成動畫負載或連續動畫驗收。

使用者已將 CPU 目標調整為 ≤3.5%，並要求 bugs 優先。原單幀提交四畫質短測為 3.84%～4.11%；DisplayLink 約 3.89%，維持關閉。預設改為雙幀 GPU 提交、垂直同步定時呈現後，中畫質短測為 CPU 3.4319%、約 29.39 presented FPS、footprint 162.46 MB，無失敗幀／暫停，最近 63 個呈現間隔無異常。這是暖機 5 秒／取樣 20 秒、音訊與敲擊關閉的單畫質短測，尚非完整效能驗收。

## Bug 優先修正

- AQ-184：In Review。修正 RuntimeFont 使用不存在的系統字型／字重；修復照片重建設定的遺失腳本參照，保留原資產 GUID 與資料。實際 macOS Player 匯出通過，無上述警告，繁體字形檢查通過（Heiti TC / Medium）。
- AQ-185：In Review。焦散 Shader 的 period=0 安全分母已修正；macOS Player 建置 0 errors，建置訊息無焦散／除零警告。實際 Player 匯出與最新 Unity 截圖通過檢查，動畫觀感待使用者確認。

- AQ-186：In Review。內嵌資源查找及音訊失敗鎖存已修正。隔離 app 副本通過搬移、Shader 缺失／復原、損壞音檔停止重試及靜音後恢復驗證；全程離線音訊、無 hook。最新 Player 已內嵌相同 helper，簽章驗證通過。

最新回歸：音訊播放權／靜音／零音量／EOF 收回測試及敲擊同意／權限去重／停用／等待設定逾時清理測試均通過。音訊測試明確關閉可選遮擋／全螢幕暫停以固定測試前提，不代表那些系統條件已人工驗收。AQ-177～186 均已提交 In Review；正式效能及人工清單仍開放，沒有自行設 Done。

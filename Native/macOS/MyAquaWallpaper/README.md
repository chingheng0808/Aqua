# MyAqua macOS 桌面背景

目前包含原生 Metal 視覺場景、Unity 設定頁與事件式 IPC、環境音、節能策略與選單列控制，最低 macOS 13。登入啟動程式已接入但尚未實際註冊驗收；正式敲擊已接入，仍待首次授權與桌面實機驗證。匯出場景後可獨立執行，不需要 Claude 或 Unity Editor。

## 建置與執行

需要 Xcode Command Line Tools、Swift 6 工具鏈。無第三方依賴。

```sh
cd /Users/chingheng/Desktop/MyAqua/Native/macOS/MyAquaWallpaper
swift test
zsh build-app.sh
open dist/MyAquaWallpaper.app --args --static-preview
```

預期：桌面圖示下方顯示藍綠色靜態漸層與預覽文字，選單列出現 MyAqua，Dock 與 Cmd+Tab 不出現此程式。從 MyAqua 選單選「結束並還原桌面」退出；原始桌布設定不會被修改。不需要操作 Unity 選單。

正常啟動不加 `--static-preview`，由 Unity 的「設定 → 桌面動態背景」啟用並傳送場景。設定／快照保留與協定詳見 [IPC](../../../Docs/DesktopWallpaper/IPC.md)。

```sh
# 可選主螢幕、全部或穩定的螢幕 UUID；預設 main。
open dist/MyAquaWallpaper.app --args --static-preview --screens all

# 自我檢查會列出所有螢幕 UUID／尺寸／倍率，約一秒後退出。
dist/MyAquaWallpaper.app/Contents/MacOS/MyAquaWallpaper --self-test --screens all

# 可選靜態圖與自動退出秒數。
open dist/MyAquaWallpaper.app --args --image /absolute/path/preview.png --exit-after 60

# 整合驗證：重複啟動、SIGTERM、SIGKILL、重啟；只使用獨立暫存鎖目錄。
python3 scripts/verify-stage1.py
```

`--state-directory` 僅供隔離測試，正常啟動不要覆寫；否則不同目錄允許不同實例。正常鎖位於 `~/Library/Application Support/MyAqua/Wallpaper/instance.lock`。保留鎖檔，透過 `flock` 與程序生命週期釋放，不以刪檔判定是否執行。

## 水族箱動畫預覽

先在 Unity 開啟所需的魚缸場景，執行 `Aquarium/Wallpaper/Export Current Scene`。這會將素材與快照放到 `dist/Scene/`，不改遊戲存檔或儲存場景。再執行：

```sh
open dist/MyAquaWallpaper.app --args --scene "$PWD/dist/Scene" --quality medium --fps 30

# 只產生 renderer 的 PNG 供比較，不擷取使用者桌面。
dist/MyAquaWallpaper.app/Contents/MacOS/MyAquaWallpaper --scene dist/Scene --render-preview dist/Scene/native.png --preview-time 5

# 真正執行 Metal 的屬性／GPU 完成檢查。
dist/MyAquaWallpaper.app/Contents/MacOS/MyAquaWallpaper --scene dist/Scene --self-test

# 預設每畫質暖機 120 秒、取樣 600 秒。提前測試可自訂較短時間。
python3 scripts/profile-renderer.py
```

`--quality low|medium|high|auto`：解析度比例 0.5／0.75／1；低畫質最多 12 魚、256 株草，中最多 24 魚、640 株草，高畫質最多 128 魚、8,192 株草，仍受快照總實例 8,192 上限。泡泡為 16／48／96。正常設定模式的自動品質以中起步、依 GPU 指令時間遲滯調整；獨立 `--scene` 基準模式的 auto 固定為中，便於比較。這不代表已符合 GPU 利用率目標。`--fps` 可選 15／24／30／60。`--benchmark-1080p` 固定以 1920×1080 乘畫質比例配置 drawable，僅供單螢幕量測。

原生背景快取 URP 靜態缸景／光照；魚及水草用原有網格、色彩、貼圖集批次繪製。水波與光線採便宜的取樣擾動，與完整 URP 材質非像素等同。沒有餵食、一般碰撞或存檔寫入。現階段魚以缸內局部巡游與 GPU 擺尾呈現，水草頂點搖擺。正式敲擊可啟用附近魚受驚效果；參見 [敲擊與隱私](../../../Docs/DesktopWallpaper/Tap.md)。

使用者已接受 CPU ≤3.5%。目前雙幀提交的中畫質短測為 **CPU 3.43%、約 29.39 presented FPS**（暖機 5 秒／量測 20 秒、音訊與敲擊關閉）；其他畫質尚未重測。GPU 指令時間不是利用率；完整效能與節能仍待驗收，8 小時測試依使用者指示延期。詳見驗證文件，不能以此預覽宣稱已完成整體功能。

建置產物在 `dist/`，已忽略於 Git。本機使用 ad-hoc 簽章；正式發佈仍需 Developer ID、notarization、穩定簽章及主程式打包流程。重建後系統可能需要重新辨識輔助使用授權。

## 點擊診斷與隱私

預設完全不註冊輸入監聽。診斷只在明確的預覽模式提供；需先閱讀並同意說明，再自行授予「輔助使用」權限；未授權時背景仍可執行。此權限供 AX 跨程序辨識桌面圖示使用。沒有鍵盤監聽、事件攔截、截圖、座標紀錄或網路上傳；診斷只累加本次程序的選單列計數。

`NSEvent` 被動觀察左鍵按下與放開，以及只設取消旗標的左鍵拖曳（不讀取拖曳座標）；檢查時長、距離、同一螢幕，等待雙擊間隔後在背景佇列檢查起點與終點的視窗層級和 Finder AX 角色。未知結果、超時及權限失效皆不觸發。最多一個命中測試在執行，避免累積工作。停止、睡眠、螢幕休眠或使用者切換會解除監聽，晚到回覆會被丟棄。

正式功能從 Unity 設定頁首次同意並套用，可一鍵關閉，詳見 [敲擊與隱私](../../../Docs/DesktopWallpaper/Tap.md)。目前拖曳回原點與雙擊取消的單元測試通過；不同 macOS 的 Finder AX 角色、Widgets／Stage Manager 與實際桌面操作仍需驗收，不能以合成測試替代。

完整架構、驗收與效能紀錄見 [架構](../../../Docs/DesktopWallpaper/Architecture.md) 與 [驗證清單](../../../Docs/DesktopWallpaper/Verification.md)。

預設每次 GPU 提交兩幀，以 FPS 對應的不同時間呈現，減少提交次數；不提高畫面 FPS 上限，drawable 池上限為三張。`--single-frame-submission` 可比較單幀路徑；`--display-link-experiment` 為預設關閉的單幀實驗。GPU 有待完成工作但連續 5 秒無進度時安全退出；睡眠／暫停不計入故障判定。

打包的 app 僅從 Contents/Resources 載入 Shader／音訊，不依賴開發機 .build。`python3 scripts/verify-bundle-resources.py` 以隔離副本測試搬移與資源損壞／恢復，不播放到揚聲器、不開啟輸入監聽。環境音啟動失敗會停止反覆重試；可在修復後切換靜音或重新啟動。

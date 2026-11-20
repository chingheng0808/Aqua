# 正三角燈的 Fish-kit 動作適配

## 原因與變更

先前匯入已使用貼圖 alpha clip（_BaseAlphaCutoff=0.08）與 Cull Off 雙面，但動作沿用 MyAqua 的單一魚身彎曲與擺尾。FBX 並未保留 fish-kit 的 _FIN／_PIV，也沒有執行原 kit 載入時建立 flutter／finH 的步驟，因此胸鰭等部件僵硬。

現在由既有 blend 匯出原始網格及部件資料，並保留既有 Mesh GUID：

- UV3：part、weight、finH、finId。
- UV4：pivot.xyz、flutterRoot。
- UV5：trailingFraction、rayAngle。
- 胸鰭左右根部開合、背／臀／腹鰭根部傾斜與收展、獨立鰭緣 flutter、小幅眼球轉動。
- 身體採 fish-kit 二次包絡，頭部亦有小幅擺動；不再整段鎖死前 28%。
- GLSL 改寫為 FishKitDeform.hlsl，以 _FishKitDeform=1 選用。其他魚預設 0，保留原游泳方式。
- FishMotor 以每魚 C# 時鐘累加鰭週期，依速度與轉向調整；不使用 Shader _Time，暫停時一起停止。Forward、Shadow、身體／魚鰭 Depth 共用變形。
- 個體快取標示 NonSerialized，避免編輯器熱重載時只保存旗標、遺失 readonly struct 內容而令體型歸零。

此為現有幾何的游泳／鰭部適配，沒有完整移植 fish-kit 的釣魚掙扎、落地、張嘴及鰓蓋開合。嘴／鰓蓋尚未建立獨立部件。

## 重建

在專案根目錄執行：

```sh
blender -b --factory-startup -P Assets/_Project/Editor/Setup/ExportFishKitRig.py
```

再在 Unity 執行 `Aquarium/Setup/Import Harlequin Rasbora`。來源模型更新後，需同步重跑資料匯出。

驗證入口：`Aquarium/Validation/Validate Fish Kit Motion`。

## 驗證紀錄

Unity C#／Shader 編譯與 rig 驗證通過：2,963 頂點、5,780 三角形、7 種部件，各鰭包含根部與可動權重。

固定魚身相位與位置，只推進 _FishKitMotion，實際渲染 36 張影格確認胸鰭及其他鰭獨立動作。示範影片為 Screenshots/HarlequinRasbora_FinMotion.mp4；它是獨立鰭動作驗證，並非整體游動錄影。

Unity 前景 120 幀量測：幀時間中位數約 16.85 ms、P95 約 24.02 ms。初次未聚焦量測接近每幀 100 ms，與編輯器背景限速相符。這不是獨立 App 的效能驗收，也不代表穩定 60 fps。

# 孔雀魚原始骨架動畫預覽

本工具恢復 `ArtSource/Guppy/Guppy.blend` 的原作者骨架動畫，供評估與動畫製作參考。
保留原始 blend、既有靜態 FBX、FishProfile、正式遊戲場景與玩家存檔。

## 重建

1. 在專案根目錄執行：

   ```sh
   blender -b --factory-startup -P Assets/_Project/Editor/Setup/ExportGuppyRig.py
   ```

2. Unity 選單 `Aquarium/Setup/Build Guppy Rig Preview`。
3. 按 Play：左側固定第 0 格，右側循環播放原作者動畫。兩側均使用恢復後模型與相同貼圖材質，隔離動作差異。

骨架 FBX、Animator Controller 與 Prefab 位於 `Assets/_Project/Art/Models/Fish/GuppyRigged/`。
預覽場景為 `Assets/_Project/Scenes/GuppyRigPreview.unity`。
重建會覆寫這個專用預覽場景；有未儲存場景時工具會停止，不捨棄手動修改。

## 資料與設定

- 43 根骨頭、4 個蒙皮網格；保留 Generic 骨架與完整取樣曲線。
- 原始 action：`ArmatureAction.001`，0–96 格、24 fps；Unity 片段名為 `Guppy_NativeSwim`，4 秒循環。
- 頭朝 +Z，全長含尾鰭暫定 6 公分，僅作此預覽的比例。
- 共用既有 Albedo、Normal、AO、Gloss 貼圖；獨立材質 `Guppy_Rigged.mat` 關閉 shader 擺動，避免重複變形。
- 預覽關閉後製，背景不含魚缸玻璃與水體折射；不是正式魚群導航測試。
- 原始骨架在 Blender 的 `hide_viewport` 為 true；匯出工具僅在記憶體解除它，不回存原檔。

## 驗證與錄影

- `Aquarium/Validation/Validate Guppy Rig`：確認蒙皮資料、6 公分尺寸、4 秒循環、實際頂點形變、首尾接縫與 shader 變形關閉。
- `Aquarium/Capture Guppy Rig Preview`：在預覽場景取樣 48 格，經正式截圖工具輸出至 `Screenshots/GuppyRigPreviewFrames/`，完成後還原取樣姿勢與 Animator 啟用狀態。
- 產生 4 秒影片：

  ```sh
  ffmpeg -y -framerate 12 -i Screenshots/GuppyRigPreviewFrames/frame_%03d.png -c:v libx264 -crf 18 -pix_fmt yuv420p -movflags +faststart Screenshots/GuppyRigPreview.mp4
  ```

本次已在 Unity 編譯、重建兩次、取樣驗證與 Play Mode 播放。取樣最大頂點位移約 24.57 mm，首尾接縫小於 0.0001 mm。
這是原動畫的恢復與評估；尚未把 Animator 接入 FishMotor 的游速、轉向、煞車或懸停控制，也沒有將其直接套用到正三角燈。

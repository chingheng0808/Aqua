# 正三角燈 Unity 預覽

## 開啟與重建

1. 開啟 `Assets/_Project/Scenes/HarlequinRasboraPreview.unity`，按 Play。
2. `1` 正面、`2` 微距、`3` 跟拍。高水草可能遮住目標，可切換魚隻。
3. 更新來源模型後，離開 Play，執行 `Aquarium/Setup/Import Harlequin Rasbora`。
4. 重建預覽用 `Aquarium/Setup/Build Harlequin Rasbora Preview`，會重置此專用預覽場景的 12 隻魚；原 AquariumGame 保持不變。當前場景有未儲存修改時工具會拒絕切換。
5. `Aquarium/Validate/Harlequin Rasbora Import` 檢查尺寸、參照與精確魚鰭遮罩。

## 整合內容

模型、材質、FishAppearance 和 FishProfile 使用獨立資產。頭朝 +Z、背朝 +Y、全長 0.04 m。沿用 FishMotor、FishSchool 的擺尾、轉向、避障與群游；巡航基準 0.04 m/s，擺尾振幅 1.4 mm。行為參數是遊戲調整起點，不是實測生物數據。

圖集的 `v < 240/640` 區域為魚鰭，寫入 UV2.x；貼圖透明度裁切 `_BaseAlphaCutoff=0.08`，Forward／Shadow／Depth 共用裁切。此屬性預設 0，舊魚材質沿用既有行為。

預覽 GameSave 停用，以免載入正式存檔替換示範魚群，或把驗收內容寫回玩家存檔。本次未加入正式商店，也未重新建置 macOS App；資產已可在其他場景用 FishProfile_HarlequinRasbora 搭配 FishSpawner 使用。

## 2026-11-16 驗證

- Unity 6000.6.3f1 實際完成 C# 編譯，FishSwim ShaderHasError=false。
- 網格約 0.00656 × 0.02017 × 0.04000 m、5,780 三角形，圖集與 UV2 遮罩一致。
- Play Mode 12 隻魚的位置與擺尾相位持續變化；重新進入 Play 後，21.7 秒取樣確認 12/12 擺尾相位為有限值。
- 編輯器重載的第一輪 Play 曾出現個體暫存狀態歸零、相位 NaN，重新進入 Play 後恢復；本次未修改共用 FishMotor 快取機制。如編輯中熱重載後遇到魚消失，先退出再重新進入 Play。
- 實際執行 Aquarium/Capture Screenshot，截圖保存於 Screenshots/HarlequinRasbora_Tank.png 與 HarlequinRasbora_Closeup.png。近拍為 Play 暫停後調整鏡位，沿用遊戲水體與光照；暫時關閉景深以檢查細節。
- 近距離可見胸鰭根部與尾柄接縫，背部在現有光照下偏亮；高水草會遮擋魚體。美術品質仍待使用者確認。
- 無 FPS 效能量測；不宣稱達成 60 fps。

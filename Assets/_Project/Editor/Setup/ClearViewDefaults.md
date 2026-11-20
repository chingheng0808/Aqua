# 清晰畫面的專案預設

使用者於 2026-11-16 要求：不要模糊與殘影效果，預設視為沒有。

- 玻璃與水面折射預設 0；玻璃邊緣導光／色散預設 0。
- 藻膜四點模糊 `_AlgaeBlurStrength` 預設 0，保留髒污顏色；不再用髒污抹糊背景。
- PC／Mobile 的 Opaque Texture 不降採樣，保留完整背景解析度。
- 場景、URP 全域及品質 Volume Profile 的 Bloom、鏡頭色差、底片顆粒、Motion Blur、Depth of Field 預設停用且強度歸零／mode Off；焦散色散歸零。
- 微距 `FishShotController.macroDepthOfField` 預設 false；切換微距不會自動打開景深。如明確需要，仍可在 Inspector 或攝影模式手動啟用。
- 保留色調映射、白平衡、基本水色、照明、反射、暗角與非時間式的 MSAA。現有攝影機未開 TAA。

## 重套用與驗證

停止 Play 後執行 `Aquarium/Setup/Apply Clear View Defaults`。工具會更新現有資產、保留 GUID，並重建 Volume 的品質預設快取。

`Aquarium/Validation/Validate Clear View Defaults` 檢查新材質預設、現有材質、所有專案與 URP 設定 Volume Profile、背景取樣與微距預設。

`Aquarium/Validation/Validate Camera Modes` 仍驗證微距／跟拍與攝影機過渡；景深檢查改為遵循 opt-in 設定。

BuildTestScene／BuildShowcaseScene／ConfigureURP 的作者預設亦已更新，重建不會恢復舊效果。本次不重建原遊戲場景或覆寫玩家存檔；獨立 macOS App 需重新建置才會包含變更。

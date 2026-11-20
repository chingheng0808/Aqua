# 霓虹燈模型

物種：Paracheirodon innesi。依上層資料夾物種說明及 images 實拍參考製作；藍色側帶、銀白前腹、紅色後半身，與紅蓮燈區別。Albedo 是依參考生成的原創貼圖。

- 全長 3.5 cm，1,901 個匯出頂點，3,385 三角形；單一 RGBA 貼圖。
- 封閉立體魚身、雙側眼球、胸／腹鰭與獨立背鰭、脂鰭、臀鰭、叉形尾鰭；脂鰭共用 Dorsal 部位。
- blend、FBX、GLB 是靜態幾何；motion.json 提供標準部位、UV、權重與 pivot。沒有內嵌 skeletal clips。

從專案根目錄重建：

```sh
/opt/homebrew/bin/blender --background --factory-startup -P fish-kit/making/scripts/build_pearl_neon.py -- NeonTetra
```

將 NeonTetra.fbx、NeonTetra.motion.json、NeonTetra_Albedo.png 複製到 Assets/_Project/Art/Models/Fish/NeonTetra 後，執行 Unity `Aquarium/Setup/Import Pearl Gourami and Neon Tetra`。

原有 FishProfile_NeonTetra 與 fish.neon_tetra 商品識別碼保留；新網格以 Fish_NeonTetraDetailed 儲存，避免基礎程序魚網格生成器覆寫。FishAnimation_NeonTetra 可微調共同動畫；模型數據見 model_stats.json。

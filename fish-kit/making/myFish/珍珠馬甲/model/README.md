# 珍珠馬甲模型

物種：Trichopodus leerii。依上層資料夾物種說明及 images 實拍參考，製作帶珍珠斑點、黑側線、橘色喉部的雄魚代表外觀。Albedo 是依參考生成的原創貼圖，非照片的直接剪貼。

- 全長 12 cm，2,545 個匯出頂點，4,757 三角形；單一 RGBA 貼圖。
- 魚身為封閉側扁立體；眼球穹頂、雙側胸鰭與兩條立體腹鰭觸鬚獨立。
- Body／Dorsal／Anal／Caudal／PectoralLeft-Right／PelvicLeft-Right／EyeLeft-Right 與 Pivot_ 空物件採共用匯出契約。
- blend、FBX、GLB 是靜態幾何；motion.json 提供共用 GPU 程序動畫所需的部位、權重、UV、pivot。沒有內嵌 skeletal clips。

從專案根目錄重建：

```sh
/opt/homebrew/bin/blender --background --factory-startup -P fish-kit/making/scripts/build_pearl_neon.py -- PearlGourami
```

將 PearlGourami.fbx、PearlGourami.motion.json、PearlGourami_Albedo.png 複製到 Assets/_Project/Art/Models/Fish/PearlGourami 後，執行 Unity `Aquarium/Setup/Import Pearl Gourami and Neon Tetra`。匯入器會就地更新資產，保留 GUID。

模型數據見 model_stats.json；Unity 動作設定為 FishAnimation_PearlGourami，沿用共用 FishAnimation／Fish Swim。可自行微調游泳節奏、鰭部 flutter，無須重寫 Shader。

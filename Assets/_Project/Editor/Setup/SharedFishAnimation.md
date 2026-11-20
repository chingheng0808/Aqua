# 共用魚類游泳：新魚接入規範

## 已實作

正三角燈與孔雀魚都使用 `FishAnimation → FishMotor → Fish Swim` 的程序式動畫。
部位資料由 `FishMotionBinding` 指向；不必沿用相同骨架名稱、拓樸或動畫片段。
魚群導航提供真實速度、偏航、衝刺、受驚、健康與水流出力；控制器平滑切換懸停、巡航、煞車、轉向與衝刺。
`FishAnimation_Standard.asset` 為一般魚預設，`FishAnimation_LongFins.asset` 為長鰭預設。正三角燈保留原有調校，孔雀魚使用長鰭預設。
重跑設定不覆蓋已有動畫參數或 Binding 引用；重新匯入會更新 Binding 指定的目標網格、材質及 FishProfile 參照。

## 製作新的模型

1. Blender 頭朝 +Y、背朝 +Z、側向 X。模型可有多個網格，但須共用一張圖集與一個材質；先烘焙多材質為同一圖集。必須有 UV。
2. 為每個頂點指定以下語意群組之一；同時有多個群組時採權重最大的群組。所有參與匯出的網格至少要有一個標準部位群組；未標記物件不匯出。

   | 群組名 | 部位 |
   | --- | --- |
   | Body | 魚身 |
   | Dorsal / Anal / Caudal | 背鰭／臀鰭／尾鰭 |
   | PectoralLeft / PectoralRight | 左右胸鰭 |
   | PelvicLeft / PelvicRight | 左右腹鰭 |
   | EyeLeft / EyeRight | 可選獨立眼球 |

3. 每個非 Body 部位建立世界座標根部 Empty：`Pivot_Dorsal`、`Pivot_PectoralLeft` 等。鰭根需加到 `MotionWeight` 群組並設 0，向鰭尖漸增至 1。這個群組存在時，未指定權重的頂點視為 0；不存在時採部位群組權重。眼球需獨立頂點，不會自動從魚身切出。
4. 在專案根目錄匯出，最後參數為全長（含尾鰭）的公尺值：

   ```sh
   blender -b /absolute/path/NewFish.blend -P Assets/_Project/Editor/Setup/ExportFishMotion.py -- /absolute/path/MyAqua/Assets/_Project/Art/Models/Fish/NewFish.motion.json 0.05
   ```

5. Unity 選取輸出的 JSON，執行 `Aquarium/Setup/Create Fish Motion Template`，自動產生 Binding、網格、材質與 FishProfile。材質指定圖集及法線等貼圖；FishProfile 指定實際體長、速度、外觀。若使用既有 FishProfile，可在 Binding 更換引用。
6. 一般魚使用 Standard，長鰭魚使用 LongFins；需客製化時複製動畫設定，再改頻率、擺幅、胸鰭、收折與 flutter。選取 Binding，執行 `Aquarium/Setup/Import Selected Fish Motion Binding`。

這個流程需要一次部位標記，不會自動辨識任意靜態模型。不同部位可缺省，不要求每種魚都有腹鰭或獨立眼球。
使用 +X 朝頭等其他座標的來源，先在 Blender 轉為上述座標；既有正三角燈的專用來源轉接器會輸出相同的 Unity 資料。

## 資料契約

`schemaVersion=1`，Unity 頭 +Z、背 +Y，尺寸為公尺，原點在包圍盒中心；支援舊 fish-kit 的無版本資料。
UV3/TEXCOORD2=(part, weight, finH, id)，UV4=(pivot.xyz, flutterWeight)，UV5=(trailing, rayAngle)。
part: 0 身、1 背、2 臀、3 尾、4 胸、5 腹、6 眼。胸／眼左右以 pivot.x 區分。
鰭根收折受 MotionWeight 控制；尾鰭以連續身體波與細波推進，不使用旗狀飄動。
Forward、Shadow、Depth 使用既有同一變形入口。保留 `_FishKit*` 名稱以相容既有材質，並不要求新魚使用 fish-kit。

## 預覽與重建

- `Aquarium/Setup/Configure Shared Fish Animation`：更新兩種魚與 Binding，保留使用者的預設調校。
- `Aquarium/Setup/Build Shared Fish Animation Preview`：左正三角燈、右孔雀魚，按 Play 觀看同一控制器。
- 14 秒序列：0–2 懸停、2–5 巡航、5–6 減速、6–8 懸停、8–10 左轉、10–12 右轉、12–14 衝刺；狀態標籤反映平滑後的控制器輸出。
- `Aquarium/Capture Shared Fish Animation Preview`：固定步長輸出 168 格至 Screenshots/SharedFishAnimationFrames。
- `Aquarium/Setup/Build Shared Fish Aquarium Preview`：獨立魚缸場景各 6 隻，使用正式 FishMotor/School。預覽的 GameSave 停用，不讀寫玩家存檔。
- 孔雀魚部位資料重建：`blender -b --factory-startup -P Assets/_Project/Editor/Setup/ExportGuppyMotion.py`。舊骨架轉接只在記憶體標記；原 blend 與原作者動畫預覽保留。

## 驗證與範圍

`Aquarium/Validation/Validate Shared Fish Animation`：兩魚種的五種狀態、有限姿態、部位資料、shader，並執行既有控制器與正三角燈 rig 驗證。
`blender -b --factory-startup -P Assets/_Project/Editor/Setup/ValidateFishMotionExport.py`：零／半權重、鏡像繞序與多材質拒絕。

這是一般觀賞魚的共用游泳核心；不含鰻形全身波、魟魚鰭面推進、嘴／鰓呼吸等另一套部位變形。
孔雀魚的舊模型接縫與貼圖外觀保留；本輪不重建美術模型。未做獨立 App 或大量魚群的效能驗收。

孔雀魚共用外觀使用獨立 FishAppearance_GuppyShared，關閉原程序化虹彩與額外鱗片法線以保留既有貼圖；原外觀資產不變。新魚範本建立/匯入整合檢查通過；測試產生的資產已移除。魚缸 Play 約 19.6 秒後 12/12 位置改變，逐魚動作時鐘持續推進。

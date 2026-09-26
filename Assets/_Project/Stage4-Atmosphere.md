# 第四階段：水流與氛圍細節

對應 AQ-35～AQ-39。Unity 6000.6.3f1／URP 17.6.0／Metal。

## 使用方式

- 直接開啟 `Assets/_Project/Scenes/AquariumAtmosphere.unity`，按 Play。
- `Aquarium/Setup/Build Atmosphere Scene`：以 Build Test Scene 的流程從零產生 AquariumAtmosphere.unity，再加入氛圍與 AQ-39 光柱。可重複執行；內容與既有檔案只差 fileID 時保留原檔，不產生 git diff（AQ-43，Build Test Scene 同樣適用）。
- 其他已有 WaterBody 的場景：`Aquarium/Setup/Setup Stage 4 Atmosphere`、`Aquarium/Setup/Setup Light Shafts`，儲存後 Play。兩者每次都刪除並重建各自的根物件、重套材質參數；在 Inspector 調好的數值請寫回 SetupStage4Atmosphere.cs／SetupLightShafts.cs。
- `Aquarium/Validation/Validate Atmosphere`：停止 Play 後執行固定步長驗證。
- `Aquarium/Validation/Validate Fish Motor`：既有單魚運動回歸。
- `Aquarium/Capture Screenshot`：擷取當前 Game 畫面。

Hierarchy 的 Stage4_Atmosphere 包含 WaterFlowField、FilterOutlet、AirStone、Bubbles、SuspendedParticles。FilterOutlet 的本地 +Z 是出水方向；AirStone 固定沿世界 +Y 產生浮升流。兩個設備上的小型幾何僅供識別來源位置。

## 實作與調整

### AQ-35 水流

預設 20×12×12 = 2880 個節點，12 Hz 重建；空間三線性插值、時間線性插值。射流／氣升流周圍有較慢反向外環；各壁面的法向流速淡出至零，合成流速限制在 0.25 m/s。只在初始化、網格解析度改變時配置陣列。網格存在 NativeArray，由 Burst IJobParallelFor 烘焙（AQ-41）：每次烘焙先把來源讀成 `FlowSourceData` 快照，Job 內只做純數學。Editor 內量測：預設解析度 1.43 → 0.04 ms、64³ 134 → 1.7 ms；取樣結果與改寫前最大差 1e-7 m/s。其他 Job 可用 `field.CreateSampler()` 取樣，並以 `field.AddReader(handle)` 登記，流場烘焙／釋放前會先等它完成。

```csharp
// 世界座標、公尺／秒。依位置尋找已啟用的流場；缸外或沒有流場安全回傳零。
Vector3 velocity = Aquarium.Water.WaterFlowField.GetVelocity(worldPosition);
// 已持有特定魚缸的流場時直接取樣：
Vector3 velocityInTank = field.SampleVelocity(worldPosition);
```

API 限主執行緒。這是視覺流速近似，不是不可壓縮流體求解；目前沒有造景障礙物繞流或壓力計算。多缸查詢依世界位置挑選，但既有光學仍沿用單缸限制。來源位置／方向／速度可在 Inspector 調整；新增來源需放進 field 的 Sources。細於網格間距的射流會被平滑，應提高解析度或加寬 Radius。

### AQ-36 氣泡

128 個池槽、預設每秒 18 顆，直徑 1.5～6 mm。浮速隨直徑增加；大於 2.5 mm 才逐漸加入橫向擺動。中心受同一流場平流；抵達水面時轉為擴張淡出的短暫圓環，然後回收，不建立逐粒 GameObject。關閉 AirStone 或把 Speed 設為零會停止新泡，已有氣泡繼續上浮。

氣泡與微粒一樣沒有固定底亮度，亮度與可見度完全由實際燈光決定，關燈後不會自行發光；空槽與破裂完的氣泡以零尺寸送出，不佔 GPU 光柵化。不透明度、顏色、擺動起始直徑／幅度、壁面距離、存活上限、破裂擴張倍數都可在 Inspector 調整。

氣泡是手寫環形高光 billboard，尚非球面折射／流體氣泡；圓環位置依 WaterBody 水位，不追蹤水面 shader 的逐像素漣漪，也不向水面注入物理波紋。長幀的粒子 dt 上限 0.1 秒，以防視覺跳躍。

### AQ-37 微粒與渲染順序

160 顆、直徑 0.4～1 mm，隨水流中點積分並微量沉降；越界循環且邊缘淡出。URP 主光、Forward+ 附加燈、距離衰減與即時陰影決定亮度；沒有環境自發光底值。不透明度、顏色與邊界淡出距離可在 Inspector 調整。粒子很小，近看照亮的區域才明顯。

水中粒子使用專用 `AquaWaterParticles` LightMode 和 Render Graph pass，順序為：水中吸收 → 既有體積光 → 粒子 → 水面 → CopyColor → 玻璃。這樣玻璃折射取樣含有粒子，不會把它們覆蓋掉。需要既有 UnderwaterAbsorptionFeature（由 Configure URP 工具管理）。光束 shader、材質與 Volume 參數未改動。

### AQ-38 魚逆流反應

FishMotor 讀取同一流場，轉為魚的本地流向。逆流時最多微抬頭 7°、增加 45% 擺尾振幅及 1.5 Hz 出力頻率；側流最多側傾 8° 並微彎身體，指數平滑後寫入 MaterialPropertyBlock。Current Response／Reference Speed／Damping、最大俯仰／側傾角、額外擺尾頻率、振幅增益、側彎增益都在 FishMotor 的 Inspector 調整；Current Response = 0 會平滑回復原姿態。

姿態以模擬步的 dt 推進，與 Time.frameCount 無關：單魚由 FishMotor.Simulate 在主執行緒取樣；群游由 FishSchool 在 motion 之後排程 `FishCurrentJob`（Burst、唯讀 Transform），在 Job 內以 `FlowGridSampler` 取樣流場（AQ-40），主執行緒只把結果寫回 FishMotor 再推進 MaterialPropertyBlock。兩條路徑共用 `FishCurrentResponse.Tick`，Validate Atmosphere 逐步比對兩者一致。Editor 內量測：原本 400 條魚主執行緒逐魚查流場約 0.40 ms／幀，已移到工作執行緒。Validate Fish Navigation 的測試水域與場景魚缸同位置，會受場景流場影響，因此該驗證的探針魚將 Current Response 設為 0。

單魚與 FishSchool 都走相同推送入口。導航 Transform、Burst Jobs、泳層、避障與前進速度不變；目前是姿態及擺尾反應，尚未加入水流推動魚的位置或完整趨流導航。ForwardLit／ShadowCaster／DepthOnly 共用姿態變形，位置、法線、切線一起轉。TailBeatFrequency 保持基礎運動頻率；逆流額外出力只加在渲染相位上，不改導航速度狀態。

## AQ-39 光束：噪點半透明光柱

| 項目 | CristianQiu/Unity-URP-Volumetric-Light | 噪點動畫半透明面片 |
| --- | --- | --- |
| 畫面 | 真正體積光取樣，適合可移動鏡頭與光源遮擋 | 可控制光柱形狀與緩慢噪點，側視／穿越時可能看出面片 |
| 陰影 | 套件支援燈光陰影與 cookie | 深度淡出只處理交界，不能當成完整體積遮擋；需另外取樣陰影 |
| 效能 | 隨像素、採樣及燈數增加，須測量 Metal GPU | 預期成本較低，但多層大面積透明仍有 overdraw；尚未實測 |
| 整合 | 有 Unity 6 Render Graph 支援；需和既有水體範圍、吸收、玻璃／水面合成對齊 | 可沿用現有水體邊界與自訂合成次序，不需新增套件 |
| 風險 | 官方已知透明物件混合限制；列出的驗證 API 未包含 Metal，不能假定本機已相容 | 視角與透明排序限制、容易出現貼片感，不能取代真實散射 |

**建議保留已完成 AQ-34 的體積光；兩個新方案中先選噪點面片，作少量藝術性光柱補強。** 現在已具備真正水下體積光和陰影取樣，再引入另一套全畫面霧會增加重複散射與玻璃整合成本。若目標改為完整替換現有光束、追求多燈與自由鏡頭一致性，再獨立驗證外部套件、固定 commit 版本、量測透明交界與 Metal 效能後決定。

**決策（2026-09-26）：採噪點面片，保留 AQ-34 體積光。** 已實作：

- `Aquarium/Setup/Setup Light Shafts`：找出水面上方往下照的 Spot Light，重建場景根物件 `LightShafts` 並重套 `Art/Materials/Atmosphere_LightShafts.mat` 參數。每次執行都刪除重建，重跑結果一致；調好的數值請寫回 SetupLightShafts.cs。
- `LightShafts` 元件：每盞燈 4 根（可調），入水點分佈在燈正下方水面，入射光經 Snell 折射（n = 1.333）後直線延伸到離開水體。顏色 = 燈的線性色 × 強度 × 聚光錐衰減 × 元件 Intensity；關燈、停用元件即消失。只在水體／燈位／參數改變時重建幾何，平常每幀只比對顏色，0 B GC。
- `Aquarium/Light Shafts` shader：沿軸圓柱 billboard（側視不會看到薄邊，沿軸看時淡出）、疊加混合、沿軸流動的兩層值雜訊與邊緣扭動、入水點水面漣漪（與焦散同參數）整根明滅、水深衰減、水面淡入／末端淡出、深度交界淡出、到攝影機的水中吸收、水體外裁切。強度、噪點頻率／速度／對比、衰減、交界距離都在材質上調整。
- 渲染順序：水中吸收 → 體積光 → **光柱**（`AquaLightShafts`，獨立 Render Graph pass「Aquarium Light Shafts」）→ 微粒 → 水面 → CopyColor → 玻璃。AQ-34 體積光的 shader、材質、Volume 參數未改，兩者各自開關、各自調強度。

限制：光柱不取樣陰影，魚游過不會在光柱上留下暗影（AQ-34 體積光仍有陰影）；光柱數量與位置固定，不隨水面波動移動；Editor 內的 Metal 不支援 GPU Recorder，且當時 Editor 未取得焦點無法推進幀，**光柱開／關的 GPU 對照尚未量測**。

來源：[套件官方 README／Requirements／Features／Known limitations](https://github.com/CristianQiu/Unity-URP-Volumetric-Light)，查閱日期 2026-09-26。面片成本及本專案整合建議為工程判斷，非實測數據。

## 驗證紀錄

- Unity C# 編譯、兩個修改／新增 shader 的匯入與 Play 渲染通過，未出現本次功能的 Console error。
- 固定步長 30／60／120 fps：流向、邊界、插值、開關、大小泡浮速、平流、擺動、破裂／回收、微粒循環、逆流／順流／左右側流、停流回正均通過。
- 10000 次流場查詢測得 0 B managed allocation；這不代表整體幀時間或 GPU 效能已驗收。
- 既有 FishMotor 三種步長各 20 秒的回歸驗證通過。
- 示範場景設定重跑不增生物件。Play 中可見氣泡柱、水流偏移與少量微粒；關燈後微粒不再可見。停止所有來源後流速歸零、氣泡耗盡、魚出力平滑回到零；重新啟用後恢復。
- 截圖：`Screenshots/stage4-overview.png`、`stage4-closeup.png`、`stage4-lights-off.png`（依專案規範不納入 Git）。
- 尚未完成 M1 60 fps 的 player build／GPU 量測；魚隻遮擋微粒的細部陰影、長時間視覺品質及光束選型仍待使用者驗收。

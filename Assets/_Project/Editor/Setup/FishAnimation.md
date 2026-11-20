# 共用魚類動畫層

## 架構與範圍

FishSchool／FishMotion 保留導航、速度、避障與群游。FishAnimation 讀取輸入，產生魚身與各鰭的視覺姿態；FishMotor 透過 MaterialPropertyBlock 傳給各 pass 共用的 Shader。

FishProfile.Animation 引用 FishAnimationProfile。具備標準部位資料且指定動畫設定的魚啟用此層，其他魚沿用原本擺尾方式。目前正三角燈與孔雀魚共用此控制器；新魚可透過 FishMotionBinding 與通用 Blender 匯出器接入，詳見 SharedFishAnimation.md。

## 可調整的設定

`Assets/_Project/Data/FishAnimation_HarlequinRasbora.asset`：

- response／speedResponse：姿態與速度濾波反應，1/秒。
- brakingDeceleration：完整煞車展鰭的減速度，體長/秒²。
- steeringRate：完整舵角的偏航角速度，度/秒。只量水平投影，抬頭低頭不會誤觸發轉向。
- bodyEnvelope／wavelength：身體波形；tailFrequency／bodyAmplitude 分別為懸停、巡航、衝刺的尾頻率與振幅倍率。
- pectoralRest／Stroke／Frequency：巡航與懸停的胸鰭開角、划動幅度與頻率。
- brakingSpread：煞車時額外展鰭角度；medianFold／Sway／finSteering：其他鰭的收折、擺動與舵效。
- fineFlutter／flagFlutter／eyeMotion／asymmetry：鰭緣細波、旗狀波動、眼球與左右差異。

魚身振幅仍乘上 FishProfile.WaveAmplitude；導航的物理尺寸與速度依 FishProfile。設定值為遊戲視覺調校起點，不是生物量測資料。

## 動作輸入

實際速度、速度變化、水平偏航、衝刺狀態、受驚程度、健康、水流出力。

減速度由平滑後的速度推估，煞車時胸鰭張開、背／臀鰭減少收折；懸停時維持胸鰭划水並降低身體出力；左右舵角指數平滑；衝刺提高尾頻率與振幅。每魚獨立時鐘與種子，暫停時不推進；不使用 Shader _Time 代替動作時鐘。

嘴與鰓蓋仍沒有獨立幾何，此層不會讓它們開合。這不是 fish-kit 全部掙扎、落地等狀態的完整移植。

## 操作入口

- `Aquarium/Setup/Configure Fish Animation`：為正三角燈補上設定引用，保留已有設定與調整值。
- `Aquarium/Validation/Validate Fish Animation`：固定步長驗證。
- `Aquarium/Capture Fish Animation Preview`：Play 中輸出 96 影格，暫停並固定站位，向正式控制器輸入測試速度及偏航，最後還原場景狀態。

示範影片 `Screenshots/HarlequinRasbora_AnimationStates.mp4`：0–2 秒巡航、2–3 秒煞車、3–5 秒懸停、5–8 秒左右轉向。它展示動畫層，並非導航錄影或即時 FPS 證據。

## 驗證

先觀察 stub 失敗「懸停時胸鰭沒有持續划水」，完成運算後通過：懸停、煞車、左右轉向、純俯仰、垂直方向、30/60/120 fps 固定步長、連續過渡、dt0／NaN、種子差異、1000 步零 GC 配置、健康及逆流反應、衝刺出力。

既有 Validate Fish Motor、rig 資料驗證及清晰預設驗證通過。C# 與 Fish Swim Shader 編譯檢查通過。已由獨立審查者檢查共用層與原系統的界線。

視覺自然度仍待使用者在 Play 中確認；本輪沒有獨立 App 效能驗收或更新 macOS App。

Play 與編輯器腳本重載後，12 隻魚均保有動畫引用、正體型及有限相位／鰭姿態，Console 無錯誤；詳見 Screenshots/FishAnimation_RuntimeValidation.json。

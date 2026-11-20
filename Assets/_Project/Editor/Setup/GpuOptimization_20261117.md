# GPU優化與實際繪製驗證 — 2026-11-17

## 本輪完成

### 魚身合批取得實際證據

Unity6.6已把內部入口移至 `UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerUtility`。原工具查舊namespace，所以回傳0事件；改用新版反射入口，並跨Editor tick等待資料，實際取得整幀104個事件。
12隻魚的魚身 ForwardLit 為兩筆draw，各6 instances；不再只是依材質共用推測合批。另有ShadowCaster為6 instances，部分透明FishFin亦出現3/5個instances的群組，但仍有單隻draw；透明排序使不同鏡位批次可不同。不得將它擴大解讀成所有pass固定只有2 draw。

- 原始證據：[fish_draws.txt](/Users/chingheng/Desktop/MyAqua/Screenshots/GpuOptimization/fish_draws.txt)
- 自動擷取：[fish_batches_capture.txt](/Users/chingheng/Desktop/MyAqua/Screenshots/GpuOptimization/fish_batches_capture.txt)。其中一筆shadow事件 unavailable，沒有將其當0 draw。
- 重跑：Play魚缸、等待場景初始化後，執行 `Aquarium/Validation/Capture Fish GPU Batches`。工具暫停、截取、讀取、結束後還原暫停及停用Frame Debugger；API依Unity版本可能變動。

### 體積光使用獨立預烘圖案

原本每個raymarch step計算兩層3×3 Voronoi，改為兩次貼圖取樣。
底砂仍用512×512 RGHalf，體積光另以256×256 RGHalf烘焙，最多增加約0.25MiB基礎像素儲存。原先試作共用RGBA512，已改成獨立低解析度貼圖，以降低預烘固定成本。
保留體積光半速時間、半銳利度、ripple scale與contrast；不直接套用底砂的時間/亮紋。體積光關閉、對比0或選原算法時不執行額外烘焙。
`UnderwaterVolume.volumetricBakedPattern` 預設true；設false可對照原算法，不改30FPS、主畫面解析度或上採樣品質。參數在同一幀改變時會重新烘焙，支援暫停對照。

GPU讀回驗證：啟用獨立體積光烘焙前後，底砂RG誤差=0；體積光RG為有限0–1值，且與底砂銳利圖案不同。
新圖案採8-cell週期貼圖與雙線性取樣，與原非週期解析式**不是逐像素相同**。同暫停鏡頭的兩張1920×1080截圖，全圖正規化平均絕對差0.007309，最大局部差0.203922；這是畫面差異，不是GPU收益，也不能證明使用者已認可外觀。

- [原算法截圖](/Users/chingheng/Desktop/MyAqua/Screenshots/GpuOptimization/volume_reference.png)
- [預烘算法截圖](/Users/chingheng/Desktop/MyAqua/Screenshots/GpuOptimization/volume_baked.png)
- [資源尺寸](/Users/chingheng/Desktop/MyAqua/Screenshots/GpuOptimization/final_resources.txt)

### 水草空間分塊與全景合併

無陰影植株依20cm世界格分組，仍共用同一GraphicsBuffer。鏡頭只看到部分時，先剔除無交集區塊；完整看見時合成原物種/網格批次，避免全景平白增加draw。
投影植株保留原整批提交，交由Unity處理陰影視錐，不用攝影機視錐刪掉鏡外陰影。成長的量化更新、覆蓋格與魚推擾動保留。

實際同一1002株場景：

| 鏡位 | 提交植株數 | 提交批次 |
| --- | ---: | ---: |
| 全景 | 1002 | 14 |
| 指定近拍 | 552 | 19 |

少提交450株，代價增加5批；這是此鏡位的幾何提交證據，不是所有鏡位固定省45%，也尚未證明GPU耗時同比降低。
原始輸出：[plant_submission.txt](/Users/chingheng/Desktop/MyAqua/Screenshots/GpuOptimization/plant_submission.txt)。

## 驗證

`Aquarium/Validation/Validate GPU Optimization`：

- 體積光未實作時先觀察到RED；實作後Shader檢查通過。
- 兩株無陰影草的小視錐提交2→1；完整視野合回1批且保留2株。
- 投影草不被攝影機剔除；底砂RG保持，體積光貼圖GPU讀回有限且不同銳利度。
- 水草生長、魚instancing合約回歸通過；實際相機渲染與Frame Debugger證據如上。

未取得可靠的逐pass GPU毫秒或瓦數，因此沒有宣稱FPS提高多少、耗電下降多少或降溫幾°C。仍需獨立Player/Metal GPU工具長時間同場景對照。主畫面、透明魚鰭與清晰預設未改成低解析度或不透明裁切。
外觀差異待使用者回到電腦後確認；可透過Volume的volumetricBakedPattern切回原算法。沒有重建獨立App。

驗證完成已停止Play、停止擷取及關閉Frame Debugger。玩家30FPS與背景10FPS設定保留。

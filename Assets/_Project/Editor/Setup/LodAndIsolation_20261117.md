# 無人值守進度：鼠魚LOD與單項量測

## 鼠魚LOD已接入

新增 FishLodProfile / FishMeshLod；FishMotor啟動時為有LOD設定的魚自動掛載。魚種資料已引用 FishLod_Corydoras。
同一MeshFilter/Renderer切換網格，沿用逐魚MPB與材質cache，不使用會遺失動作參數的額外Renderer。

| 層級 | 頂點 | 三角形 | 用途 |
| --- | ---: | ---: | --- |
| LOD0 | 24592 | 45920 | 近拍原網格 |
| LOD1 | 6251 | 10102 | 中距離，三角形約減78% |
| LOD2 | 2678 | 3673 | 遠景，三角形約減92% |

以上是幾何數量，不等於整體耗時或功率同比例下降。
依投影魚高選層，預設畫面高度比例0.12/0.045，15%遲滯避免臨界抖動；近拍可直接跳回原網格。
保留原UV、轉移鰭遮罩、重建切線；網格bounds沿用原模型，避免動作與原物種映射範圍改變。原模型不修改。

Unity已驗證：缺LOD引用先失敗；產生後引用/遮罩/遲滯通過；Play測試確認自動掛載、實際Mesh切換、MPB相位保留及近拍恢復。FishMotor/Instancing相關回歸通過。
對照場景為 Assets/_Project/Scenes/CorydorasLodPreview.unity；外觀截圖 [Corydoras_compare.png](/Users/chingheng/Desktop/MyAqua/Screenshots/FishLod/Corydoras_compare.png)。已由代理目視檢查，最終外觀品質仍待使用者確認。

重建：

1. `Aquarium/Setup/Export Corydoras LOD Source`
2. 專案根目錄執行：

   ```sh
   blender -b --factory-startup -P Assets/_Project/Editor/Setup/GenerateFishLod.py -- Screenshots/FishLod/Corydoras.source.json Assets/_Project/Art/Meshes/CorydorasLod.json
   ```

3. `Aquarium/Setup/Import Corydoras LOD`
4. `Aquarium/Validation/Validate Fish LOD`；Play內另可執行 `Validate Fish LOD (Play Mode)`。
5. `Aquarium/Setup/Build Corydoras LOD Preview` 可重建三層比較場景。

來源模型有更新時須重新產生LOD。這是單一魚種先接入的範例；其他魚種沒有自動套簡化模型。

## 第一輪單項短測已執行

新增 `Aquarium/Validation/Profile Render Isolation (30 FPS, Short)`。
只限Play前景、30FPS；每段15幀暖機＋45幀取樣，基準與關閉體積光/水草提交/障礙交錯測量。
相機Brain暫停，魚仍繼續移動。結束、失焦、離開Play、重編譯均還原所有狀態；不修改正式材質、Volume Profile或存檔。

| 階段 | 幀時間P95 | FishSchool CPU平均 | Plant Submit CPU平均 |
| --- | ---: | ---: | ---: |
| 基準A | 35.09ms | .090ms | .017ms |
| 體積光關閉 | 35.42ms | .090ms | .017ms |
| 基準B | 34.30ms | .128ms | .018ms |
| 水草提交關閉 | 33.86ms | .130ms | .000ms |
| 基準C | 35.22ms | .137ms | .020ms |
| 障礙關閉 | 34.34ms | .093ms | .018ms |
| 基準D | 34.65ms | .151ms | .020ms |

原始輸出：[isolation.txt](/Users/chingheng/Desktop/MyAqua/Screenshots/PerformanceOptimization_20261117/isolation.txt)。12魚、1002株草場景；沒有為此再補滿載。
30FPS等待會掩蓋GPU負載差異，不能因幀時間相近就說體積光免費；主執行緒小差異也不能排除動態魚位置與取樣誤差。
「水草關閉」只提供移除整批提交的成本範圍，不是空間剔除改進；「障礙關閉」會影響路徑，只是診斷，不可當作正式優化。
本輪仍缺有效GPU時間與draw/instance count，無法將GPU合批與三項主要瓶頸標成已實證完成。

還原檢查：1個PlantField重新啟用、28個障礙恢復、暫時Volume已移除、幀率30。測試結束後停止Play。

## 五項清單目前狀態

1. 量測主要問題：前輪已處理。
2. 確定逐幀配置：前輪已處理並測到指定範圍0配置事件。
3. 合批：資料合約已修正，仍缺GPU draw實證。
4. 鼠魚LOD：本輪已實作、接入及機械驗證；外觀待使用者確認。
5. 單項量測：第一輪低負載/低發熱短測已完成；GPU與實際剔除收益仍待後續有效工具/Player量測。

沒有宣稱溫度下降幾°C，也沒有把上述診斷關閉項目留在遊戲中。

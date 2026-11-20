# 效能與降溫優化 — 2026-11-17

## 已套用的行為

依使用者明確選擇「降溫優先，接受30FPS」：

- 遊戲新設定預設30FPS，失焦上限10FPS；原本更低的玩家上限不會被提高。回到前景恢復玩家選擇。
- 已把目前玩家FrameRate偏好及Editor Play上限設成30；既有三個含PlayerGraphicsSettings的場景也更新為30/10。維持原本畫質，不改解析度、反鋸齒、折射或清晰預設。
- 水草擾動Compute重用四元素陣列，仍支援即時更改解析度。
- 水質未累積到積分步長時不再掃魚與造景；即時負荷/評分/平均健康查詢仍讀取當前資料，死魚實際停留時間滿足後仍可在未積分幀移除。
- 魚的外觀常數與貼圖寫入依(來源材質, FishAppearance)共用的衍生材質；逐魚MPB只保留instanced數值，Forward/鰭/深度/陰影使用同一合約。原材質資產不被修改。
- 只停用Motor的死魚保留外觀；整魚停用/刪除、退出Play、重編譯時還原來源並釋放材質。外觀版本更新及移除貼圖時更新共享副本。
- profiling以可還原、可巢狀的幀率租約控制上限，不再與遊戲LateUpdate互相覆寫。新增短時30FPS量測，失焦/退出Play即停止，避免診斷本身持續高負載。
- 執行緒byte配置計數先做正控制，不支援時標為-1與「無法驗證」，不再顯示誤導的0B；本輪動畫及效率驗證使用有正負控制的GC.Alloc事件。

## 量測與回歸

以下為本輪實際Unity結果，不是預估效益：

| 驗證 | 修正前 | 修正後 |
| --- | --- | --- |
| 32次未達積分步長的水質呼叫 | 64個GC.Alloc事件 | 0 |
| 32次GatherInputs | 64個事件 | 0 |
| 32次GatherRatingInputs | 96個事件 | 0 |
| 32次魚推水草Step | 32個事件 | 0 |
| GC.Alloc正控制：32個陣列 | 捕捉32個事件 | 捕捉32個事件 |
| GC.Alloc負控制 | 0 | 0 |
| 魚外觀/MPB合約 | 非instanced常數和貼圖混入MPB，驗證失敗 | 合約通過；12隻魚實際共用2份材質 |
| 降溫設定 | 新預設不是30，驗證失敗 | 前景30、背景10、恢復焦點及停用還原通過 |

穩態微測試只證明上述範圍的配置事件消失，不宣稱整個遊戲零GC，也不把GC.Alloc事件時間當bytes。

短時運行：Apple M3，High，1690×920，12隻魚＋1002株草；暖機30幀、30FPS取120幀。幀時間P50 33.35ms、P95 35.62ms，FishSchool主執行緒平均0.116ms。這是包含限幀等待的幀間隔，不可拿它與上一份不限幀率13.16ms直接比較快慢。焦點事件降到10後，讀到約101.37ms幀間隔，符合背景限速。

相較原本60FPS上限，30FPS在達標時每秒渲染/更新幀數減半；實際功耗不保證同比例降低。沒有宣稱GPU draw數、FPS提升倍數或溫度下降幾°C：目前Frame Debugger工具仍無有效draw事件。

回歸通過：

- Validate Simulation Efficiency：GC正負控制、健康補建、即時增減魚統計、評分只讀、死亡、未積分時清理；擾動解析度4×4×4→8×4×4後新格子有GPU推力。
- Validate Thermal Settings：30/10上限、原本更低上限、焦點恢復、巢狀/提前釋放profiling租約、停用還原。
- Validate Graphics Settings：高畫質預設、畫質分級、設定存取、停用還原。
- Validate Fish Instancing、Fish Motor、Fish Variation、Fish Animation、Fish Skin、Shared Fish Animation。
- Validate Water Quality、Fish Death、Aquarium Rating、Plant Growth。
- 水質原有餵食驗證依賴開啟場景的WaterBody，在純動作預覽場景會失敗；本輪補齊獨立水體fixture，重跑完整水質驗證通過，沒有更改餵食runtime。
- Play停止後共享材質cache為0；沒有留下本輪執行期衍生材質。

證據位於 `Screenshots/PerformanceOptimization_20261117/`：`cooling_30fps.txt`、`runtime_contract.txt`、`optimized.png`。

## 溫度觀察與限制

macOS `pmset -g therm` 沒有提供可用溫度或CPU限速紀錄。ProcessInfo.thermalState 初次為nominal，稍後為fair（輕度熱壓力）；未取得攝氏溫度。短測、編譯、編輯器及其他程序共用主機，這個變化不能用來宣稱優化已降溫或造成升溫。
驗證後已停止Play，避免測試魚缸繼續運行。需要在相同室溫/場景/顯示解析度的獨立App持續觀察，才能確認長時間發熱改善；本輪沒有量測功率、重新建置App或宣稱M1熱驗收完成。

## 操作入口

- 已執行 `Aquarium/Setup/Apply Cooling Defaults`，重跑亦會套用使用者選擇的30FPS偏好。
- 設定面板仍可選30/60/不限幀率；較高上限可能增加工作負載。背景上限可在PlayerGraphicsSettings Inspector調整。
- 短時檢查：在魚缸場景按Play並保持Unity前景，執行 `Aquarium/Validation/Profile Cooling (30 FPS, Short)`；完成/失焦會交還上限。
- 完整無上限滿載工具仍保留，只有明確執行時才借用上限；本輪沒有為對照反覆執行無上限滿載。

## 本輪取捨與後續

先完成不改變近拍幾何/光照的明確浪費清理與限幀。鼠魚LOD、體積光圖案預烘、水草空間剔除與障礙broadphase仍需分別做品質/收益比較，未在此輪盲目改動。
新增最終獨立審查代理遇到使用額度限制，未產生完整獨立審查；由主代理補做生命週期/設定還原/Shader合約閱讀及Unity驗證，不將它標為已獨立審查完成。

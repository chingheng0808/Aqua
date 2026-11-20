# 效能與降溫實作計畫 — 2026-11-17

目標：依使用者選擇，前景預設30FPS、失焦時進一步限速，清除已確認的逐幀浪費並維持清晰畫面。
執行 writing-plans / test-driven-development，獨立CPU與魚渲染任務平行，root整合驗證；不另開worktree以保留目前大量相依未提交資產。

- [x] 先寫並觀察RED：30FPS預設、失焦/恢復、巢狀profiling override及還原；CPU配置/積分語意；instancing完整契約。
- [x] PlayerGraphicsSettings 預設30、背景10（不提高既有更低上限）、可還原profiling override；Editor預覽預設30。保留高畫質、2xMSAA與清晰預設。
- [x] 重用Compute params陣列，水質只在實際積分時收集，保留即時查詢/死亡清理語意。
- [x] 移除魚MPB的非instanced材質常數/貼圖，依來源材質與外觀共用，管理生命週期。
- [x] profiler協調幀率override，GC計數先做正控制；無效時明確標無資料，以GC.Alloc事件驗證當前熱路徑。
- [x] Unity編譯、相關既有驗證、短時30FPS前後對照與背景限速檢查、審查；停止Play結束測試降低發熱。

範圍決策：先做不降低近拍品質且已具證據的改進；鼠魚LOD與體積光圖案重烘需另做美術/GPU對照，避免此輪同時改變造型與光照。
不宣稱已降低幾°C；本機pmset無實際溫度讀值，記錄系統thermalState或可取得的壓力資訊與工作負載，溫度收益需後續持續觀察。

驗證結果：新增驗證先RED後GREEN；相關回歸通過。12魚/1002草短時30FPS測量P50=33.35ms，P95=35.62ms；背景事件上限10、實際間隔約101.37ms；12魚共用2材質、退出Play cache=0。獨立審查代理額度受限，改由root補做人工檢視，限制已列成果文件。

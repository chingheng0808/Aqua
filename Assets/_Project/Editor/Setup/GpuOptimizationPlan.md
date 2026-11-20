# GPU優化實作計畫

- [x] 體積光預烘測試先失敗，再把每步Voronoi改為獨立256 RG貼圖取樣；保留半速時間/半銳利度、尺度與對照開關。
- [x] 水草依空間區塊排序批次，保持同一buffer與陰影提交；用小視錐剔除無陰影批次，保留陰影草交由Unity剔除。
- [x] 量測實際GPU instanced draw事件；工具限制時不捏造draw數。
- [x] Unity編譯、遮罩/光學/水草驗證、固定時間前後截圖與短時30FPS量測；停止Play結束測試。

結果：魚ForwardLit實際兩筆各6 instances；水草全景1002/14、指定近拍552/19；GPU讀回底砂RG不變、體積光RG有限。未宣稱GPU毫秒/功率改善，外觀差異與限制見GpuOptimization_20261117.md。

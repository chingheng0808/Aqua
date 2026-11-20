# 珍珠馬甲與霓虹燈模型交付

## 模型與整合

| 物種 | 全長 | 匯出頂點 | 三角形 | 部位 |
| --- | --- | --- | --- | --- |
| 珍珠馬甲 Trichopodus leerii | 12 cm | 2,545 | 4,757 | 7 種語意、雙眼、成對胸鰭與兩條立體腹鰭觸鬚 |
| 霓虹燈 Paracheirodon innesi | 3.5 cm | 1,901 | 3,385 | 7 種語意、雙眼、成對胸腹鰭；脂鰭歸背鰭語意 |

Blender 來源及 FBX／GLB／motion.json／RGBA 貼圖存於 fish-kit/making/myFish/各物種/model；可重跑腳本為 fish-kit/making/scripts/build_pearl_neon.py。貼圖依使用者提供的照片生成，屬代表性原創外觀。共用 ExportFishMotion、FishAnimation 與 Fish Swim；無逐魚 Animator、無新增 Runtime 更新迴圈。材質採雙面、輪廓 alpha clip 與既有魚鰭透明 pass，啟用 GPU instancing。

霓虹燈沿用既有 FishProfile GUID 及 fish.neon_tetra 商品 ID，使用獨立 Detailed 網格，保留原程序模型。珍珠馬甲已新增 FishProfile、外觀、動畫、Binding 及 fish.pearl_gourami 商品。Build Fish Species 在最後重新套用可用模型；Build Shop Catalog 規格表包含已匯入的珍珠馬甲。實際商店目錄已有兩種魚。正式 AquariumGame 中原有 14 隻霓虹燈的 MeshFilter／Renderer 也已更新，重建遊戲會使用 Profile 新模型。

## Unity 操作

- `Aquarium/Setup/Import Pearl Gourami and Neon Tetra`：重匯入模型及商品，可重跑。
- `Aquarium/Setup/Apply Pearl and Neon Models to Game Scene`：只更新正式遊戲內這兩魚種的網格及材質；匯入選單已自動呼叫。已載入且尚未儲存的正式場景會被拒絕，避免一併保存手動修改。
- `Aquarium/Setup/Build Pearl and Neon Aquarium Preview`：在獨立遊戲場景配置 2 隻珍珠馬甲與 12 隻霓虹燈，保留遊戲的水體、造景、燈光與導航；GameSave 停用。
- `Aquarium/Setup/Build Pearl and Neon Model Preview`：依實際尺寸對照的近觀場景，Play 展示五種共同動作。
- `Aquarium/Capture Pearl and Neon Models`：在近觀場景擷取兩物種側面與斜側面。
- `Aquarium/Capture Pearl and Neon Animation`：可選擇輸出 14 秒、12 FPS 近觀動作影格。本次未執行此批次錄影，避免不必要渲染。
- `Aquarium/Validation/Validate Pearl and Neon Models`：資產、尺寸、部位、Shader、instancing 設定、五種動作與有限值。
- Play 中先 `Aquarium/Validation/Begin Pearl and Neon Runtime Check`，約 30 秒後 `Finish Pearl and Neon Runtime Check`：檢查魚群位移、動畫更新、存檔保護並輸出文字紀錄。

## 已驗證

- Unity 6000.6.3f1 編譯完成；最終 Console 無 error。
- 兩模型的 7 部位、5 動作狀態驗證通過；Blender JSON 座標／法線有限、法線長度約 1，無零面積三角形。
- 最終 Play 測試：31.83 秒內 14/14 魚有 >1 mm 位移，14/14 擺尾相位更新；前景上限為 30 FPS。兩隻大魚從開闊區出發，分別移動約 22.8 cm、14.9 cm。
- 連續兩次匯入商品數保持 20，霓虹燈 GUID 不變；商品重建規格只含一項珍珠馬甲。模型恢復 hook 重跑後驗證通過。
- 正式遊戲場景 14 隻霓虹燈的 MeshFilter 及 Renderer 均與 Profile 新模型一致；場景更新選單重跑後不增加變更。
- 獨立唯讀審查：沒有 P1/P2 問題；核對 GUID、來源與匯入檔案雜湊、部位、法線、三角形、商品去重與 GameSave 保護。
- 截圖在 Screenshots/PearlNeon：各魚 side／angled、models_final、aquarium_final；runtime_validation.txt 是本次實游證據。

## 驗證界線

30 FPS 是已確認的上限設定，並非 GPU 計時、功耗或溫度測量。已檢查 instancing 相容資料與材質開關，本次沒有另做 Frame Debugger 合批量測。清晰渲染與既有降溫設定保留。美術質感、斑紋亮度及游泳節奏仍供使用者確認；未在實際可執行檔與其他硬體上驗收。

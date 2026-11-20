# 正三角燈匯入與遊戲預覽

使用者已授權把製作完成的模型匯入 MyAqua 並觀察遊戲表現。

- 使用既有 FishModelImporter 校正為頭 +Z、背 +Y、0.04 m；以圖集 UV 區域精確標記魚鰭。
- 新建專用 FishProfile、FishAppearance、材質與 Mesh；不覆寫其他魚種。
- FishSwim 加選用貼圖 alpha：預設關閉，新魚開啟；Forward、Shadow、Depth 使用相同裁切。
- 從已儲存 AquariumGame 複製成 HarlequinRasboraPreview，替換魚群；停用預覽場景 GameSave，避免讀寫使用者存檔。
- 建置、驗證與預覽由 Aquarium 選單重跑；保留原 AquariumGame。
- 驗證：初始查詢 source/profile 均不存在；匯入後驗證資產、尺寸、UV2 與材質；重跑檢查 GUID 不變；Play Mode 取兩次位置與擺尾相位確認運動；執行 Capture Screenshot 並檢視新圖；查 Console 編譯與 shader 錯誤。

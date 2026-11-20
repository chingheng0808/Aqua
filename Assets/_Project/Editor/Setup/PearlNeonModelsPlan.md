# 珍珠馬甲與霓虹燈模型計畫

目標：依 fish-kit/making/myFish 中的物種資料與照片製作兩種魚，匯入正式 FishProfile，並在獨立遊戲場景驗證。

架構：Blender 產生有厚度的魚身、獨立魚鰭、眼球與珍珠馬甲絲狀腹鰭，使用單一圖集。沿用 ExportFishMotion.py 的標準頂點群組／pivot 契約與 FishAnimation、Fish Swim，不新增逐魚 Animator。

限制：保留既有 GUID、存檔、清晰渲染設定及前景 30 FPS；預覽關閉 GameSave。新增資產與永久工具放在 Assets/_Project，模型來源放在已授權的 fish-kit。

- [x] 製作兩魚種來源貼圖、可重跑 Blender 模型腳本與 motion.json，檢查尺寸、部位、UV、法線、三角形與 alpha。
- [x] 新增可重跑 Aquarium 匯入工具，保留既有霓虹燈 FishProfile GUID，建立珍珠馬甲商品，維持重建流程的模型參照。
- [x] 建立獨立遊戲預覽與近觀場景，驗證編譯、共同動畫五狀態、魚群實際移動與材質；擷取本次畫面。
- [x] 記錄模型規格、測試結果與待使用者確認的視覺細節；停止 Play Mode。

檢查重點：霓虹燈紅帶僅後半身；珍珠馬甲腹鰭是兩條獨立細絲；雙側紋理不反轉魚頭尾；鰭根固定而鰭緣可動；重跑不產生重複商品或覆寫玩家存檔。

執行紀錄：模型輪廓採三角化後細分，修正早期扇形長鰭重疊造成的零法線；減少魚身環數並收窄尾柄。近觀工具遇到 domain reload 保留 Renderer 而 MPB 為 null，已分別初始化；原症狀失敗後重跑通過。大魚預覽出生點移至開闊上層，第二次 31.83 秒量測 14/14 移動及動畫更新。

結果與操作入口見 PearlNeonModels.md；無 commit/push，保留先前專案變更。

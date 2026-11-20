# 正三角燈模型

學名：Trigonostigma heteromorpha。使用者於 2026-11-16 核准全長 4 公分、擬真銅橙色、寬藍黑三角斑與紅橙半透明魚鰭。

## 交付檔案

- `harlequin_rasbora.blend`：含封裝圖集、模型、三個角度預覽用的攝影機與燈光。
- `harlequin_rasbora.glb`：單一網格、內嵌 PNG、雙面透明材質；只匯出魚，不含預覽燈光與相機。
- `harlequin_rasbora.fbx`：Unity 用的魚網格，請與 `harlequin_rasbora_BaseColor.png` 一起使用。
- `harlequin_rasbora_BaseColor.png`：1024×640 RGBA，包含魚身、眼睛與魚鰭圖集；alpha 用於魚鰭邊界。
- `preview_side.png`、`preview_threequarter.png`、`preview_front.png`：Blender 靜態預覽。
- `model_stats.json`：模型規格。`validation.json`：三種格式重匯入驗證結果。

## 使用注意

- 長度單位為公尺，全長含尾鰭 0.04 m。Blender 原始座標為頭朝 +X、背朝 +Z，原點近魚體中心；FBX 匯出使用 -Z forward / Y up。請在 Unity 依現有 FishModelImporter 校正為頭朝 +Z、背朝 +Y。
- 這是靜態網格，沒有骨架或動畫片段。GLB 保留 fish-kit `_FIN`、`_PIV` 與 `swim` metadata，尚未在 fish-kit.js 註冊此魚種；Unity 需接現有 FishMotor/FishSwim，並處理魚鰭遮罩與材質。
- 未修改 Assets、遊戲商店或魚群資料；尚未經 Unity 匯入、編譯或遊戲畫面驗收。Blender 驗證通過不等於 Unity 渲染驗收通過。
- 在 Unity 先啟用 PNG 的 Alpha Is Transparency；材質需支援雙面與 alpha（alpha clip 或專案魚鰭渲染方案）。需檢查背面、陰影、深度 pass 與尾鰭邊緣。
- 此模型由標準側面圖片推建，左右紋理對稱；正面、背部和腹部為推估形狀與展開貼圖，並非多視角掃描。嘴與鰓蓋未獨立建模，不能直接開合。

## 重建

保留此資料夾在 fish-kit 內的相對位置，執行：

```sh
blender -b --factory-startup -P build_model.py
blender -b --factory-startup -P validate_model.py
```

需要 fish-kit 原始 `making/scripts/fishgen/fishgen.py`、Blender 5.2 與 Blender 內建 numpy；此模型流程不使用 Windows shell、不需要額外 scipy。重跑會覆寫此模型目錄的產物，保留原始參考照片。

## 來源

原始物種筆記與三張參考照片位於上一層；主要外觀參考為 `images/Trigonostigma-heteromorpha.jpg`。用內建 imagegen 重新生成標準側面素材與去鰭配對圖，未直接把原照片或其浮水印貼到模型上。生成提示見 `PROMPTS.md`。模型建置沿用 fish-kit 的 CC0 程式與輪廓／圖集流程。

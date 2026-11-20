# 正三角燈模型 Implementation Plan

> **For agentic workers:** Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** 製作使用者核准的全長 4 公分正三角燈，交付 blend、GLB、FBX、PNG 貼圖與預覽。

**Architecture:** 沿用 fish-kit 魚體輪廓建模與魚鰭圖集流程；新增獨立物種建置入口，保留套件原始程式。使用生成的標準側面素材而非直接重製實拍圖片。

**Tech Stack:** 內建 imagegen、Blender 5.2、Python/numpy、fishgen.py。

**Spec:** 使用者已於對話核准：4 cm、側扁菱形、銅橙底色、銀白腹、寬大藍黑三角斑、紅橙半透明魚鰭與叉尾。此階段交付模型，不修改遊戲商店與魚群系統。

## Global Constraints
- 保留使用者照片、資料和既有資產；不 commit。
- 1 m = 1 Unity unit；總長含尾鰭為 0.04 m。
- 所有輸出與重建入口集中在本 model 目錄。

## Review Focus
- 三角斑形狀與位置；不得變成細線型近似魚種。
- 頭部正面寬度；不得成為平面紙片。
- 魚鰭 alpha 邊界；不得有矩形底色。
- 輸出長度、法線與材質參照。
- FBX 匯入後尺寸和貼圖；以 Blender 重匯入檢查，Unity 視覺仍待遊戲接入驗證。

## Tasks
- [x] 生成並檢查標準側面圖、去鰭圖，保存 prompt 與來源記錄。
- [x] 以獨立入口注入物種設定並執行 fish-kit，檢視輪廓分離圖及預覽。
- [x] 匯出 blend、GLB、FBX、PNG，保留可重跑腳本。
- [x] 重匯入模型驗證長度、三角形、UV、材質及透明貼圖，輸出檢查紀錄與使用說明。

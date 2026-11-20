# 共用魚類動畫層 Implementation Plan

> **For agentic workers:** 使用 superpowers:executing-plans，於本對話逐項執行。

**Goal:** 保留 MyAqua 導航與清晰預設，將正三角燈的動作適配整理為可供各魚種共用的動畫層。
**Architecture:** FishProfile 引用 FishAnimationProfile；FishAnimation 以數值輸入與狀態平滑產生動作姿態；FishMotor 寫入共用 Shader。只有具備 rig metadata 且指定動畫設定的魚啟用新層。
**Tech Stack:** Unity 6.6、ScriptableObject、C# 純運算、URP HLSL、既有 Editor 選單驗證。
**Spec:** 使用者已同意上一則三步方案：共用控制層、每魚種設定、模型部件資料。此次完成正三角燈；其餘魚種需逐種補 rig 後接入。沒有嘴／鰓幾何，不假稱已能開合。

## Global Constraints
- 保留既有未提交變更及玩家存檔；不 commit、不重建原遊戲場景。
- 相位與動作時鐘以 C# dt 推進，暫停不動；Forward／Shadow／Depth 共用變形。
- 不新增測試套件；使用現有 Editor 驗證模式。

## Tasks
- [x] 先建立懸停划水、煞車展鰭、轉向平滑、30/60/120 fps、暫停／種子差異測試並觀察失敗。
- [x] 建立 FishAnimationProfile 與純數值 FishAnimation 控制器，通過固定步長驗證。
- [x] FishMotor 接入速度、實際偏航、衝刺／受驚、健康、水流；Shader 移除魚種動作硬編參數；建立正三角燈設定資產。
- [x] 驗證舊魚維持原路徑、清晰預設、編譯、熱重載與 Play 群游；輸出四種狀態的示範與紀錄。

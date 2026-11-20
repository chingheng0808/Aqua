# Fish-kit 動作補齊

使用者指出只有尾巴自然，詢問 alpha clip、雙面材質與 shader 移植。現況已使用 alpha clip／Cull Off，但先前只有 Unity FishSwim 的擺尾，未搬移 fish-kit 的胸鰭、其他鰭根部與 flutter 行為。

- 保留清晰畫面預設及所有既有未提交變更。
- 從既有 blend 的 _FIN/_PIV 與連通部件匯出精確的 Unity 動作資料，補出原 kit 載入時才計算的 flutter／finH，轉成頭 +Z、背 +Y。獨立來源生成器不覆寫原模型。
- 新魚 Mesh 以原始頂點與 UV 重建，保存 GUID，UV3/4/5 帶部件、根部、權重與 flutter；其餘魚仍走原變形。
- 將 fish-kit 的胸鰭根部旋轉、背／臀／腹鰭擺動與收展、邊緣 flutter、眼球微動與全身波形轉為 URP HLSL。嘴／鰓蓋沒有獨立幾何，此次不假裝已實作。
- C# 每魚累加獨立時鐘，依速度與轉向驅動鰭；共用 Forward/Shadow/Depth 變形，同步法線／切線。
- 驗證：當前 UV3／UV4 與 shader opt-in 均不存在（已觀察 RED）；匯入後驗證 metadata、部件及 root 權重；Unity 編譯；固定身體相位下比較不同鰭時鐘的渲染；Play Mode 觀察並量測幀時間，區分鰭缺動作與實際效能卡頓。

# 製作與驗證記錄

2026-11-16：全部交付完成。

- 內建 imagegen 生成標準側面與去鰭圖，原參考照片未修改。
- 保留 fish-kit 原碼，獨立建置入口注入物種參數；僅寫入 model 目錄。
- 避免小魚胸鰭被固定 1.5 mm 偏移推得過遠，修正為 0.2 mm。
- 胸鰭 base 格式改為兩個基部座標，由原流程取平均。
- Blender glTF 的 AUTO 才會使用來源 PNG，PNG 不是此版合法 enum。
- 匯出時保持圖集絕對路徑，封裝 blend 後才改相對路徑；新建預覽 world。
- 視覺審查後提高眼球細分、調整尾柄漸細和材質粗糙度。
- 以 validate_model.py 重匯入 blend/GLB/FBX，通過尺寸、UV、材質、貼圖透明度及 PNG 內嵌檢查，詳細數值見 validation.json。
- 已檢視側面、斜前方與正面渲染。未經 Unity 遊戲畫面驗收。

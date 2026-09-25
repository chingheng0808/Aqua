# ArtSource

美術資產的**原始檔**（DCC 工具的專案檔），例如 Blender 的 `.blend`、Photoshop 的 `.psd`。

## 為什麼放在 Assets/ 之外

Unity 只 import `Assets/` 底下的東西。原始檔通常比匯出的成品大很多，而且 Unity 完全用不到它們 —— 放在 `Assets/` 裡只會拖慢 import 並灌水專案體積。

放在這裡，Unity 看不到，但 git 有保存。

## 放什麼、不放什麼

**要放**：無法從專案重建的東西。DCC 原始檔、原始掃描、原始錄音。

**不要放**：已經存在於 `Assets/_Project/Art/` 且位元相同的檔案。重複一份只會多佔 LFS 空間。納入前先用 `shasum -a 256` 比對。

## 結構

一個資產一個子資料夾：

```
ArtSource/
  Guppy/
    Guppy.blend        Blender 2.79，孔雀魚模型原始檔
```

## Git LFS

`.gitattributes` 已涵蓋常見的二進位格式（`*.blend`、`*.psd`、`*.fbx`、`*.png` 等），放進來會自動走 LFS。納入新格式前可先確認：

```bash
git check-attr filter -- ArtSource/<你的檔案>
# 應回報 filter: lfs
```

## 目前的內容

### Guppy/Guppy.blend

孔雀魚模型的 Blender 原始檔（2.79 格式，2018 年）。

專案使用的是從它匯出的 `Assets/_Project/Art/Models/Guppy.fbx`，再由選單 `Aquarium/Setup/Import Guppy Fish` 轉成 `Guppy_Mesh.asset`（旋轉軸向為專案慣例的 +Z 朝前）。

**什麼時候會需要動它**：AQ-11 記錄了模型沿長軸的分段數可能不足以讓擺動 shader 產生平滑彎曲。若出現折角，需要在 Blender 補 loop cut 後重新匯出 FBX。

四張貼圖（albedo / normal / AO / gloss）與原始下載位元相同，已存於 `Assets/_Project/Art/Textures/`，此處不重複保存。

# 照片重建的支援範圍（辨識目錄 2026.10.2）

此檔由 Unity 選單 `Aquarium/Setup/Build Recognition Catalog`（或 Build Content）產生，請勿手動修改。
`catalogId` 是 Unity 與辨識服務共用、發布後不可更改的識別碼。

## 直接支援

| catalogId | 名稱 | 類群 | 預設圖層 |
| --- | --- | --- | --- |
| `fish.corydoras` | 青銅鼠魚 | fish.catfish.bottom | — |
| `fish.green_neon` | 綠蓮燈 | fish.tetra.small | — |
| `fish.guppy` | 孔雀魚 | fish.livebearer | — |
| `fish.neon_tetra` | 燈科魚 | fish.tetra.small | — |
| `hardscape.seiryu_stone` | 青龍石 | hardscape.rock | midBack |
| `hardscape.spider_wood` | 杜鵑根 | hardscape.wood.branch | midBack |
| `plant.eleocharis` | 牛毛氈 | plant.carpet | front |
| `plant.java_moss` | 莫絲 | plant.moss | host |
| `plant.pearl_weed` | 珍珠草 | plant.stem.green | mid |
| `plant.rotala` | 紅蝴蝶 | plant.stem.red | mid |
| `plant.vallisneria` | 苦草 | plant.ribbon | back |
| `substrate.aquasoil.dark` | 水草泥（黑） | substrate.soil | — |
| `substrate.sand.light` | 淺色細砂 | substrate.sand | — |

## 以類群通用項目近似

辨識到同類群但目錄中沒有的物種時，標為 `approximate` 並對應到通用項目；重建時以替代素材呈現，套用前列為「替代」。

| catalogId | 名稱 | 替代素材 | 理由 |
| --- | --- | --- | --- |
| `fish.catfish.bottom.generic` | 底棲小型魚（通用） | `fish.corydoras` | 同為貼底活動的小型魚，以青銅鼠魚的底棲行為近似 |
| `fish.livebearer.generic` | 卵胎生魚（通用） | `fish.guppy` | 同為卵胎生的上層魚，以孔雀魚近似 |
| `fish.tetra.small.generic` | 小型燈魚（通用） | `fish.neon_tetra` | 同為 2～5 cm 的群游小型魚，以燈科魚的體型與游法近似 |
| `hardscape.rock.generic` | 石頭（通用） | `hardscape.seiryu_stone` | 以青龍石的佔位網格近似；形狀與顏色可能不同 |
| `hardscape.wood.branch.generic` | 沉木（通用） | `hardscape.spider_wood` | 以杜鵑根的佔位網格近似；形狀可能不同 |
| `plant.carpet.generic` | 前景草皮（通用） | `plant.eleocharis` | 同為鋪滿前景的低矮草皮，以牛毛氈近似 |
| `plant.epiphyte.generic` | 附生水草（通用） | `plant.java_moss` | 目前唯一的附生素材是莫絲；榕、鐵皇冠、辣椒榕暫以莫絲近似 |
| `plant.ribbon.generic` | 帶狀葉水草（通用） | `plant.vallisneria` | 同為帶狀長葉的後景草，以苦草近似 |
| `plant.rosette.generic` | 蓮座型水草（通用） | `plant.vallisneria` | 目前沒有蓮座型的網格，暫以同樣從基部長葉的苦草近似（外觀差異大） |
| `plant.stem.green.generic` | 綠色有莖草（通用） | `plant.pearl_weed` | 同為綠色的有莖草，以珍珠草近似 |
| `plant.stem.red.generic` | 紅色有莖草（通用） | `plant.rotala` | 同為紅色系的有莖草，以紅蝴蝶近似 |

## 不支援

以下內容不會建立到虛擬魚缸；魚與水草標為 `unknown`，玩家必須選擇替代品或忽略。

- 設備：過濾器、燈具、加熱棒、打氣與 CO₂ 設備（MVP 不辨識設備，重建後的魚缸只有附贈的標準燈）
- 無脊椎動物：蝦、螺、螃蟹
- 目錄外、也不屬於上列類群的魚：例如神仙魚、鬥魚、七彩、金魚、大型慈鯛（標為 unknown，由玩家選擇替代或忽略）
- 浮水與挺水植物：浮萍、水芙蓉、挺出水面的植物
- 人工裝飾物：模型、塑膠或絲綢水草、背景貼紙
- 海水缸、珊瑚與活石
- 裸缸（沒有底床）與彩色石等特殊底床（以最接近的底床近似）

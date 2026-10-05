using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Aquarium.Aquascape;
using Aquarium.Editor.Setup;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Recognition;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Recognition
{
    /// <summary>
    /// 照片重建的辨識目錄（AQ-154）：產生底床素材 SubstrateProfile、組出 RecognitionCatalog（具體項目＋類群通用項目），
    /// 並匯出 Services/recognition/catalog/ 下的 catalog-&lt;版本&gt;.json 與 SUPPORTED.md，供辨識服務的提示與 ID 驗證使用。
    ///
    /// 具體項目的 catalogId、類群與外觀描述寫在各自的規格表（BuildFishSpecies／BuildPlantSpecies 的 Catalog、BuildAquascapeAssets），
    /// 這裡只整理成目錄；類群通用項目與底床寫在本檔。catalogId 發布後不可更改；改動目錄內容時把 Version 的序號加一。
    /// 重跑結果一致：資產覆寫並保留 GUID，匯出檔內容相同時不重寫。
    /// </summary>
    public static class BuildRecognitionCatalog
    {
        /// <summary>目錄版本（YYYY.MM.序號）。</summary>
        internal const string Version = "2026.10.1";
        internal const string CatalogPath = "Assets/_Project/Data/Recognition/RecognitionCatalog.asset";
        private const string SubstrateFolder = "Assets/_Project/Data/Substrates";

        /// <summary>repo 根目錄下的辨識服務目錄（Services/ 是 CLAUDE.md 列出的已知例外）。</summary>
        internal static string ExportFolder => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Services", "recognition", "catalog"));
        internal static string ExportJsonPath => Path.Combine(ExportFolder, $"catalog-{Version}.json");
        internal static string SupportedPath => Path.Combine(ExportFolder, "SUPPORTED.md");

        private sealed class SubstrateSpec
        {
            public string File, Name, Id, Group, Description;
            public Color Base, Warm, Underlayer;
            public float Variation, Grain, Bright, Smoothness;
        }

        internal static string SubstratePath(string file) => $"{SubstrateFolder}/{file}.asset";

        // 水草泥的數值與 TestScene_Substrate 材質相同：套用後外觀不變。
        private static readonly SubstrateSpec[] Substrates =
        {
            new SubstrateSpec
            {
                File = "Substrate_AquasoilDark", Name = "水草泥（黑）", Id = "substrate.aquasoil.dark", Group = "substrate.soil",
                Description = "Dark brown to black granular aquarium soil made of small round grains, typical of planted tanks.",
                Base = new Color(0.1f, 0.075f, 0.055f), Warm = new Color(0.24f, 0.16f, 0.1f), Underlayer = new Color(0.26f, 0.19f, 0.13f),
                Variation = 0.45f, Grain = 0.0032f, Bright = 0.06f, Smoothness = 0.08f,
            },
            new SubstrateSpec
            {
                File = "Substrate_SandLight", Name = "淺色細砂", Id = "substrate.sand.light", Group = "substrate.sand",
                Description = "Light beige to white fine sand with a smooth even surface.",
                Base = new Color(0.55f, 0.5f, 0.42f), Warm = new Color(0.62f, 0.55f, 0.45f), Underlayer = new Color(0.5f, 0.45f, 0.38f),
                Variation = 0.3f, Grain = 0.0018f, Bright = 0.12f, Smoothness = 0.15f,
            },
        };

        private sealed class GenericSpec
        {
            public string Id, Name, Group, Description, StandIn, Reason;
            public RecognitionLayer Layer;
        }

        // 類群通用項目：辨識不到確切物種時使用，以同類群的既有素材替代。id 以 .generic 結尾。
        private static readonly GenericSpec[] Generics =
        {
            new GenericSpec
            {
                Id = "fish.tetra.small.generic", Name = "小型燈魚（通用）", Group = "fish.tetra.small", StandIn = "fish.neon_tetra", Layer = RecognitionLayer.Mid,
                Description = "Any small schooling tetra or rasbora (2-5 cm), e.g. cardinal tetra, rummy-nose tetra, ember tetra, harlequin rasbora.",
                Reason = "同為 2～5 cm 的群游小型魚，以燈科魚的體型與游法近似",
            },
            new GenericSpec
            {
                Id = "fish.livebearer.generic", Name = "卵胎生魚（通用）", Group = "fish.livebearer", StandIn = "fish.guppy", Layer = RecognitionLayer.Mid,
                Description = "Any livebearer such as platy, molly, endler or swordtail.",
                Reason = "同為卵胎生的上層魚，以孔雀魚近似",
            },
            new GenericSpec
            {
                Id = "fish.catfish.bottom.generic", Name = "底棲小型魚（通用）", Group = "fish.catfish.bottom", StandIn = "fish.corydoras", Layer = RecognitionLayer.Mid,
                Description = "Any small bottom-dwelling catfish or loach, e.g. other corydoras species, otocinclus, kuhli loach.",
                Reason = "同為貼底活動的小型魚，以青銅鼠魚的底棲行為近似",
            },
            new GenericSpec
            {
                Id = "plant.stem.red.generic", Name = "紅色有莖草（通用）", Group = "plant.stem.red", StandIn = "plant.rotala", Layer = RecognitionLayer.Mid,
                Description = "Any red or pink stem plant, e.g. ludwigia, alternanthera, other rotala species.",
                Reason = "同為紅色系的有莖草，以紅蝴蝶近似",
            },
            new GenericSpec
            {
                Id = "plant.stem.green.generic", Name = "綠色有莖草（通用）", Group = "plant.stem.green", StandIn = "plant.pearl_weed", Layer = RecognitionLayer.Mid,
                Description = "Any green stem plant, e.g. bacopa, hygrophila, limnophila, green ludwigia.",
                Reason = "同為綠色的有莖草，以珍珠草近似",
            },
            new GenericSpec
            {
                Id = "plant.ribbon.generic", Name = "帶狀葉水草（通用）", Group = "plant.ribbon", StandIn = "plant.vallisneria", Layer = RecognitionLayer.Back,
                Description = "Any tall plant with long ribbon or grass-like leaves, e.g. sagittaria subulata, crinum, other vallisneria.",
                Reason = "同為帶狀長葉的後景草，以苦草近似",
            },
            new GenericSpec
            {
                Id = "plant.rosette.generic", Name = "蓮座型水草（通用）", Group = "plant.rosette", StandIn = "plant.vallisneria", Layer = RecognitionLayer.Mid,
                Description = "Rosette plants rooted in the substrate with leaves growing from a central crown, e.g. cryptocoryne, amazon sword.",
                Reason = "目前沒有蓮座型的網格，暫以同樣從基部長葉的苦草近似（外觀差異大）",
            },
            new GenericSpec
            {
                Id = "plant.carpet.generic", Name = "前景草皮（通用）", Group = "plant.carpet", StandIn = "plant.eleocharis", Layer = RecognitionLayer.Front,
                Description = "Any low carpeting foreground plant, e.g. monte carlo, dwarf hairgrass, glossostigma, dwarf sagittaria.",
                Reason = "同為鋪滿前景的低矮草皮，以牛毛氈近似",
            },
            new GenericSpec
            {
                Id = "plant.epiphyte.generic", Name = "附生水草（通用）", Group = "plant.epiphyte", StandIn = "plant.java_moss", Layer = RecognitionLayer.Host,
                Description = "Any plant attached to wood or rock, e.g. anubias, java fern, bucephalandra, other mosses.",
                Reason = "目前唯一的附生素材是莫絲；榕、鐵皇冠、辣椒榕暫以莫絲近似",
            },
            new GenericSpec
            {
                Id = "hardscape.rock.generic", Name = "石頭（通用）", Group = "hardscape.rock", StandIn = BuildAquascapeAssets.RockCatalogId, Layer = RecognitionLayer.MidBack,
                Description = "Any rock or stone, e.g. dragon stone, lava rock, river stones, slate.",
                Reason = "以青龍石的佔位網格近似；形狀與顏色可能不同",
            },
            new GenericSpec
            {
                Id = "hardscape.wood.branch.generic", Name = "沉木（通用）", Group = "hardscape.wood.branch", StandIn = BuildAquascapeAssets.WoodCatalogId, Layer = RecognitionLayer.MidBack,
                Description = "Any driftwood, e.g. manzanita, redmoor, root wood, branchy wood.",
                Reason = "以杜鵑根的佔位網格近似；形狀可能不同",
            },
        };

        /// <summary>目錄中沒有、也沒有適合類群替代的範圍（寫進 SUPPORTED.md，辨識結果標為 unknown 或不輸出）。</summary>
        private static readonly string[] Unsupported =
        {
            "設備：過濾器、燈具、加熱棒、打氣與 CO₂ 設備（MVP 不辨識設備，重建後的魚缸只有附贈的標準燈）",
            "無脊椎動物：蝦、螺、螃蟹",
            "目錄外、也不屬於上列類群的魚：例如神仙魚、鬥魚、七彩、金魚、大型慈鯛（標為 unknown，由玩家選擇替代或忽略）",
            "浮水與挺水植物：浮萍、水芙蓉、挺出水面的植物",
            "人工裝飾物：模型、塑膠或絲綢水草、背景貼紙",
            "海水缸、珊瑚與活石",
            "裸缸（沒有底床）與彩色石等特殊底床（以最接近的底床近似）",
        };

        [MenuItem("Aquarium/Setup/Build Recognition Catalog")]
        public static void Run()
        {
            var substrates = new List<SubstrateProfile>();
            foreach (var spec in Substrates) substrates.Add(SaveSubstrate(spec));

            var entries = new List<RecognitionCatalog.Entry>();
            foreach (var species in BuildFishSpecies.Catalog)
            {
                var profile = AssetDatabase.LoadAssetAtPath<FishProfile>($"{BuildFishSpecies.DataFolder}/{species.FileName}.asset");
                entries.Add(Concrete(profile.Recognition, RecognitionKind.Fish, species.ProductName, profile));
            }
            foreach (var spec in BuildPlantSpecies.Catalog)
            {
                var profile = AssetDatabase.LoadAssetAtPath<PlantProfile>(spec.Path);
                entries.Add(Concrete(profile.Recognition, RecognitionKind.Plant, spec.DisplayName, profile));
            }
            entries.Add(Hardscape("青龍石", BuildAquascapeAssets.RockProfilePath, BuildAquascapeAssets.RockCount));
            entries.Add(Hardscape("杜鵑根", BuildAquascapeAssets.WoodProfilePath, BuildAquascapeAssets.WoodCount));
            foreach (var substrate in substrates)
                entries.Add(Concrete(substrate.Recognition, RecognitionKind.Substrate, substrate.DisplayName, substrate));
            foreach (var generic in Generics)
            {
                RecognitionInfo.TryGetKind(generic.Id, out var kind);
                entries.Add(new RecognitionCatalog.Entry
                {
                    catalogId = generic.Id, kind = kind, displayName = generic.Name, taxonGroup = generic.Group,
                    description = generic.Description, layer = generic.Layer, generic = true,
                    standInId = generic.StandIn, standInReason = generic.Reason,
                });
            }
            entries.Sort((a, b) => string.CompareOrdinal(a.catalogId, b.catalogId));

            var catalog = AssetDatabase.LoadAssetAtPath<RecognitionCatalog>(CatalogPath);
            if (catalog == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CatalogPath));
                catalog = ScriptableObject.CreateInstance<RecognitionCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            catalog.EditorSet(Version, entries.ToArray());
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();

            var written = Export(catalog);
            Debug.Log($"[AQ-154] 辨識目錄 {Version}：{entries.Count} 項（通用項目 {Generics.Length}、底床 {substrates.Count}）→ {CatalogPath}；" +
                      (written ? "已更新匯出檔" : "匯出檔內容相同，未重寫") + $"：{ExportJsonPath}");
        }

        private static RecognitionCatalog.Entry Concrete(RecognitionInfo info, RecognitionKind kind, string name, params Object[] profiles) =>
            new RecognitionCatalog.Entry
            {
                catalogId = info.catalogId, kind = kind, displayName = name, taxonGroup = info.taxonGroup,
                description = info.description, layer = info.layer, profiles = profiles,
            };

        private static RecognitionCatalog.Entry Hardscape(string name, Func<int, string> path, int count)
        {
            var profiles = new Object[count];
            for (var i = 0; i < count; i++) profiles[i] = AssetDatabase.LoadAssetAtPath<HardscapeProfile>(path(i));
            var info = ((HardscapeProfile)profiles[0]).Recognition;
            return Concrete(info, RecognitionKind.Hardscape, name, profiles);
        }

        private static SubstrateProfile SaveSubstrate(SubstrateSpec spec)
        {
            var path = SubstratePath(spec.File);
            var profile = AssetDatabase.LoadAssetAtPath<SubstrateProfile>(path);
            if (profile == null)
            {
                Directory.CreateDirectory(SubstrateFolder);
                profile = ScriptableObject.CreateInstance<SubstrateProfile>();
                AssetDatabase.CreateAsset(profile, path);
            }
            var serialized = new SerializedObject(profile);
            serialized.FindProperty("displayName").stringValue = spec.Name;
            RecognitionAuthoring.Write(serialized, spec.Id, spec.Group, spec.Description, RecognitionLayer.Mid);
            serialized.FindProperty("baseColor").colorValue = spec.Base;
            serialized.FindProperty("warmGrains").colorValue = spec.Warm;
            serialized.FindProperty("colorVariation").floatValue = spec.Variation;
            serialized.FindProperty("grainSize").floatValue = spec.Grain;
            serialized.FindProperty("brightGrains").floatValue = spec.Bright;
            serialized.FindProperty("smoothness").floatValue = spec.Smoothness;
            serialized.FindProperty("underlayerColor").colorValue = spec.Underlayer;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return profile;
        }

        // ------------------------------------------------------------------
        // 匯出
        // ------------------------------------------------------------------

        [Serializable]
        private sealed class ExportFile
        {
            public string catalogVersion;
            public ExportItem[] items;
        }

        [Serializable]
        private sealed class ExportItem
        {
            public string catalogId;
            public string kind;
            public string name;
            public string taxonGroup;
            public string description;
            public string layer;
            public bool generic;
            public string standInId;
            public int variants;
        }

        [MenuItem("Aquarium/Recognition/Export Recognition Catalog")]
        private static void ExportMenu()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<RecognitionCatalog>(CatalogPath);
            if (catalog == null)
            {
                Debug.LogError($"[AQ-154] 找不到 {CatalogPath}，請先執行 Aquarium/Setup/Build Content");
                return;
            }
            var written = Export(catalog);
            Debug.Log($"[AQ-154] 匯出辨識目錄 {catalog.CatalogVersion}：" + (written ? "已更新" : "內容相同，未重寫") + $" {ExportJsonPath}、{SupportedPath}");
        }

        /// <summary>寫出 JSON 與 SUPPORTED.md；回傳是否有檔案內容改變。</summary>
        internal static bool Export(RecognitionCatalog catalog)
        {
            Directory.CreateDirectory(ExportFolder);
            var changed = WriteIfChanged(Path.Combine(ExportFolder, $"catalog-{catalog.CatalogVersion}.json"), ExportJson(catalog));
            changed |= WriteIfChanged(SupportedPath, SupportedMarkdown(catalog));
            return changed;
        }

        /// <summary>匯出的 JSON 內容（驗證用同一個函式比對檔案）。</summary>
        internal static string ExportJson(RecognitionCatalog catalog)
        {
            var items = new List<ExportItem>();
            foreach (var e in catalog.Entries)
                items.Add(new ExportItem
                {
                    catalogId = e.catalogId, kind = e.kind.ToString().ToLowerInvariant(), name = e.displayName, taxonGroup = e.taxonGroup,
                    description = e.description, layer = RecognitionInfo.LayerName(e.layer), generic = e.generic,
                    standInId = e.generic ? e.standInId : string.Empty, variants = e.generic ? 0 : e.profiles.Length,
                });
            var json = JsonUtility.ToJson(new ExportFile { catalogVersion = catalog.CatalogVersion, items = items.ToArray() }, true);
            return json.Replace("\r\n", "\n") + "\n";
        }

        internal static string SupportedMarkdown(RecognitionCatalog catalog)
        {
            var text = new StringBuilder();
            text.Append("# 照片重建的支援範圍（辨識目錄 ").Append(catalog.CatalogVersion).Append("）\n\n");
            text.Append("此檔由 Unity 選單 `Aquarium/Setup/Build Recognition Catalog`（或 Build Content）產生，請勿手動修改。\n");
            text.Append("`catalogId` 是 Unity 與辨識服務共用、發布後不可更改的識別碼。\n\n");
            text.Append("## 直接支援\n\n| catalogId | 名稱 | 類群 | 預設圖層 |\n| --- | --- | --- | --- |\n");
            foreach (var e in catalog.Entries)
                if (!e.generic)
                    text.Append("| `").Append(e.catalogId).Append("` | ").Append(e.displayName).Append(" | ").Append(e.taxonGroup)
                        .Append(" | ").Append(e.kind == RecognitionKind.Fish || e.kind == RecognitionKind.Substrate ? "—" : RecognitionInfo.LayerName(e.layer)).Append(" |\n");
            text.Append("\n## 以類群通用項目近似\n\n辨識到同類群但目錄中沒有的物種時，標為 `approximate` 並對應到通用項目；重建時以替代素材呈現，套用前列為「替代」。\n\n");
            text.Append("| catalogId | 名稱 | 替代素材 | 理由 |\n| --- | --- | --- | --- |\n");
            foreach (var e in catalog.Entries)
                if (e.generic)
                    text.Append("| `").Append(e.catalogId).Append("` | ").Append(e.displayName).Append(" | `").Append(e.standInId).Append("` | ").Append(e.standInReason).Append(" |\n");
            text.Append("\n## 不支援\n\n以下內容不會建立到虛擬魚缸；魚與水草標為 `unknown`，玩家必須選擇替代品或忽略。\n\n");
            foreach (var line in Unsupported) text.Append("- ").Append(line).Append('\n');
            return text.ToString();
        }

        private static bool WriteIfChanged(string path, string content)
        {
            if (File.Exists(path) && File.ReadAllText(path) == content) return false;
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return true;
        }
    }
}

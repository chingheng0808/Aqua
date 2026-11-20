using System.Collections.Generic;
using System.IO;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 產生／覆寫示範商品與商店目錄（AQ-106）：Data/Shop/ 下每個商品一個 ProductDefinition，以及 ShopCatalog。
    /// 與 Build Fish Species 相同：每次重設所有欄位並保留 GUID，重跑結果一致；自己調的數值請另存資產。
    /// 引用的 FishProfile、PlantProfile、HardscapeProfile 不存在時先執行對應的 Build 選單。
    /// </summary>
    public static class BuildShopCatalog
    {
        internal const string DataFolder = "Assets/_Project/Data/Shop";
        internal const string CatalogPath = DataFolder + "/ShopCatalog.asset";
        internal const string EconomyPath = DataFolder + "/EconomySettings.asset";
        /// <summary>起始金錢（AQ-107）：夠買一個過濾器、燈具、幾件造景與一小群魚；平衡在 AQ-117 調整。</summary>
        private const int StartingMoney = 5000;

        /// <summary>一個示範商品的作者值。只填分類用得到的欄位。</summary>
        private sealed class Spec
        {
            public string File;
            public string Id;
            public string Name;
            public string Description;
            public ProductCategory Category;
            public int Price;
            public int Quantity = 1;
            public int MaxOwned;
            public string FishPath;
            public string PlantPath;
            public string[] HardscapePaths = new string[0];
            public EquipmentKind Equipment;
            public int Tier = 1;
            public ConsumableKind Consumable;
            public float Effect = 0.5f;
        }

        private static string[] Paths(System.Func<int, string> path, int count)
        {
            var result = new string[count];
            for (var i = 0; i < count; i++) result[i] = path(i);
            return result;
        }

        // 價格以「元」計；平衡在階段 8 驗收（AQ-117）再調整。
        /// <summary>設備、造景材料與耗材。活體與水草的商品由 Build Fish Species／Build Plant Species 的規格表產生（AQ-137）。</summary>
        private static readonly Spec[] OtherSpecs =
        {
            // 設備：同種只安裝一個。
            new Spec
            {
                File = "Product_FilterBasic", Id = "equipment.filter_basic", Name = "外掛過濾器", Category = ProductCategory.Equipment,
                Description = "基本的過濾與水流，緩慢降低水的混濁。",
                Price = 800, MaxOwned = 1, Equipment = EquipmentKind.Filter, Tier = 1,
            },
            new Spec
            {
                File = "Product_FilterCanister", Id = "equipment.filter_canister", Name = "圓桶過濾器", Category = ProductCategory.Equipment,
                Description = "流量大、過濾效率高，水質長時間保持清澈。",
                Price = 1800, MaxOwned = 1, Equipment = EquipmentKind.Filter, Tier = 2,
            },
            new Spec
            {
                File = "Product_LightStandard", Id = "equipment.light_standard", Name = "標準水族燈", Category = ProductCategory.Equipment,
                Description = "足夠水草生長的亮度；光照越強，藻類也越容易滋生。",
                Price = 1200, MaxOwned = 1, Equipment = EquipmentKind.Light, Tier = 1,
            },
            new Spec
            {
                File = "Product_LightHigh", Id = "equipment.light_high", Name = "高演色水族燈", Category = ProductCategory.Equipment,
                Description = "亮度高、顯色好，水草與魚的顏色更鮮豔，需要更勤於維護。",
                Price = 2500, MaxOwned = 1, Equipment = EquipmentKind.Light, Tier = 2,
            },
            new Spec
            {
                File = "Product_AirStone", Id = "equipment.air_stone", Name = "打氣石", Category = ProductCategory.Equipment,
                Description = "細密的氣泡帶動水流，幫助魚保持健康。",
                Price = 300, MaxOwned = 1, Equipment = EquipmentKind.AirStone, Tier = 1,
            },

            // 造景材料：買一件可擺任一造形。
            new Spec
            {
                File = "Product_SeiryuStone", Id = "hardscape.seiryu_stone", Name = "青龍石", Category = ProductCategory.Hardscape,
                Description = "青灰色、紋理銳利的石頭，常作為造景的主石。",
                Price = 200, MaxOwned = 12, HardscapePaths = Paths(BuildAquascapeAssets.RockProfilePath, BuildAquascapeAssets.RockCount),
            },
            new Spec
            {
                File = "Product_SpiderWood", Id = "hardscape.spider_wood", Name = "杜鵑根", Category = ProductCategory.Hardscape,
                Description = "枝條分岔的沉木，適合綁莫絲；會慢慢釋出單寧讓水偏茶色。",
                Price = 350, MaxOwned = 6, HardscapePaths = Paths(BuildAquascapeAssets.WoodProfilePath, BuildAquascapeAssets.WoodCount),
            },

            // 耗材：數量為使用次數。
            new Spec
            {
                File = "Product_FishFood", Id = "consumable.fish_food", Name = "薄片飼料（20 次）", Category = ProductCategory.Consumable,
                Description = "餵食讓魚保持健康；餵太多會讓水變混濁。",
                // 飼料的效果強度是每次餵的份數（1 = 一天的食量）。
                Price = 80, Quantity = 20, MaxOwned = 200, Consumable = ConsumableKind.FishFood, Effect = 1f,
            },
            new Spec
            {
                File = "Product_ActivatedCarbon", Id = "consumable.activated_carbon", Name = "活性碳（3 次）", Category = ProductCategory.Consumable,
                Description = "吸附單寧，讓茶色的水恢復透明。",
                Price = 150, Quantity = 3, MaxOwned = 30, Consumable = ConsumableKind.ActivatedCarbon, Effect = 0.6f,
            },
            new Spec
            {
                File = "Product_AlgaeRemover", Id = "consumable.algae_remover", Name = "除藻劑（5 次）", Category = ProductCategory.Consumable,
                Description = "抑制藻類，讓偏綠的水慢慢變清。",
                Price = 200, Quantity = 5, MaxOwned = 50, Consumable = ConsumableKind.AlgaeRemover, Effect = 0.5f,
            },
        };

        /// <summary>所有商品規格：活體（魚的規格表）、水草（水草的規格表）、其他，依此順序排列。</summary>
        private static List<Spec> Specs
        {
            get
            {
                var specs = new List<Spec>();
                foreach (var fish in BuildFishSpecies.Catalog)
                    specs.Add(new Spec
                    {
                        File = fish.ProductFile, Id = fish.ProductId, Name = fish.ProductName, Description = fish.ProductDescription,
                        Category = ProductCategory.Livestock, Price = fish.Price, MaxOwned = fish.MaxOwned,
                        FishPath = $"{BuildFishSpecies.DataFolder}/{fish.FileName}.asset",
                    });
                if (AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_PearlGourami.asset") != null)
                    specs.Add(new Spec { File = "Product_PearlGourami", Id = "fish.pearl_gourami", Name = "珍珠馬甲",
                        Description = "珍珠斑點、黑色側線與長絲狀腹鰭的溫和中上層魚。", Category = ProductCategory.Livestock,
                        Price = 180, MaxOwned = 6, FishPath = "Assets/_Project/Data/FishProfile_PearlGourami.asset" });
                foreach (var plant in BuildPlantSpecies.Catalog)
                    specs.Add(new Spec
                    {
                        File = plant.ProductFile, Id = plant.ProductId, Name = plant.ProductName, Description = plant.ProductDescription,
                        Category = ProductCategory.Plant, Price = plant.Price, Quantity = plant.Quantity, MaxOwned = plant.MaxOwned, PlantPath = plant.Path,
                    });
                specs.AddRange(OtherSpecs);
                return specs;
            }
        }

        [MenuItem("Aquarium/Setup/Build Shop Catalog")]
        public static void Run()
        {
            EnsureDependencies();
            Directory.CreateDirectory(DataFolder);
            AssetDatabase.Refresh();

            var products = new List<ProductDefinition>();
            foreach (var spec in Specs)
                products.Add(Apply(spec));

            var catalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<ShopCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            var serialized = new SerializedObject(catalog);
            var list = serialized.FindProperty("products");
            list.arraySize = products.Count;
            for (var i = 0; i < products.Count; i++)
                list.GetArrayElementAtIndex(i).objectReferenceValue = products[i];
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(catalog);

            var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(EconomyPath);
            if (economy == null)
            {
                economy = ScriptableObject.CreateInstance<EconomySettings>();
                AssetDatabase.CreateAsset(economy, EconomyPath);
            }
            var economySerialized = new SerializedObject(economy);
            economySerialized.FindProperty("startingMoney").intValue = StartingMoney;
            // 新遊戲附贈一盞標準水族燈（AQ-114）：沒有燈缸內太暗；過濾器與打氣石要自己買。
            var starting = economySerialized.FindProperty("startingItems");
            starting.arraySize = 1;
            var light = starting.GetArrayElementAtIndex(0);
            light.FindPropertyRelative("product").objectReferenceValue = products.Find(p => p.Id == "equipment.light_standard");
            light.FindPropertyRelative("count").intValue = 1;
            economySerialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(economy);
            AssetDatabase.SaveAssets();

            var counts = new int[System.Enum.GetValues(typeof(ProductCategory)).Length];
            foreach (var p in products) counts[(int)p.Category]++;
            Debug.Log($"[AQ-106] 商店目錄已產生（{CatalogPath}）：共 {products.Count} 項，" +
                      $"活體 {counts[(int)ProductCategory.Livestock]}、水草 {counts[(int)ProductCategory.Plant]}、設備 {counts[(int)ProductCategory.Equipment]}、" +
                      $"造景材料 {counts[(int)ProductCategory.Hardscape]}、耗材 {counts[(int)ProductCategory.Consumable]}；起始金錢 {StartingMoney}（{EconomyPath}）");
        }

        /// <summary>引用的資料不存在時先產生（只在缺少時執行，避免覆寫使用者調過的數值）。</summary>
        private static void EnsureDependencies()
        {
            foreach (var spec in Specs)
            {
                if (spec.FishPath != null && AssetDatabase.LoadAssetAtPath<FishProfile>(spec.FishPath) == null)
                {
                    BuildFishSpecies.Run();
                    break;
                }
            }
            foreach (var spec in Specs)
                if (spec.PlantPath != null && AssetDatabase.LoadAssetAtPath<PlantProfile>(spec.PlantPath) == null)
                {
                    BuildPlantSpecies.Run();
                    break;
                }
            if (AssetDatabase.LoadAssetAtPath<HardscapeProfile>(BuildAquascapeAssets.WoodProfilePath(BuildAquascapeAssets.WoodCount - 1)) == null)
                BuildAquascapeAssets.Run();
        }

        private static ProductDefinition Apply(Spec spec)
        {
            var path = $"{DataFolder}/{spec.File}.asset";
            var product = AssetDatabase.LoadAssetAtPath<ProductDefinition>(path);
            if (product == null)
            {
                product = ScriptableObject.CreateInstance<ProductDefinition>();
                AssetDatabase.CreateAsset(product, path);
            }
            var serialized = new SerializedObject(product);
            serialized.FindProperty("id").stringValue = spec.Id;
            serialized.FindProperty("displayName").stringValue = spec.Name;
            serialized.FindProperty("description").stringValue = spec.Description;
            serialized.FindProperty("icon").objectReferenceValue = null;
            serialized.FindProperty("category").enumValueIndex = (int)spec.Category;
            serialized.FindProperty("price").intValue = spec.Price;
            serialized.FindProperty("quantityPerPurchase").intValue = spec.Quantity;
            serialized.FindProperty("maxOwned").intValue = spec.MaxOwned;
            // 分類以外的引用一律清空，換分類後不會殘留舊的引用。
            serialized.FindProperty("fish").objectReferenceValue =
                spec.FishPath != null ? AssetDatabase.LoadAssetAtPath<FishProfile>(spec.FishPath) : null;
            serialized.FindProperty("plant").objectReferenceValue =
                spec.PlantPath != null ? AssetDatabase.LoadAssetAtPath<PlantProfile>(spec.PlantPath) : null;
            var variants = serialized.FindProperty("hardscapeVariants");
            variants.arraySize = spec.HardscapePaths.Length;
            for (var i = 0; i < spec.HardscapePaths.Length; i++)
                variants.GetArrayElementAtIndex(i).objectReferenceValue = AssetDatabase.LoadAssetAtPath<HardscapeProfile>(spec.HardscapePaths[i]);
            serialized.FindProperty("equipment").enumValueIndex = (int)spec.Equipment;
            serialized.FindProperty("equipmentTier").intValue = spec.Tier;
            serialized.FindProperty("consumable").enumValueIndex = (int)spec.Consumable;
            serialized.FindProperty("effectStrength").floatValue = spec.Effect;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(product);
            return product;
        }
    }
}

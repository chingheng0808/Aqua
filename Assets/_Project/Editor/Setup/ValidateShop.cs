using System;
using System.Collections.Generic;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 商店資料驗證（AQ-106）：商品 id 格式與唯一性、分類與引用一致、價格與數量、設備等級不重複、
    /// Data/Shop/ 下的商品都在目錄中，以及造景目錄的造景物與水草都有對應商品。
    /// 另以刻意寫錯的暫存商品確認每一種檢查都抓得到錯誤。不更動任何資產。
    /// </summary>
    public static class ValidateShop
    {
        [MenuItem("Aquarium/Validation/Validate Shop")]
        public static void Run()
        {
            var temporary = new List<Object>();
            try
            {
                var catalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
                Require(catalog != null && catalog.Products.Count > 0, "請先執行 Build Shop Catalog");

                var problems = new List<string>();
                Collect(catalog, problems);
                CheckOrphans(catalog, problems);
                CheckAquascapeCoverage(catalog, problems);
                Require(problems.Count == 0, "商店資料有誤：\n  " + string.Join("\n  ", problems));

                foreach (var p in catalog.Products)
                    Require(catalog.TryGet(p.Id, out var found) && found == p, $"以 id 查不到商品 {p.Id}");
                Require(!catalog.TryGet("fish.not_exist", out _) && !catalog.TryGet(null, out _), "不存在的 id 應查不到");

                var detected = ValidateDetection(temporary);

                var counts = new int[Enum.GetValues(typeof(ProductCategory)).Length];
                foreach (var p in catalog.Products) counts[(int)p.Category]++;
                Debug.Log($"[AQ-106] 商店資料驗證通過：{catalog.Products.Count} 項商品（活體 {counts[0]}、水草 {counts[1]}、設備 {counts[2]}、造景材料 {counts[3]}、耗材 {counts[4]}），" +
                          $"id 格式與唯一、分類與引用一致、價格與數量有效、設備等級不重複、Data/Shop/ 沒有目錄外的商品、造景目錄全部有對應商品、以 id 查詢正確；" +
                          $"刻意寫錯的 {detected} 種情況都被抓到。");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                foreach (var o in temporary) Object.DestroyImmediate(o);
            }
        }

        /// <summary>逐項檢查目錄，問題寫入 problems。檢查序列化的原始欄位，才抓得到分類以外殘留的引用。</summary>
        internal static void Collect(ShopCatalog catalog, List<string> problems)
        {
            var ids = new HashSet<string>();
            var equipment = new HashSet<(EquipmentKind, int)>();
            for (var i = 0; i < catalog.Products.Count; i++)
            {
                var product = catalog.Products[i];
                if (product == null)
                {
                    problems.Add($"目錄第 {i} 項是空的");
                    continue;
                }
                var label = $"{product.name}（{product.Id}）";
                if (!ProductDefinition.IsValidId(product.Id)) problems.Add($"{label}：id 格式不正確");
                else if (!ids.Add(product.Id)) problems.Add($"{label}：id 重複");
                if (string.IsNullOrWhiteSpace(product.DisplayName)) problems.Add($"{label}：沒有顯示名稱");

                var serialized = new SerializedObject(product);
                if (serialized.FindProperty("price").intValue <= 0) problems.Add($"{label}：價格必須大於零");
                if (serialized.FindProperty("quantityPerPurchase").intValue < 1) problems.Add($"{label}：每次購買的數量至少 1");
                var max = serialized.FindProperty("maxOwned").intValue;
                if (max > 0 && max < product.QuantityPerPurchase) problems.Add($"{label}：擁有上限小於一次購買的數量，永遠買不了");

                var fish = serialized.FindProperty("fish").objectReferenceValue as FishProfile;
                var plant = serialized.FindProperty("plant").objectReferenceValue as PlantProfile;
                var variants = serialized.FindProperty("hardscapeVariants");
                var category = product.Category;
                if ((category == ProductCategory.Livestock) != (fish != null))
                    problems.Add(category == ProductCategory.Livestock ? $"{label}：活體沒有引用 FishProfile" : $"{label}：非活體卻引用了 FishProfile");
                if ((category == ProductCategory.Plant) != (plant != null))
                    problems.Add(category == ProductCategory.Plant ? $"{label}：水草沒有引用 PlantProfile" : $"{label}：非水草卻引用了 PlantProfile");
                if ((category == ProductCategory.Hardscape) != (variants.arraySize > 0))
                    problems.Add(category == ProductCategory.Hardscape ? $"{label}：造景材料沒有任何造形" : $"{label}：非造景材料卻引用了造形");
                for (var v = 0; v < variants.arraySize; v++)
                    if (variants.GetArrayElementAtIndex(v).objectReferenceValue == null)
                        problems.Add($"{label}：第 {v} 個造形是空的");
                if (category == ProductCategory.Equipment)
                {
                    if (max != 1) problems.Add($"{label}：設備的擁有上限應為 1");
                    if (!equipment.Add((product.Equipment, product.EquipmentTier)))
                        problems.Add($"{label}：{product.Equipment} 等級 {product.EquipmentTier} 重複");
                }
            }
        }

        /// <summary>Data/Shop/ 下的商品都要在目錄中，否則商店看不到、存檔也查不回來。</summary>
        private static void CheckOrphans(ShopCatalog catalog, List<string> problems)
        {
            var listed = new HashSet<ProductDefinition>(catalog.Products);
            foreach (var guid in AssetDatabase.FindAssets("t:ProductDefinition", new[] { BuildShopCatalog.DataFolder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.StartsWith("Assets/")) continue;
                var product = AssetDatabase.LoadAssetAtPath<ProductDefinition>(path);
                if (product != null && !listed.Contains(product)) problems.Add($"{path} 不在商店目錄中");
            }
        }

        /// <summary>造景目錄的每個造景物與水草都要有商品可買（AQ-109 的調色盤依庫存過濾）。</summary>
        private static void CheckAquascapeCoverage(ShopCatalog catalog, List<string> problems)
        {
            var aquascape = AssetDatabase.LoadAssetAtPath<AquascapeCatalog>(BuildAquascapeAssets.CatalogPath);
            if (aquascape == null)
            {
                problems.Add("找不到造景目錄，請先執行 Build Aquascape Assets");
                return;
            }
            var hardscape = new HashSet<HardscapeProfile>();
            var plants = new HashSet<PlantProfile>();
            foreach (var p in catalog.Products)
            {
                if (p == null) continue;
                foreach (var h in p.HardscapeVariants) hardscape.Add(h);
                if (p.Plant != null) plants.Add(p.Plant);
            }
            foreach (var h in aquascape.Hardscape)
                if (h != null && !hardscape.Contains(h)) problems.Add($"造景物 {h.name} 沒有對應的商品");
            foreach (var p in aquascape.Plants)
                if (p != null && !plants.Contains(p)) problems.Add($"水草 {p.name} 沒有對應的商品");
        }

        /// <summary>刻意寫錯的暫存商品，每種錯誤都要被 Collect 抓到。回傳檢查的情況數。</summary>
        private static int ValidateDetection(List<Object> temporary)
        {
            var fish = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_NeonTetra.asset");
            var plant = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.RotalaPath);
            Require(fish != null && plant != null, "找不到示範的魚或水草資料");

            Action<SerializedObject> toEquipment = s =>
            {
                s.FindProperty("category").enumValueIndex = (int)ProductCategory.Equipment;
                s.FindProperty("fish").objectReferenceValue = null;
                s.FindProperty("maxOwned").intValue = 1;
            };
            var cases = new (string expect, Action<ProductDefinition> setup, bool equipmentBaseline)[]
            {
                ("id 格式不正確", p => Edit(p, s => s.FindProperty("id").stringValue = "Fish Neon"), false),
                ("id 重複", p => Edit(p, s => s.FindProperty("id").stringValue = "dup.id"), false),
                // Inspector／SerializedObject 寫入會經過 OnValidate 夾到 1；這裡模擬手改 YAML，直接寫欄位。
                ("價格必須大於零", p => typeof(ProductDefinition)
                    .GetField("price", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .SetValue(p, 0), false),
                ("永遠買不了", p => Edit(p, s => { s.FindProperty("maxOwned").intValue = 2; s.FindProperty("quantityPerPurchase").intValue = 5; }), false),
                ("活體沒有引用 FishProfile", p => Edit(p, s => s.FindProperty("fish").objectReferenceValue = null), false),
                ("非水草卻引用了 PlantProfile", p => Edit(p, s => s.FindProperty("plant").objectReferenceValue = plant), false),
                ("造景材料沒有任何造形", p => Edit(p, s => s.FindProperty("category").enumValueIndex = (int)ProductCategory.Hardscape), false),
                ("等級 1 重複", p => Edit(p, toEquipment), true),
            };

            foreach (var (expect, setup, equipmentBaseline) in cases)
            {
                // 每種情況一個兩項的目錄：第一項是正確的活體（或同等級的設備），第二項套上錯誤。
                var baseline = CreateProduct(temporary, "dup.id", fish);
                if (equipmentBaseline) Edit(baseline, toEquipment);
                var broken = CreateProduct(temporary, "broken.item", fish);
                setup(broken);

                var catalog = ScriptableObject.CreateInstance<ShopCatalog>();
                temporary.Add(catalog);
                var list = new SerializedObject(catalog);
                var products = list.FindProperty("products");
                products.arraySize = 2;
                products.GetArrayElementAtIndex(0).objectReferenceValue = baseline;
                products.GetArrayElementAtIndex(1).objectReferenceValue = broken;
                list.ApplyModifiedPropertiesWithoutUndo();

                var problems = new List<string>();
                Collect(catalog, problems);
                Require(problems.Exists(p => p.Contains(expect)), $"刻意寫錯（{expect}）沒有被抓到；實際：{string.Join("；", problems)}");
            }

            // 正確的兩項目錄不應有任何問題，確認上面的錯誤不是誤報。
            var good = ScriptableObject.CreateInstance<ShopCatalog>();
            temporary.Add(good);
            var goodList = new SerializedObject(good);
            var goodProducts = goodList.FindProperty("products");
            goodProducts.arraySize = 2;
            goodProducts.GetArrayElementAtIndex(0).objectReferenceValue = CreateProduct(temporary, "fish.a", fish);
            goodProducts.GetArrayElementAtIndex(1).objectReferenceValue = CreateProduct(temporary, "fish.b", fish);
            goodList.ApplyModifiedPropertiesWithoutUndo();
            var none = new List<string>();
            Collect(good, none);
            Require(none.Count == 0, "正確的商品被誤報：" + string.Join("；", none));
            return cases.Length;
        }

        private static ProductDefinition CreateProduct(List<Object> temporary, string id, FishProfile fish)
        {
            var product = ScriptableObject.CreateInstance<ProductDefinition>();
            product.name = id;
            temporary.Add(product);
            var serialized = new SerializedObject(product);
            serialized.FindProperty("id").stringValue = id;
            serialized.FindProperty("displayName").stringValue = id;
            serialized.FindProperty("category").enumValueIndex = (int)ProductCategory.Livestock;
            serialized.FindProperty("fish").objectReferenceValue = fish;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return product;
        }

        private static void Edit(Object target, Action<SerializedObject> edit)
        {
            var serialized = new SerializedObject(target);
            edit(serialized);
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-106] " + message);
        }
    }
}

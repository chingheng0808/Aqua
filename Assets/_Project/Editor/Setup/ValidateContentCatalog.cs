using System;
using System.Collections.Generic;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 內容目錄完整性驗證（AQ-137）：專案中的每個 FishProfile、PlantProfile、HardscapeProfile 都有商品；
    /// Profile 的網格、材質、外觀齊全；Data/Shop/ 的每個 ProductDefinition 都在 ShopCatalog 中且 id 唯一、引用正確；
    /// 造景調色盤包含所有水草與造景物；圖鑑項目與商店的活體、水草、設備一致並都能產生詳細資料；
    /// 產生器的規格表（Build Fish Species／Build Plant Species）與資產一致。不更動任何資產。
    /// </summary>
    public static class ValidateContentCatalog
    {
        [MenuItem("Aquarium/Validation/Validate Content Catalog")]
        public static void Run()
        {
            var errors = new List<string>();
            void Check(bool condition, string message)
            {
                if (!condition) errors.Add(message);
            }

            var shop = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
            var aquascape = AssetDatabase.LoadAssetAtPath<AquascapeCatalog>(BuildAquascapeAssets.CatalogPath);
            if (shop == null || aquascape == null)
            {
                Debug.LogError("[AQ-137] 請先執行 Aquarium/Setup/Build Content");
                return;
            }

            // 商品：id 唯一、引用與分類一致、Data/Shop/ 沒有目錄外的商品。
            var ids = new HashSet<string>();
            var fishProducts = new Dictionary<FishProfile, ProductDefinition>();
            var plantProducts = new Dictionary<PlantProfile, ProductDefinition>();
            var hardscapeProducts = new HashSet<HardscapeProfile>();
            foreach (var product in shop.Products)
            {
                Check(product != null, "ShopCatalog 有空的商品欄位");
                if (product == null) continue;
                Check(ids.Add(product.Id), $"商品 id 重複：{product.Id}");
                Check(!string.IsNullOrWhiteSpace(product.DisplayName) && !string.IsNullOrWhiteSpace(product.Description), $"{product.Id} 缺少名稱或說明");
                switch (product.Category)
                {
                    case ProductCategory.Livestock:
                        Check(product.Fish != null, $"{product.Id} 沒有引用 FishProfile");
                        if (product.Fish != null) fishProducts[product.Fish] = product;
                        break;
                    case ProductCategory.Plant:
                        Check(product.Plant != null, $"{product.Id} 沒有引用 PlantProfile");
                        if (product.Plant != null) plantProducts[product.Plant] = product;
                        break;
                    case ProductCategory.Hardscape:
                        Check(product.HardscapeVariants.Length > 0, $"{product.Id} 沒有造景物造形");
                        foreach (var variant in product.HardscapeVariants)
                        {
                            Check(variant != null, $"{product.Id} 有空的造形");
                            if (variant != null) hardscapeProducts.Add(variant);
                        }
                        break;
                }
            }
            var listed = new HashSet<ProductDefinition>(shop.Products);
            foreach (var guid in AssetDatabase.FindAssets("t:ProductDefinition", new[] { BuildShopCatalog.DataFolder }))
            {
                var product = AssetDatabase.LoadAssetAtPath<ProductDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                Check(product != null && listed.Contains(product), $"{AssetDatabase.GUIDToAssetPath(guid)} 不在 ShopCatalog 中");
            }

            // 魚：規格表中的物種與商品引用的 FishProfile 都要有商品與外觀；沒有自己的網格時使用 FishSpawner 的預設網格（Fish_Basic）。
            // 其他 FishProfile（Default、Flock 測試用的 Test_*）不是商店內容，略過。
            var fishCount = 0;
            var skippedFish = 0;
            var tableFish = new HashSet<string>(Array.ConvertAll(BuildFishSpecies.Catalog, spec => spec.FileName));
            var fallbackMesh = AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath) != null &&
                               AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath) != null;
            var fallbackFish = new List<string>();
            foreach (var profile in Load<FishProfile>())
            {
                if (!tableFish.Contains(profile.name) && !fishProducts.ContainsKey(profile))
                {
                    skippedFish++;
                    continue;
                }
                fishCount++;
                Check(fishProducts.ContainsKey(profile), $"{profile.name} 沒有對應的活體商品");
                var ownModel = profile.Mesh != null && profile.Material != null;
                Check(ownModel || fallbackMesh, $"{profile.name} 沒有網格與材質，預設網格 Fish_Basic 也不存在");
                if (!ownModel) fallbackFish.Add(profile.name);
                Check(profile.Appearance != null, $"{profile.name} 缺少外觀（FishAppearance）");
                Check(profile.BodyLength > 0.005f && profile.MinGroupSize >= 1 && profile.MinTankLiters > 0f, $"{profile.name} 的體型或飼養建議不合理");
            }

            // 水草：每個 PlantProfile 都有商品、在調色盤中，網格變體與材質齊全。
            var plantCount = 0;
            var palette = new HashSet<PlantProfile>(aquascape.Plants);
            foreach (var profile in Load<PlantProfile>())
            {
                plantCount++;
                Check(plantProducts.ContainsKey(profile), $"{profile.name} 沒有對應的水草商品");
                Check(palette.Contains(profile), $"{profile.name} 不在造景調色盤（AquascapeCatalog）中");
                Check(profile.VariantCount > 0 && Array.TrueForAll(profile.Variants, m => m != null), $"{profile.name} 的網格變體缺少");
                Check(profile.Material != null && profile.Material.shader != null && profile.Material.shader.name == "Aquarium/Plant", $"{profile.name} 的材質不是 Aquarium/Plant");
                Check(profile.GrowthHours > 0f && profile.MatureHeight > 0f, $"{profile.name} 的生長參數不合理");
            }

            // 造景物：調色盤中的每個造形都有商品。
            foreach (var profile in aquascape.Hardscape)
                Check(profile != null && hardscapeProducts.Contains(profile), $"{(profile != null ? profile.name : "空欄位")} 沒有對應的造景材料商品");

            // 圖鑑：項目 = 活體 + 水草 + 設備，都能產生說明與詳細資料。
            var encyclopediaCount = 0;
            foreach (var product in shop.Products)
            {
                if (product == null || !Encyclopedia.IsEntry(product)) continue;
                encyclopediaCount++;
                Check(!string.IsNullOrWhiteSpace(EncyclopediaUI.Detail(product)), $"{product.Id} 的圖鑑詳細資料是空的");
            }
            var expectedEntries = 0;
            foreach (var product in shop.Products)
                if (product != null && (product.Category == ProductCategory.Livestock || product.Category == ProductCategory.Plant || product.Category == ProductCategory.Equipment))
                    expectedEntries++;
            Check(encyclopediaCount == expectedEntries, $"圖鑑項目 {encyclopediaCount} 與活體、水草、設備商品 {expectedEntries} 不一致");

            // 規格表與資產一致：每一列都產生了 Profile 與商品。
            foreach (var spec in BuildPlantSpecies.Catalog)
            {
                var profile = AssetDatabase.LoadAssetAtPath<PlantProfile>(spec.Path);
                Check(profile != null && profile.DisplayName == spec.DisplayName, $"規格表的 {spec.DisplayName} 沒有產生 PlantProfile，請執行 Build Content");
                Check(shop.TryGet(spec.ProductId, out var product) && product.Plant == profile, $"規格表的 {spec.ProductId} 沒有產生商品，請執行 Build Content");
            }
            foreach (var spec in BuildFishSpecies.Catalog)
            {
                var profile = AssetDatabase.LoadAssetAtPath<FishProfile>($"{BuildFishSpecies.DataFolder}/{spec.FileName}.asset");
                Check(profile != null, $"規格表的 {spec.FileName} 沒有產生 FishProfile，請執行 Build Content");
                Check(shop.TryGet(spec.ProductId, out var product) && product.Fish == profile, $"規格表的 {spec.ProductId} 沒有產生商品，請執行 Build Content");
            }

            if (errors.Count > 0)
            {
                Debug.LogError($"[AQ-137] 內容目錄有 {errors.Count} 個問題：\n" + string.Join("\n", errors));
                return;
            }
            Debug.Log($"[AQ-137] 內容目錄完整性驗證通過：{shop.Products.Count} 項商品 id 唯一且都在目錄中；魚 {fishCount} 種、水草 {plantCount} 種都有商品、網格、材質（魚含外觀" +
                      (fallbackFish.Count > 0 ? $"；{string.Join("、", fallbackFish)} 使用預設網格 Fish_Basic" : string.Empty) + $"，略過 {skippedFish} 個非商品的測試用 FishProfile），" +
                      $"水草都在造景調色盤；{aquascape.Hardscape.Count} 個造景造形都有商品；圖鑑 {encyclopediaCount} 項與商店一致；規格表與資產一致");
        }

        private static IEnumerable<T> Load<T>() where T : UnityEngine.Object
        {
            foreach (var guid in AssetDatabase.FindAssets($"t:{typeof(T).Name}"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.StartsWith("Assets/_Project/Data/")) continue;
                var asset = AssetDatabase.LoadAssetAtPath<T>(path);
                if (asset != null) yield return asset;
            }
        }
    }
}

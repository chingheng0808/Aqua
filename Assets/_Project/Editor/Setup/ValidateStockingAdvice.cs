using System;
using System.Collections.Generic;
using Aquarium.Fish;
using Aquarium.Shop;
using Aquarium.Simulation;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 入缸建議（AQ-134）的驗證：三個物種的飼養資料（群體數、泳層、水量）；群體不足、接近／超過承載量、缸太小、
    /// 咬鰭與長鰭的相容性警告；與水質模型相同的負載計算；商店的「先警告、再按一次才購買」。不動到場景與資產。
    /// </summary>
    public static class ValidateStockingAdvice
    {
        [MenuItem("Aquarium/Validation/Validate Stocking Advice")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行入缸建議驗證。");
                return;
            }
            GameObject root = null;
            FishProfile nipper = null;
            WaterQualityProfile qualityProfile = null;
            try
            {
                var neon = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_NeonTetra.asset");
                var guppy = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_Guppy.asset");
                var cory = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_Corydoras.asset");
                var catalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
                var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath);
                Require(neon != null && guppy != null && cory != null && catalog != null && economy != null, "請先執行 Build Fish Species 與 Build Shop Catalog");
                Require(neon.MinGroupSize == 8 && neon.ActivityZone == FishZone.Middle && guppy.ActivityZone == FishZone.Top &&
                        cory.ActivityZone == FishZone.Bottom && cory.MinGroupSize == 5 && (guppy.Temperament & FishTemperament.LongFinned) != 0,
                    "物種的飼養資料不正確，請重新執行 Build Fish Species");

                StockingAdvice Advise(FishProfile species, int owned, int adding, float load, float tank, params FishProfile[] others) =>
                    StockingAdvisor.Evaluate(new StockingInput
                    {
                        Species = species, Owned = owned, Adding = adding, LoadBefore = load, LoadPerFish = 0.02f, TankLiters = tank, OtherSpecies = others,
                    });
                bool Has(StockingAdvice advice, string text) => advice.Warnings.Exists(w => w.Contains(text));

                // 1. 群體數。
                var lonely = Advise(neon, 0, 1, 0.3f, 160f);
                Require(Has(lonely, "群體不足") && lonely.Summary.Contains("建議 8 條") && lonely.Summary.Contains("中層"), $"燈科魚群體不足應警告：{lonely.Summary}");
                Require(!Advise(neon, 14, 1, 0.3f, 160f).HasWarning, "已有 14 條時不應警告");
                Require(Advise(cory, 0, 1, 0.3f, 160f).Summary.Contains("底層"), "鼠魚應標示底層");

                // 2. 負載。
                Require(!Has(Advise(neon, 14, 1, 0.5f, 160f), "承載量"), "負載 52% 不應警告");
                Require(Has(Advise(neon, 14, 1, 0.74f, 160f), "接近缸的承載量"), "負載 76% 應提醒接近承載量");
                Require(Has(Advise(neon, 14, 1, 0.99f, 160f), "超過缸的承載量"), "負載超過 100% 應警告");

                // 3. 水量。
                Require(Has(Advise(cory, 5, 1, 0.3f, 30f), "缸太小") && !Has(Advise(cory, 5, 1, 0.3f, 160f), "缸太小"), "鼠魚建議 60 公升以上");

                // 4. 相容性：咬鰭的魚與長鰭魚。
                nipper = Object.Instantiate(neon);
                nipper.name = "FishProfile_Nipper";
                var serialized = new SerializedObject(nipper);
                serialized.FindProperty("temperament").intValue = (int)FishTemperament.FinNipper;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Require(Has(Advise(nipper, 14, 1, 0.3f, 160f, guppy), "會咬長鰭魚"), "咬鰭的魚遇到孔雀魚應警告");
                Require(Has(Advise(guppy, 3, 1, 0.3f, 160f, nipper), "容易被"), "孔雀魚遇到咬鰭的魚應警告");
                Require(!Has(Advise(guppy, 3, 1, 0.3f, 160f, neon, cory), "相容性"), "溫和的魚之間不應有相容性警告");

                // 5. 遊戲中的建議與商店的二次確認。
                root = new GameObject("__AQ134Validation") { hideFlags = HideFlags.HideAndDontSave };
                root.transform.position = new Vector3(1100f, 50f, 1100f);
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                var school = root.AddComponent<FishSchool>();
                school.Configure(bounds);
                var spawner = root.AddComponent<FishSpawner>();
                spawner.Configure(school, AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath),
                    AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath));
                var game = root.AddComponent<AquariumGame>();
                game.Configure(catalog, economy, spawner);
                qualityProfile = ScriptableObject.CreateInstance<WaterQualityProfile>();
                var quality = root.AddComponent<WaterQuality>();
                quality.Configure(qualityProfile, null, null, school, null, null);
                game.SetQuality(quality);
                catalog.TryGet("fish.neon_tetra", out var neonProduct);
                var advice = game.StockingAdviceFor(neonProduct);
                var perFish = neon.BodyLength / qualityProfile.referenceBodyLength / qualityProfile.capacity;
                Require(Has(advice, "群體不足") && Mathf.Abs(advice.LoadAfter - perFish * neonProduct.QuantityPerPurchase) < 1e-5f, "遊戲中的建議或負載計算不正確");
                var tankLiters = bounds.WorldBounds.size.x * bounds.WorldBounds.size.y * bounds.WorldBounds.size.z * 1000f;

                var shop = root.AddComponent<ShopUI>();
                shop.Configure(game, null, null);
                game.Wallet.Set(1000);
                Require(!shop.RequestBuy(neonProduct) && game.Wallet.Money == 1000 && school.Count == 0, "有警告時第一次按應只顯示警告");
                Require(shop.RequestBuy(neonProduct) && game.Wallet.Money == 1000 - neonProduct.Price && school.Count == neonProduct.QuantityPerPurchase,
                    "第二次按應購買");
                Require(game.StockingAdviceFor(neonProduct).OwnedAfter == school.Count + neonProduct.QuantityPerPurchase, "買完後的群體數應包含缸中的魚");

                Debug.Log($"[AQ-134] 入缸建議驗證通過：燈科魚 8 條／中層、孔雀魚上層長鰭、鼠魚 5 條／底層／60 公升；群體不足、接近（76%）與超過承載量、缸太小、咬鰭與長鰭的警告與反例；" +
                          $"遊戲中負載與水質模型相同（每條 {perFish * 100f:F2}%）、水量約 {tankLiters:F0} 公升；商店有警告時先提示、再按一次才購買");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                if (root != null)
                {
                    var temporarySchool = root.GetComponent<FishSchool>();
                    if (temporarySchool != null) temporarySchool.ReleaseBuffers();
                    Object.DestroyImmediate(root);
                }
                if (nipper != null) Object.DestroyImmediate(nipper);
                if (qualityProfile != null) Object.DestroyImmediate(qualityProfile);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-134] " + message);
        }
    }
}

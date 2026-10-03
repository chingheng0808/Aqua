using System;
using System.Collections.Generic;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Shop;
using Aquarium.Simulation;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 委託與獎勵（AQ-128）的驗證：在暫時的缸中以記憶體內的委託目錄、固定步長的遊戲時間檢查
    /// 維護、維持水質（中斷後重新計時）、魚群數量、水草數量、期限逾期；完成時提示，獎勵只能領一次、金額正確；
    /// 存檔讀回後狀態保留且不能重複領獎；舊版（沒有委託欄位）的存檔從頭開始。不動到場景、資產與玩家的存檔。
    /// </summary>
    public static class ValidateCommissions
    {
        private const float Step = 0.25f;

        [MenuItem("Aquarium/Validation/Validate Commissions")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行委託驗證。");
                return;
            }
            var temporary = new List<Object>();
            GameObject root = null;
            try
            {
                var shopCatalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
                var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath);
                var rotala = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.RotalaPath);
                Require(shopCatalog != null && economy != null && rotala != null, "請先執行 Build Shop Catalog 與 Build Plant Species");
                shopCatalog.TryGet("fish.neon_tetra", out var neon);

                CommissionDefinition Make(Action<CommissionDefinition> configure)
                {
                    var c = ScriptableObject.CreateInstance<CommissionDefinition>();
                    configure(c);
                    temporary.Add(c);
                    return c;
                }
                var water = Make(c => c.Configure("test.water", "換水", "", CommissionKind.Maintenance, 100, amount: 1, maintenanceAction: "water"));
                var clear = Make(c => c.Configure("test.clear", "清澈", "", CommissionKind.KeepWaterScore, 300, scoreThreshold: 85f, hours: 24f));
                var school = Make(c => c.Configure("test.school", "魚群", "", CommissionKind.SchoolSize, 200, amount: 3, fishProfile: neon.Fish));
                var patch = Make(c => c.Configure("test.patch", "草叢", "", CommissionKind.PlantCount, 150, amount: 5, plantProfile: rotala));
                var rush = Make(c => c.Configure("test.rush", "趕工", "", CommissionKind.KeepTotalScore, 999, scoreThreshold: 0f, hours: 12f, deadline: 6f));
                var catalog = ScriptableObject.CreateInstance<CommissionCatalog>();
                catalog.SetCommissions(new[] { water, clear, school, patch, rush });
                temporary.Add(catalog);

                // 暫時的缸。
                root = new GameObject("__AQ128Validation") { hideFlags = HideFlags.HideAndDontSave };
                root.transform.position = new Vector3(700f, 50f, 700f);
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                var fishSchool = root.AddComponent<FishSchool>();
                fishSchool.Configure(bounds);
                var spawner = root.AddComponent<FishSpawner>();
                spawner.Configure(fishSchool, AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath),
                    AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath));
                var game = root.AddComponent<AquariumGame>();
                game.Configure(shopCatalog, economy, spawner);
                var plants = new GameObject("Plants").AddComponent<PlantField>();
                plants.transform.SetParent(root.transform, false);
                var qualityProfile = ScriptableObject.CreateInstance<WaterQualityProfile>();
                temporary.Add(qualityProfile);
                var quality = root.AddComponent<WaterQuality>();
                quality.Configure(qualityProfile, null, null, fishSchool, plants, null);
                quality.OverrideInputs(new WaterQualityInputs { LightScale = 1f, Filtration = 1f });
                var ratingProfile = ScriptableObject.CreateInstance<AquariumRatingProfile>();
                temporary.Add(ratingProfile);
                var monitor = root.AddComponent<AquariumRatingMonitor>();
                monitor.Configure(ratingProfile, quality);
                var board = root.AddComponent<CommissionBoard>();
                board.Configure(catalog, game, quality, monitor, plants);
                var save = root.AddComponent<GameSave>();
                save.Configure(game, quality, null, null, null, null);
                save.SetCommissions(board);
                var notices = new List<string>();
                game.Notice += notices.Add;

                game.Wallet.Set(1000);
                var expected = 1000;

                void Advance(float hours)
                {
                    for (var t = 0f; t < hours - 1e-4f; t += Step)
                    {
                        quality.AdvanceHours(Step);
                        board.Advance(Step, monitor.Refresh());
                    }
                }

                // 1. 維護：換一次水即完成；獎勵只能領一次。
                quality.ChangeWater(0.3f);
                Require(board.StateOf(water).completed && notices.Exists(n => n.Contains("換水")), "換水後委託應完成並提示");
                Require(board.Claim(water), "完成的委託應能領取");
                expected += water.Reward;
                Require(!board.Claim(water) && game.Wallet.Money == expected, "同一委託不能重複領獎");
                Require(!board.Claim(clear), "未完成的委託不能領取");

                // 2. 維持水質：中斷後重新計時，連續 24 小時才完成。
                quality.State = new WaterQualityState { turbidity = 0.02f, algae = 0.02f };
                Advance(12f);
                Require(board.StateOf(clear).progress >= 11.9f && !board.StateOf(clear).completed, "水質維持中應累計時間");
                quality.State = new WaterQualityState { turbidity = 0.02f, algae = 0.9f, nutrients = 0.6f };
                Advance(Step);
                Require(board.StateOf(clear).progress == 0f, "水質變差時維持時間應歸零");
                quality.State = new WaterQualityState { turbidity = 0.02f, algae = 0.02f };
                Advance(23.5f);
                Require(!board.StateOf(clear).completed, "重新計時後不到 24 小時不應完成");
                Advance(0.75f);
                Require(board.StateOf(clear).completed, $"連續維持 24 小時後應完成（{board.StateOf(clear).progress:F2} h）");
                Require(board.StateOf(rush).expired && !board.StateOf(rush).completed, "超過期限的委託應逾期");
                Require(board.Claim(clear), "水質委託應能領取");
                expected += clear.Reward;

                // 3. 魚群數量：買到 3 條燈科魚。
                for (var i = 0; i < 3; i++)
                {
                    Require(game.Purchase(neon).Succeeded, "買燈科魚失敗");
                    expected -= neon.Price;
                }
                Advance(Step);
                Require(board.StateOf(school).completed, "魚群數量達到時應完成");

                // 4. 水草數量：種 5 株紅蝴蝶（完成但先不領）。
                for (var i = 0; i < 5; i++) plants.Add(rotala, 0, root.transform.position + new Vector3(i * 0.03f, 0f, 0f), 0f, 1f, 0.5f);
                Advance(Step);
                Require(board.StateOf(patch).completed && !board.StateOf(patch).claimed, "水草數量達到時應完成");
                Require(game.Wallet.Money == expected, $"金額不一致（{game.Wallet.Money}，預期 {expected}）");

                // 5. 存檔讀回：已領的不能再領，完成未領的可以領一次。
                var json = JsonUtility.ToJson(save.Capture());
                var data = JsonUtility.FromJson<GameSaveData>(json);
                Require(data.version == GameSaveData.CurrentVersion && data.commissions.Count == 5, "存檔應為目前版本並包含 5 個委託");
                board.Restore(null);
                Require(!board.StateOf(water).claimed, "清除後的委託應從頭開始");
                board.Restore(data.commissions);
                Require(board.StateOf(water).claimed && board.StateOf(clear).claimed && board.StateOf(rush).expired, "讀檔後已領與逾期狀態應保留");
                Require(!board.Claim(water) && !board.Claim(clear), "讀檔後不能重複領獎");
                Require(board.Claim(patch) && !board.Claim(patch), "讀檔後完成未領的委託應能領一次");
                expected += patch.Reward;
                Require(game.Wallet.Money == expected, $"讀檔後的金額不一致（{game.Wallet.Money}，預期 {expected}）");

                // 6. 舊版存檔（版本 1、沒有委託欄位）：照常載入，委託從頭開始。
                var legacy = JsonUtility.FromJson<GameSaveData>(json.Replace("\"commissions\"", "\"unusedCommissions\"").Replace($"\"version\":{GameSaveData.CurrentVersion}", "\"version\":1"));
                Require(legacy != null && legacy.version == 1 && legacy.commissions.Count == 0, "舊版存檔應讀成空的委託清單");
                board.Restore(legacy.commissions);
                Require(!board.StateOf(water).completed && !board.StateOf(water).claimed, "舊版存檔的委託應從頭開始");

                Debug.Log($"[AQ-128] 委託驗證通過：換水、維持水質 24 小時（中斷後重新計時）、魚群 3 條、水草 5 株各自完成並提示；期限 6 小時的委託逾期；" +
                          $"獎勵只能領一次，金額 1000 → {game.Wallet.Money}（含買魚 {3 * neon.Price}）；存檔讀回後已領不能再領、完成未領可領一次；舊版存檔委託從頭開始");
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
                foreach (var item in temporary)
                    if (item != null) Object.DestroyImmediate(item);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-128] " + message);
        }
    }
}

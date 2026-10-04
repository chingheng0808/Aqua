using System;
using System.Collections.Generic;
using System.IO;
using Aquarium.Aquascape;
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
    /// 遊戲存讀檔（AQ-116）的驗證：在一個暫時的缸建立金錢、庫存、魚（含健康）、水質、造景，存成 JSON 後讀回到另一個缸，
    /// 逐項比對；找不到的商品與物種略過並計數；較新的版本不載入。存檔寫在 temporaryCachePath，不動到玩家的存檔、場景與資產。
    /// </summary>
    public static class ValidateGameSave
    {
        private static readonly System.Reflection.MethodInfo MotorAwake =
            typeof(FishMotor).GetMethod("Awake", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        [MenuItem("Aquarium/Validation/Validate Game Save")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行存檔驗證。");
                return;
            }
            var rigs = new List<Rig>();
            var path = Path.Combine(Application.temporaryCachePath, "aq116_validation.json");
            try
            {
                var catalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
                var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath);
                var aquascape = AssetDatabase.LoadAssetAtPath<AquascapeCatalog>(BuildAquascapeAssets.CatalogPath);
                Require(catalog != null && economy != null && aquascape != null, "請先執行 Build Shop Catalog 與 Build Aquascape Assets");
                catalog.TryGet("fish.neon_tetra", out var neon);
                catalog.TryGet("fish.corydoras", out var cory);
                catalog.TryGet("hardscape.seiryu_stone", out var stone);
                catalog.TryGet("plant.rotala", out var rotala);
                catalog.TryGet("equipment.filter_basic", out var filter);

                // 來源缸：買魚、設備、造景材料並擺放、改變水質。
                var a = new Rig(catalog, economy, aquascape, new Vector3(400f, 50f, 400f));
                rigs.Add(a);
                a.Game.Wallet.Set(20000);
                Require(a.Game.Purchase(neon).Succeeded && a.Game.Purchase(neon).Succeeded && a.Game.Purchase(cory).Succeeded, "買魚失敗");
                Require(a.Game.Purchase(filter).Succeeded && a.Game.Purchase(stone).Succeeded && a.Game.Purchase(rotala).Succeeded, "買設備或造景材料失敗");
                var healths = new[] { 0.7f, 0.4f, 0.95f };
                for (var i = 0; i < a.School.Count; i++)
                {
                    MotorAwake.Invoke(a.School.FishAt(i).GetComponent<FishMotor>(), null);
                    a.School.FishAt(i).gameObject.AddComponent<FishHealth>().Value = healths[i];
                }
                var rock = stone.HardscapeVariants[1];
                Require(a.Operations.PlaceHardscape(rock, a.Origin + new Vector3(0.1f, 0f, 0.05f), true, 35f, Vector2.zero, 1.2f) != null, "擺放青龍石失敗");
                for (var i = 0; i < 3; i++) a.Operations.AddPlant(rotala.Plant, i, a.Origin + new Vector3(-0.2f + i * 0.03f, 0f, -0.1f), i * 40f, 1f, 0.2f);
                a.Quality.State = new WaterQualityState { turbidity = 0.21f, algae = 0.33f, tannin = 0.12f, glassDirt = 0.45f, nutrients = 0.18f, hoursSinceFed = 7f, carbonHours = 12f };
                a.Quality.RestoreElapsedHours(123.5);
                var money = a.Game.Wallet.Money;

                // 存檔 → 讀回。
                GameSave.Write(path, a.Save.Capture());
                var data = GameSave.Read(path);
                Require(data != null && data.version == GameSaveData.CurrentVersion, "存檔讀不回來");
                Require(!File.Exists(path + ".tmp"), "暫存檔沒有被替換掉");

                // 目的缸：場景原本有 1 條孔雀魚（示範魚），讀檔後應被取代。
                var b = new Rig(catalog, economy, aquascape, new Vector3(-400f, 50f, -400f));
                rigs.Add(b);
                catalog.TryGet("fish.guppy", out var guppy);
                MotorAwake.Invoke(b.Game.Spawner.Spawn(guppy.Fish, b.Origin, Quaternion.identity, 5).Motor, null);
                var skipped = b.Save.Apply(data);
                Require(skipped == 0, $"讀檔略過了 {skipped} 項");

                Require(b.Game.Wallet.Money == money, $"金錢不一致（{money} → {b.Game.Wallet.Money}）");
                foreach (var pair in a.Game.Inventory.Items)
                    Require(b.Game.Inventory.Count(pair.Key) == pair.Value, $"庫存 {pair.Key} 不一致（{pair.Value} → {b.Game.Inventory.Count(pair.Key)}）");
                Require(b.Game.Inventory.Items.Count == a.Game.Inventory.Items.Count, "庫存項目數不一致");
                Require(b.School.Count == 3 && b.Game.Spawner.CountOf(neon.Fish) == 2 && b.Game.Spawner.CountOf(cory.Fish) == 1 &&
                        b.Game.Spawner.CountOf(guppy.Fish) == 0, $"魚的組成不一致（{b.School.Count} 條）");
                var restoredHealth = new List<float>();
                for (var i = 0; i < b.School.Count; i++) restoredHealth.Add(b.School.FishAt(i).GetComponent<FishHealth>().Value);
                foreach (var h in healths) Require(restoredHealth.Exists(r => Mathf.Abs(r - h) < 1e-5f), $"魚的健康 {h} 沒有還原");
                // 位置相對於缸：存的是世界座標，兩個缸在不同位置，比對與原本相同的世界位置。
                var positionError = 0f;
                for (var i = 0; i < data.fish.Count; i++)
                {
                    var best = float.PositiveInfinity;
                    for (var j = 0; j < b.School.Count; j++) best = Mathf.Min(best, (b.School.FishAt(j).position - data.fish[i].position).magnitude);
                    positionError = Mathf.Max(positionError, best);
                }
                Require(positionError < 1e-4f, $"魚的位置沒有還原（最大誤差 {positionError * 1000f:F2} mm）");
                var w = b.Quality.State;
                Require(Mathf.Approximately(w.turbidity, 0.21f) && Mathf.Approximately(w.algae, 0.33f) && Mathf.Approximately(w.glassDirt, 0.45f) &&
                        Mathf.Approximately(w.hoursSinceFed, 7f) && Mathf.Approximately(w.carbonHours, 12f) && Math.Abs(b.Quality.ElapsedHours - 123.5) < 1e-6,
                    "水質或遊戲時間不一致");
                var hardscape = 0;
                foreach (var item in HardscapeObject.Active)
                    if (item != null && item.transform.IsChildOf(b.HardscapeRoot) && item.Profile == rock) hardscape++;
                Require(hardscape == 1 && b.Field.Count == 3, $"造景不一致（造景物 {hardscape}、水草 {b.Field.Count}）");

                // 缺少的商品與物種：略過並計數，其餘照常載入。
                data.inventory.Add(new GameSaveData.InventoryEntry { id = "product.removed", count = 3 });
                data.fish.Add(new GameSaveData.FishEntry { species = "FishProfile_Removed", position = b.Origin, rotation = Quaternion.identity, seed = 1, health = 1f });
                skipped = b.Save.Apply(data);
                Require(skipped == 2 && b.School.Count == 3 && !b.Game.Inventory.Has("product.removed"), $"缺少的資產應略過 2 項（實際 {skipped}）");

                // 較新的版本不載入。
                data.version = GameSaveData.CurrentVersion + 1;
                GameSave.Write(path, data);
                Require(GameSave.Read(path) == null, "較新版本的存檔不應載入");

                Debug.Log($"[AQ-116] 遊戲存檔驗證通過：金錢 {money}、{a.Game.Inventory.Items.Count} 項庫存、3 條魚（健康與位置）、水質與遊戲時間、" +
                          $"造景 1 件與水草 3 株存成 JSON（{new FileInfo(path).Length / 1024f:F1} KB）後讀回另一個缸逐項一致，示範魚被取代；" +
                          "缺少的商品與物種略過並計數；較新版本不載入");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                foreach (var rig in rigs) rig.Dispose();
                if (File.Exists(path)) File.Delete(path);
            }
        }

        /// <summary>一個暫時的缸：魚群、放魚、水質、造景操作、遊戲狀態與存檔元件。</summary>
        internal sealed class Rig : IDisposable
        {
            public readonly Vector3 Origin;
            public readonly GameObject Root;
            public readonly FishSchool School;
            public readonly AquariumGame Game;
            public readonly WaterQuality Quality;
            public readonly AquascapeOperations Operations;
            public readonly PlantField Field;
            public readonly Transform HardscapeRoot;
            public readonly GameSave Save;
            private readonly WaterQualityProfile profile;

            public Rig(ShopCatalog catalog, EconomySettings economy, AquascapeCatalog aquascape, Vector3 origin)
            {
                Origin = origin;
                Root = new GameObject("__AQ116Validation") { hideFlags = HideFlags.HideAndDontSave };
                Root.transform.position = origin + new Vector3(0f, 0.2f, 0f);
                var bounds = Root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                School = Root.AddComponent<FishSchool>();
                School.Configure(bounds);
                var spawner = Root.AddComponent<FishSpawner>();
                spawner.Configure(School, AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath),
                    AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath));
                Game = Root.AddComponent<AquariumGame>();
                Game.Configure(catalog, economy, spawner);
                profile = ScriptableObject.CreateInstance<WaterQualityProfile>();
                Quality = Root.AddComponent<WaterQuality>();
                Quality.Configure(profile, null, null, School, null, null);
                var fieldObject = new GameObject("Plants");
                fieldObject.transform.SetParent(Root.transform, false);
                Field = fieldObject.AddComponent<PlantField>();
                HardscapeRoot = new GameObject("Hardscape").transform;
                HardscapeRoot.SetParent(Root.transform, false);
                var mode = Root.AddComponent<AquascapeMode>();
                mode.Configure(null, aquascape, null);
                Operations = Root.AddComponent<AquascapeOperations>();
                Operations.Configure(School, HardscapeRoot, Field);
                var history = Root.AddComponent<AquascapeHistory>();
                history.Configure(mode, Operations);
                Save = Root.AddComponent<GameSave>();
                Save.Configure(Game, Quality, null, mode, Operations, history);
            }

            public void Dispose()
            {
                School.ReleaseBuffers();
                Object.DestroyImmediate(Root);
                Object.DestroyImmediate(profile);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-116] " + message);
        }
    }
}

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
    /// 魚的死亡（AQ-122）的驗證：在暫時的缸中買 3 條燈科魚，把水質弄到極差，以固定步長推進遊戲時間：
    /// 健康低於門檻後 deathHours 死亡（時機誤差一步內）、庫存與死亡紀錄同步、魚群槽位一致、零硬夾回；
    /// 死魚翻肚沉底、腐敗增加養分，留置時間與畫面停留時間都到了才移除；健康回到門檻以上會重新計時；
    /// 瀕死時間與死亡紀錄寫進存檔並讀回。不動到場景、資產與玩家的存檔。
    /// </summary>
    public static class ValidateFishDeath
    {
        private const float ChunkHours = 0.25f;
        /// <summary>每推進一個 ChunkHours，死魚前進的實際秒數（模擬時間加速時的畫面）。</summary>
        private const float ChunkSeconds = 0.5f;

        private static readonly System.Reflection.MethodInfo MotorAwake =
            typeof(FishMotor).GetMethod("Awake", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        private static readonly System.Reflection.MethodInfo Simulate =
            typeof(FishSchool).GetMethod("Simulate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        [MenuItem("Aquarium/Validation/Validate Fish Death")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行死亡驗證。");
                return;
            }
            GameObject root = null;
            WaterQualityProfile profile = null;
            var deaths = new List<(string name, double hours)>();
            Action<FishCorpse> onDied = corpse => deaths.Add((corpse.name, corpse.DiedAtHours));
            FishCorpse.Died += onDied;
            try
            {
                var catalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
                var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath);
                Require(catalog != null && economy != null, "請先執行 Build Shop Catalog");
                catalog.TryGet("fish.neon_tetra", out var neon);
                Require(neon != null, "商店目錄沒有燈科魚");

                root = new GameObject("__AQ122Validation") { hideFlags = HideFlags.HideAndDontSave };
                root.transform.position = new Vector3(600f, 50f, 600f);
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                var school = root.AddComponent<FishSchool>();
                school.Configure(bounds);
                var spawner = root.AddComponent<FishSpawner>();
                spawner.Configure(school, AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath),
                    AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath));
                var game = root.AddComponent<AquariumGame>();
                game.Configure(catalog, economy, spawner);
                profile = ScriptableObject.CreateInstance<WaterQualityProfile>();
                var quality = root.AddComponent<WaterQuality>();
                quality.Configure(profile, null, null, school, null, null);
                var save = root.AddComponent<GameSave>();
                save.Configure(game, quality, null, null, null, null);

                game.Wallet.Set(10000);
                for (var i = 0; i < 4; i++) Require(game.Purchase(neon).Succeeded, "買燈科魚失敗");
                var healths = new FishHealth[4];
                for (var i = 0; i < 4; i++)
                {
                    var fish = school.FishAt(i);
                    MotorAwake.Invoke(fish.GetComponent<FishMotor>(), null);
                    healths[i] = fish.gameObject.AddComponent<FishHealth>();
                }
                Require(game.Inventory.Count(neon.Id) == 4 && school.Count == 4, "起始應有 4 條燈科魚");
                var names = new string[4];
                for (var i = 0; i < 4; i++) names[i] = healths[i].name;

                // 極差的水質：健康目標低於死亡門檻。
                var terrible = new WaterQualityState { turbidity = 1f, algae = 1f, nutrients = 1f, tannin = 1f, glassDirt = 1f, hoursSinceFed = 500f };
                var inputs = new WaterQualityInputs { LightScale = 1f };
                quality.OverrideInputs(inputs);
                quality.State = terrible;
                var target = WaterQualityModel.HealthTarget(terrible, inputs, profile);
                Require(target < profile.deathHealth, $"極差水質的健康目標 {target:F2} 沒有低於死亡門檻");

                // 魚 0：已在門檻下，剛開始計時 → 約 24 小時後死亡。魚 1：已累計 20 小時 → 約 4 小時後。
                // 魚 2：健康 1，先要降到門檻以下再過 24 小時。魚 3：之後改善水質，驗證回到門檻以上會重新計時。
                healths[0].Value = 0.04f;
                healths[1].Value = 0.02f;
                healths[1].LowHours = 20f;
                healths[2].Value = 1f;
                healths[3].Value = 0.03f;
                var crossed = new double[4];
                for (var i = 0; i < 4; i++) crossed[i] = healths[i].Value <= profile.deathHealth ? -healths[i].LowHours : double.NaN;

                var elapsed = 0.0;
                FishCorpse watched = null;
                var rolled = false;
                var settled = false;
                var restoredAt = -1.0;
                while (elapsed < 400.0 && deaths.Count < 3)
                {
                    // 10 小時後改善水質：魚 3 的健康回升到門檻以上，計時歸零，之後不再死亡；
                    // 其他三條維持在門檻下（模擬牠們個別生病），驗證計時不受水質改善影響。
                    if (elapsed >= 10.0 && restoredAt < 0.0)
                    {
                        restoredAt = elapsed;
                        quality.State = new WaterQualityState();
                        quality.OverrideInputs(new WaterQualityInputs { LightScale = 1f, Filtration = 1f, Aeration = 1f });
                    }
                    for (var i = 0; i < 3; i++)
                        if (restoredAt >= 0.0 && !healths[i].Dead && healths[i].Value > 0.01f) healths[i].Value = 0.01f;

                    quality.AdvanceHours(ChunkHours);
                    elapsed += ChunkHours;
                    for (var i = 0; i < 4; i++)
                        if (!healths[i].Dead && double.IsNaN(crossed[i]) && healths[i].Value <= profile.deathHealth)
                            crossed[i] = elapsed - ChunkHours;
                    foreach (var corpse in FishCorpse.All)
                        if (corpse != null && corpse.School == school) corpse.Step(ChunkSeconds);
                    if (watched == null)
                        foreach (var corpse in FishCorpse.All)
                            if (corpse != null && corpse.School == school) { watched = corpse; break; }
                    if (watched != null)
                    {
                        rolled |= watched.transform.up.y < -0.8f;
                        settled |= watched.Settled;
                    }

                    // 魚群槽位一致、庫存等於活著的條數、零硬夾回。
                    for (var i = 0; i < school.Count; i++)
                    {
                        var fish = school.FishAt(i);
                        Require(fish != null && fish.GetComponent<FishAgent>().Index == i, "魚群槽位不一致");
                        Require(!fish.GetComponent<FishHealth>().Dead, "死魚仍在魚群中");
                    }
                    Require(game.Inventory.Count(neon.Id) == school.Count, $"庫存 {game.Inventory.Count(neon.Id)} 與缸中活魚 {school.Count} 不一致");
                    for (var frame = 0; frame < 2; frame++) Simulate.Invoke(school, new object[] { 1f / 30f });
                    Require(school.HardClampCount == 0, "死亡後魚群觸發硬夾回");
                }

                Require(deaths.Count == 3, $"應有 3 條魚死亡（實際 {deaths.Count}）");
                var report = "";
                for (var i = 0; i < 3; i++)
                {
                    var record = deaths.Find(d => d.name == names[i]);
                    Require(record.name != null, $"{names[i]} 沒有死亡");
                    Require(!double.IsNaN(crossed[i]), $"{names[i]} 沒有降到門檻以下");
                    var expected = crossed[i] + profile.deathHours;
                    Require(Math.Abs(record.hours - expected) <= ChunkHours + 1e-3, $"{names[i]} 死亡時機 {record.hours:F2} h，預期 {expected:F2} h");
                    report += $"{record.hours:F1} h（預期 {expected:F1}）、";
                }
                Require(!healths[3].Dead && healths[3].LowHours == 0f && healths[3].Value > profile.deathHealth, "水質改善後魚 3 應存活且瀕死時間歸零");
                Require(game.Deaths.Count == 3 && game.Deaths[0].species == neon.Id, "遊戲的死亡紀錄不正確");
                Require(rolled && settled, $"死魚沒有翻肚（{rolled}）或沉到底（{settled}）");
                // 最早死的魚（約 4 小時）已經留置超過 corpseHours、畫面也停留夠久：應已移除；最後死的還在。
                var firstGone = true;
                var lastPresent = false;
                foreach (var corpse in FishCorpse.All)
                {
                    if (corpse == null || corpse.School != school) continue;
                    if (corpse.name == names[1]) firstGone = false;
                    if (corpse.name == names[2]) lastPresent = true;
                }
                Require(firstGone && lastPresent, $"死魚移除的時機不正確（最早的已移除 {firstGone}、最後的還在 {lastPresent}）");

                // 腐敗：一條死魚每小時增加 corpseNutrients 的養分。
                var withCorpse = new WaterQualityState { nutrients = 0.2f };
                var without = withCorpse;
                WaterQualityModel.Step(ref withCorpse, new WaterQualityInputs { Corpses = 1f, LightScale = 1f }, profile, 0f, 1f);
                WaterQualityModel.Step(ref without, new WaterQualityInputs { LightScale = 1f }, profile, 0f, 1f);
                Require(Mathf.Abs(withCorpse.nutrients - without.nutrients - profile.corpseNutrients) < 1e-5f, "死魚沒有增加養分");

                // 死魚留置：只推進遊戲時間、畫面沒有前進時，留置時間到了也不移除（時間加速時仍看得到翻肚沉底）；
                // 畫面也停留夠久之後才移除。
                var corpses = new List<FishCorpse>();
                foreach (var corpse in FishCorpse.All)
                    if (corpse != null && corpse.School == school) corpses.Add(corpse);
                for (var i = 0; i < 40; i++) quality.AdvanceHours(ChunkHours);
                foreach (var corpse in corpses)
                    if (corpse != null && corpse.RealAge < profile.minCorpseSeconds)
                        Require(corpse.HoursInTank >= profile.corpseHours, "死魚的留置時間沒有累計");
                Require(corpses.Exists(c => c != null), "畫面停留不足時不應移除死魚");
                for (var i = 0; i < 60; i++)
                {
                    foreach (var corpse in corpses) if (corpse != null) corpse.Step(ChunkSeconds);
                    quality.AdvanceHours(ChunkHours);
                }
                var remaining = 0;
                foreach (var corpse in FishCorpse.All)
                    if (corpse != null && corpse.School == school) remaining++;
                Require(remaining == 0, $"留置時間到了仍有 {remaining} 條死魚");

                // 存檔：瀕死時間與死亡紀錄寫入並讀回。
                healths[3].LowHours = 7.5f;
                var data = save.Capture();
                Require(data.deaths.Count == 3 && data.fish.Count == 1 && Mathf.Approximately(data.fish[0].lowHours, 7.5f), "存檔沒有寫入死亡紀錄或瀕死時間");
                var json = JsonUtility.ToJson(data);
                var loaded = JsonUtility.FromJson<GameSaveData>(json);
                game.Deaths.Clear();
                save.Apply(loaded);
                Require(game.Deaths.Count == 3 && school.Count == 1, "讀檔後死亡紀錄或魚數不正確");
                Require(Mathf.Approximately(school.FishAt(0).GetComponent<FishHealth>().LowHours, 7.5f), "讀檔後瀕死時間沒有還原");
                var legacy = JsonUtility.FromJson<GameSaveData>(json.Replace("\"lowHours\"", "\"unusedField\"").Replace("\"deaths\"", "\"unusedList\""));
                Require(legacy.deaths != null && legacy.deaths.Count == 0 && legacy.fish[0].lowHours == 0f, "舊存檔（沒有死亡欄位）應讀成空紀錄與 0");

                Debug.Log($"[AQ-122] 死亡驗證通過：健康低於 {profile.deathHealth:F2} 持續 {profile.deathHours:F0} 遊戲小時後死亡，3 條的時機 {report.TrimEnd('、')}；" +
                          $"水質改善的魚瀕死時間歸零並存活；庫存與死亡紀錄同步、魚群槽位一致、零硬夾回；死魚翻肚沉底、每條每小時增加 {profile.corpseNutrients:F3} 養分，" +
                          $"留置 {profile.corpseHours:F0} 遊戲小時且畫面停留 {profile.minCorpseSeconds:F0} 秒後移除；瀕死時間與死亡紀錄寫入存檔並讀回，舊存檔相容");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                FishCorpse.Died -= onDied;
                var corpses = new List<FishCorpse>(FishCorpse.All);
                foreach (var corpse in corpses)
                    if (corpse != null && root != null && corpse.School == root.GetComponent<FishSchool>()) corpse.Remove();
                if (root != null)
                {
                    var temporarySchool = root.GetComponent<FishSchool>();
                    if (temporarySchool != null) temporarySchool.ReleaseBuffers();
                    Object.DestroyImmediate(root);
                }
                if (profile != null) Object.DestroyImmediate(profile);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-122] " + message);
        }
    }
}

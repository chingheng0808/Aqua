using System;
using System.Collections.Generic;
using System.Reflection;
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
    /// 魚隻命名與個體 ID（AQ-126）的驗證：購買的魚有唯一 ID 與入缸時間；暱稱去除空白與控制字元、最多 12 字、空白取消命名；
    /// 存成 JSON 讀回另一個缸後同一條魚保留 ID、暱稱與入缸時間；舊版存檔（沒有 ID）讀回時補發唯一 ID；
    /// 死亡紀錄與提示帶個體 ID 與暱稱。不動到場景、資產與玩家的存檔。
    /// </summary>
    public static class ValidateFishIdentity
    {
        private static readonly MethodInfo MotorAwake = typeof(FishMotor).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance);

        private sealed class Rig : IDisposable
        {
            public readonly GameObject Root;
            public readonly FishSchool School;
            public readonly FishSpawner Spawner;
            public readonly AquariumGame Game;
            public readonly WaterQuality Quality;
            public readonly FishSelection Selection;
            public readonly FishInfoUI Info;
            public readonly GameSave Save;
            private readonly WaterQualityProfile profile;

            public Rig(ShopCatalog catalog, EconomySettings economy, Vector3 origin)
            {
                Root = new GameObject("__AQ126Validation") { hideFlags = HideFlags.HideAndDontSave };
                Root.transform.position = origin;
                var bounds = Root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                School = Root.AddComponent<FishSchool>();
                School.Configure(bounds);
                Spawner = Root.AddComponent<FishSpawner>();
                Spawner.Configure(School, AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath),
                    AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath));
                Game = Root.AddComponent<AquariumGame>();
                Game.Configure(catalog, economy, Spawner);
                profile = ScriptableObject.CreateInstance<WaterQualityProfile>();
                Quality = Root.AddComponent<WaterQuality>();
                Quality.Configure(profile, null, null, School, null, null);
                Game.SetQuality(Quality);
                Selection = Root.AddComponent<FishSelection>();
                Selection.Configure(School);
                Info = Root.AddComponent<FishInfoUI>();
                Info.Configure(Selection, Game, null, null, null);
                Save = Root.AddComponent<GameSave>();
                Save.Configure(Game, Quality, null, null, null, null);
            }

            public FishAgent FindById(string id)
            {
                for (var i = 0; i < School.Count; i++)
                {
                    var agent = School.FishAt(i).GetComponent<FishAgent>();
                    if (agent.IndividualId == id) return agent;
                }
                return null;
            }

            public void Dispose()
            {
                foreach (var corpse in new List<FishCorpse>(FishCorpse.All))
                    if (corpse != null && corpse.transform.IsChildOf(Root.transform)) corpse.Remove();
                School.ReleaseBuffers();
                Object.DestroyImmediate(Root);
                Object.DestroyImmediate(profile);
            }
        }

        [MenuItem("Aquarium/Validation/Validate Fish Identity")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行個體驗證。");
                return;
            }
            var rigs = new List<Rig>();
            try
            {
                var catalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
                var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath);
                Require(catalog != null && economy != null, "請先執行 Build Shop Catalog");
                catalog.TryGet("fish.neon_tetra", out var neon);

                // 暱稱的清理。
                Require(FishAgent.SanitizeNickname("  小藍\n\t ") == "小藍", "暱稱應去除前後空白與控制字元");
                Require(FishAgent.SanitizeNickname("一二三四五六七八九十甲乙丙丁") == "一二三四五六七八九十甲乙", "暱稱最多 12 字");
                Require(FishAgent.SanitizeNickname("   ") == string.Empty, "全空白的暱稱應取消命名");
                Require(FishAgent.SanitizeNickname("魚🐟🐟🐟🐟🐟🐟🐟🐟🐟🐟🐟🐟").Length == "魚🐟🐟🐟🐟🐟🐟🐟🐟🐟🐟🐟".Length, "截斷時不應把 emoji 切成一半");

                var a = new Rig(catalog, economy, new Vector3(900f, 50f, 900f));
                rigs.Add(a);
                a.Quality.RestoreElapsedHours(30.0);
                a.Game.Wallet.Set(10000);
                for (var i = 0; i < 3; i++) Require(a.Game.Purchase(neon).Succeeded, "買燈科魚失敗");
                var demo = a.Spawner.Spawn(neon.Fish, a.Root.transform.position + Vector3.up * 0.2f, Quaternion.identity, 77);
                var ids = new HashSet<string>();
                for (var i = 0; i < a.School.Count; i++)
                {
                    var agent = a.School.FishAt(i).GetComponent<FishAgent>();
                    MotorAwake.Invoke(agent.Motor, null);
                    agent.gameObject.AddComponent<FishHealth>();
                    if (agent == demo)
                    {
                        Require(string.IsNullOrEmpty(agent.IndividualId) && double.IsNaN(agent.EnteredAtHours), "場景原有的魚一開始沒有 ID 與入缸時間");
                        continue;
                    }
                    Require(!string.IsNullOrEmpty(agent.IndividualId) && ids.Add(agent.IndividualId), "購買的魚應有唯一的個體 ID");
                    Require(Math.Abs(agent.EnteredAtHours - 30.0) < 1e-6, $"入缸時間應為購買時的遊戲時間（{agent.EnteredAtHours}）");
                }

                // 命名：資訊卡的 Rename。
                var named = a.School.FishAt(0).GetComponent<FishAgent>();
                a.Selection.Select(named);
                Require(a.Info.Rename("  小藍  ") == "小藍" && named.Nickname == "小藍", "命名失敗");
                a.Selection.Select(demo);
                Require(a.Info.Rename("示範") == "示範" && !string.IsNullOrEmpty(demo.IndividualId), "命名時應為沒有 ID 的魚補發 ID");
                var cleared = a.School.FishAt(1).GetComponent<FishAgent>();
                a.Selection.Select(cleared);
                a.Info.Rename("暫時");
                Require(a.Info.Rename("  ") == string.Empty && cleared.Nickname == string.Empty, "空白應取消命名");

                // 存檔讀回另一個缸。
                var json = JsonUtility.ToJson(a.Save.Capture());
                var data = JsonUtility.FromJson<GameSaveData>(json);
                Require(data.version == GameSaveData.CurrentVersion, "存檔應為目前版本");
                var b = new Rig(catalog, economy, new Vector3(-900f, 50f, -900f));
                rigs.Add(b);
                b.Save.Apply(data);
                Require(b.School.Count == a.School.Count, "讀檔後魚數不一致");
                for (var i = 0; i < a.School.Count; i++)
                {
                    var original = a.School.FishAt(i).GetComponent<FishAgent>();
                    var restored = b.FindById(original.IndividualId);
                    Require(restored != null, $"讀檔後找不到個體 {original.IndividualId}");
                    Require(restored.Nickname == original.Nickname, $"暱稱沒有還原（{original.Nickname} → {restored.Nickname}）");
                    Require(double.IsNaN(original.EnteredAtHours) ? double.IsNaN(restored.EnteredAtHours) : Math.Abs(restored.EnteredAtHours - original.EnteredAtHours) < 1e-6,
                        "入缸時間沒有還原");
                }

                // 舊版存檔：沒有 ID 欄位時補發唯一 ID。
                var legacy = JsonUtility.FromJson<GameSaveData>(json.Replace("\"individualId\"", "\"unusedId\"").Replace($"\"version\":{GameSaveData.CurrentVersion}", "\"version\":2"));
                b.Save.Apply(legacy);
                var legacyIds = new HashSet<string>();
                for (var i = 0; i < b.School.Count; i++)
                {
                    var id = b.School.FishAt(i).GetComponent<FishAgent>().IndividualId;
                    Require(!string.IsNullOrEmpty(id) && legacyIds.Add(id), "舊版存檔讀回時應補發唯一 ID");
                }

                // 死亡紀錄帶 ID 與暱稱，提示用暱稱。
                var notices = new List<string>();
                a.Game.Notice += notices.Add;
                FishCorpse.Kill(named.GetComponent<FishHealth>(), 40.0);
                var record = a.Game.Deaths[a.Game.Deaths.Count - 1];
                Require(record.individualId == named.IndividualId && record.nickname == "小藍" && notices.Exists(n => n.Contains("「小藍」")),
                    "死亡紀錄或提示沒有帶個體 ID 與暱稱");

                Debug.Log($"[AQ-126] 個體驗證通過：購買的 3 條魚各有唯一 ID（例 {named.IndividualId}）與入缸時間 30 h；暱稱去除空白與控制字元、最多 12 字、不切斷 emoji、空白取消命名；" +
                          "存檔讀回另一個缸後同一 ID 的魚保留暱稱與入缸時間；舊版存檔補發唯一 ID；死亡紀錄與提示帶個體 ID 與暱稱");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                foreach (var rig in rigs) rig.Dispose();
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-126] " + message);
        }
    }
}

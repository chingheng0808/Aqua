using System;
using System.Collections.Generic;
using System.Reflection;
using Aquarium.Fish;
using Aquarium.Shop;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 魚隻選取與個體資訊卡（AQ-127）的驗證：在暫時的缸中擺 3 條燈科魚與 2 條鼠魚，
    /// 從缸前打射線檢查點中、稍微偏離仍點中、偏太多不選、前後重疊時選前面那條；下一條同種魚只在同物種間循環；
    /// 資訊卡顯示物種與健康；魚被撈出或死亡後選取清除並通知資訊卡關閉。不動到場景與資產。
    /// </summary>
    public static class ValidateFishInspection
    {
        private static readonly MethodInfo MotorAwake = typeof(FishMotor).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance);

        [MenuItem("Aquarium/Validation/Validate Fish Inspection")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行選取驗證。");
                return;
            }
            GameObject root = null;
            try
            {
                var catalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
                var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath);
                Require(catalog != null && economy != null, "請先執行 Build Shop Catalog");
                catalog.TryGet("fish.neon_tetra", out var neon);
                catalog.TryGet("fish.corydoras", out var cory);

                root = new GameObject("__AQ127Validation") { hideFlags = HideFlags.HideAndDontSave };
                var origin = new Vector3(800f, 50f, 800f);
                root.transform.position = origin;
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                var school = root.AddComponent<FishSchool>();
                school.Configure(bounds);
                var spawner = root.AddComponent<FishSpawner>();
                spawner.Configure(school, AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath),
                    AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath));
                var game = root.AddComponent<AquariumGame>();
                game.Configure(catalog, economy, spawner);
                var selection = root.AddComponent<FishSelection>();
                selection.Configure(school);
                var ui = root.AddComponent<FishInfoUI>();
                ui.Configure(selection, game, null, null, null);
                var events = new List<FishAgent>();
                selection.Changed += events.Add;

                // 魚都朝 +x（側面對著攝影機）；燈科魚 b 在燈科魚 a 正後方 10 cm。
                var side = Quaternion.LookRotation(Vector3.right);
                FishAgent Spawn(FishProfile profile, Vector3 offset, int seed)
                {
                    var agent = spawner.Spawn(profile, origin + offset, side, seed);
                    MotorAwake.Invoke(agent.Motor, null);
                    agent.gameObject.AddComponent<FishHealth>();
                    return agent;
                }
                var a = Spawn(neon.Fish, new Vector3(-0.2f, 0.25f, -0.05f), 11);
                var b = Spawn(neon.Fish, new Vector3(-0.2f, 0.25f, 0.05f), 12);
                var c = Spawn(neon.Fish, new Vector3(0.1f, 0.3f, 0f), 13);
                var d = Spawn(cory.Fish, new Vector3(0.2f, 0.1f, 0f), 14);
                var e = Spawn(cory.Fish, new Vector3(-0.1f, 0.1f, 0f), 15);
                var eye = new Vector3(0f, 0f, -1.2f);
                Ray RayTo(Vector3 target) => new Ray(origin + eye, (target - (origin + eye)).normalized);

                // 點中、稍微偏離、偏太多、前後重疊。
                Require(selection.TrySelect(RayTo(c.transform.position)) && selection.Selected == c, "正對魚中心應選中");
                Require(selection.TrySelect(RayTo(d.transform.position + new Vector3(0.012f, 0.004f, 0f))) && selection.Selected == d,
                    "點在魚身上（離中心 1.2 cm）應選中");
                Require(!selection.TrySelect(RayTo(c.transform.position + new Vector3(0f, 0.04f, 0f))) && selection.Selected == d,
                    "離魚 4 cm 不應選中，也不改變目前的選取");
                Require(selection.TrySelect(RayTo(a.transform.position)) && selection.Selected == a, "前後重疊時應選前面那條");

                // 下一條同種魚只在燈科魚之間循環。
                var visited = new List<FishAgent> { a };
                var current = a;
                for (var i = 0; i < 3; i++)
                {
                    current = selection.NextSameSpecies(current);
                    Require(current.Profile == neon.Fish, "下一條同種魚選到了別的物種");
                    visited.Add(current);
                }
                Require(visited[3] == a && visited.Contains(b) && visited.Contains(c), "下一條同種魚應輪過 3 條燈科魚後回到第一條");
                Require(selection.NextSameSpecies(d) == e && selection.NextSameSpecies(e) == d, "鼠魚之間應互相切換");

                // 資訊卡內容。
                a.GetComponent<FishHealth>().Value = 0.2f;
                var text = FishInfoUI.Describe(a, school, null);
                Require(ui.SpeciesName(a.Profile) == neon.DisplayName && text.Contains("20%") && text.Contains("非常虛弱") && text.Contains("開缸時就在"),
                    $"資訊卡內容不正確：{ui.SpeciesName(a.Profile)}／{text}");
                Require(FishInfoUI.Describe(d, school, null).Contains("貼底滑行"), "鼠魚的行為應顯示貼底滑行");

                // 撈出：選取被撈出的那條（最後放入的鼠魚 e）後移除，選取清除並通知。
                selection.Select(e);
                events.Clear();
                Require(spawner.Remove(cory.Fish), "撈出鼠魚失敗");
                selection.Tick();
                Require(ReferenceEquals(selection.Selected, null) && events.Count == 1 && events[0] == null && !ui.IsOpen, "撈出後選取應清除並通知");

                // 死亡：選取的魚死亡後清除。
                selection.Select(c);
                events.Clear();
                FishCorpse.Kill(c.GetComponent<FishHealth>());
                selection.Tick();
                Require(ReferenceEquals(selection.Selected, null) && events.Count == 1, "死亡後選取應清除並通知");
                Require(!selection.TrySelect(RayTo(c.transform.position)) || selection.Selected != c, "死魚不應再被選取");

                Debug.Log("[AQ-127] 選取驗證通過：正對與偏離 1.2 cm 都選中、偏離 4 cm 不選、前後重疊選前面；下一條同種魚只在同物種間循環；" +
                          $"資訊卡顯示「{ui.SpeciesName(a.Profile)}」與健康、行為、入缸時間；撈出與死亡後選取清除、資訊卡關閉");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                foreach (var corpse in new List<FishCorpse>(FishCorpse.All))
                    if (corpse != null && root != null && corpse.transform.IsChildOf(root.transform)) corpse.Remove();
                if (root != null)
                {
                    var temporarySchool = root.GetComponent<FishSchool>();
                    if (temporarySchool != null) temporarySchool.ReleaseBuffers();
                    Object.DestroyImmediate(root);
                }
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-127] " + message);
        }
    }
}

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
    /// 執行期放入與移出魚（AQ-118）的固定步長驗證：在 90×45×45 公分的水體（中央有一塊石頭）中，
    /// 從水面附近放入燈科魚與鼠魚、模擬、在不同槽位移出，檢查入缸位置、入缸受驚、零硬夾回、槽位一致、
    /// 穩定後的模擬零 GC，以及商店購買活體會放魚、撈出會移除、庫存等於缸中的條數。不更動場景與資產。
    /// </summary>
    public static class ValidateFishSpawner
    {
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly MethodInfo MotorAwake = typeof(FishMotor).GetMethod("Awake", Flags);

        [MenuItem("Aquarium/Validation/Validate Fish Spawner")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行放魚驗證。");
                return;
            }
            var randomState = UnityEngine.Random.state;
            try
            {
                var reports = new List<string>();
                foreach (var fps in new[] { 60, 30, 10 }) reports.Add(Scenario(fps));
                reports.Add(ShopScenario());
                Debug.Log("[AQ-118] 放魚驗證通過：\n  " + string.Join("\n  ", reports));
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                UnityEngine.Random.state = randomState;
            }
        }

        private sealed class Rig : IDisposable
        {
            public GameObject Root;
            public SwimBounds Bounds;
            public FishSchool School;
            public FishSpawner Spawner;
            public SwimObstacle Rock;

            public Rig()
            {
                Root = new GameObject("__AQ118Validation") { hideFlags = HideFlags.HideAndDontSave };
                Root.transform.position = new Vector3(300f, 50f, 300f);
                Bounds = Root.AddComponent<SwimBounds>();
                Bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                School = Root.AddComponent<FishSchool>();
                School.Configure(Bounds);
                // 缸中央偏上的一塊石頭：入缸點要避開它。
                var rock = GameObject.CreatePrimitive(PrimitiveType.Cube);
                rock.name = "Rock";
                rock.transform.SetParent(Root.transform, false);
                rock.transform.position = Bounds.WorldBounds.center + new Vector3(0f, 0.05f, 0f);
                rock.transform.localScale = new Vector3(0.3f, 0.2f, 0.25f);
                Object.DestroyImmediate(rock.GetComponent<Collider>());
                Rock = rock.AddComponent<SwimObstacle>();
                Rock.Configure(School, SwimObstacleShape.Box);
                School.RegisterObstacle(Rock);
                Spawner = Root.AddComponent<FishSpawner>();
                Spawner.Configure(School, AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath),
                    AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath));
                Require(Spawner.School == School, "FishSpawner 沒有指向 FishSchool");
            }

            /// <summary>放入一條魚；編輯模式不會呼叫 Awake，這裡補上（Play 中由 Unity 呼叫）。</summary>
            public FishAgent Release(FishProfile profile)
            {
                var agent = Spawner.Release(profile);
                Require(agent != null, $"{profile.name} 放不進去");
                MotorAwake.Invoke(agent.Motor, null);
                return agent;
            }

            public void Dispose()
            {
                School.ReleaseBuffers();
                Object.DestroyImmediate(Root);
            }
        }

        private static string Scenario(int fps)
        {
            var neon = Load("FishProfile_NeonTetra");
            var cory = Load("FishProfile_Corydoras");
            // FishMotor 以 UnityEngine.Random 決定起始相位；固定種子讓每次結果一致。
            UnityEngine.Random.InitState(11800 + fps);
            using var rig = new Rig();
            var school = rig.School;
            var water = rig.Bounds.WorldBounds;
            var dt = 1f / fps;

            // 放入 3 條燈科魚：水面附近、不在石頭的留白內，登記後有受驚。
            var agents = new List<FishAgent>();
            for (var i = 0; i < 3; i++)
            {
                var agent = rig.Release(neon);
                var p = agent.transform.position;
                Require(water.max.y - p.y < 0.06f, $"入缸點離水面太深（{(water.max.y - p.y) * 100f:F1} cm）");
                var gap = rig.Rock.Bake().Distance(p, out _);
                Require(gap > neon.BodyLength, $"入缸點太靠近石頭（{gap * 100f:F1} cm）");
                agents.Add(agent);
            }
            Require(school.Count == 3 && rig.Spawner.CountOf(neon) == 3, $"魚群應有 3 條，實際 {school.Count}");
            school.Simulate(dt);
            var startled = 0;
            foreach (var a in agents) if (school.GetStartleLevel(a.Index) > 0.05f) startled++;
            Require(startled == agents.Count, $"入缸的魚沒有受驚（{startled}／{agents.Count}）");
            var surfaceY = 0f;
            foreach (var a in agents) surfaceY += a.transform.position.y;
            surfaceY /= agents.Count;

            Simulate(school, dt, 20f);
            var afterY = 0f;
            foreach (var a in agents) afterY += a.transform.position.y;
            afterY /= agents.Count;
            Require(afterY < surfaceY - 0.02f, $"入缸後沒有往下游（平均高度 {surfaceY:F3} → {afterY:F3}）");

            // 再放入 3 條燈科魚與 3 條鼠魚，之後從中間、開頭、結尾的槽位移出。
            for (var i = 0; i < 3; i++) agents.Add(rig.Release(neon));
            for (var i = 0; i < 3; i++) agents.Add(rig.Release(cory));
            Simulate(school, dt, 10f);
            Require(rig.Spawner.CountOf(neon) == 6 && rig.Spawner.CountOf(cory) == 3, "放入後的條數不對");
            Require(rig.Spawner.Remove(cory) && rig.Spawner.Remove(neon) && rig.Spawner.Remove(neon), "移出失敗");
            RequireSlots(school, 6);
            Require(rig.Spawner.CountOf(neon) == 4 && rig.Spawner.CountOf(cory) == 2, "移出後的條數不對");
            Require(!rig.Spawner.Remove(Load("FishProfile_Guppy")), "缸中沒有孔雀魚卻移出成功");
            Simulate(school, dt, 10f);
            RequireSlots(school, 6);

            // 穩定後的模擬不配置記憶體（Job 管線的緩衝都已建立）。
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < fps * 2; i++) school.Simulate(dt);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Require(allocated == 0, $"穩定後的模擬每幀配置記憶體（{fps * 2} 幀共 {allocated} B）");
            Require(school.HardClampCount == 0, $"放魚後觸發硬夾回 {school.HardClampCount} 次");
            RequireInside(school, water);

            return $"{fps} fps：入缸點在水面下 {(water.max.y - surfaceY) * 100f:F1} cm、避開石頭，3 條都受驚，20 秒後平均下沉 {(surfaceY - afterY) * 100f:F1} cm；" +
                   $"再放 6 條後從不同槽位移出 3 條，槽位一致；穩定後 {fps * 2} 幀零 GC；零硬夾回";
        }

        /// <summary>商店：購買活體會放魚、撈出會移除，庫存永遠等於缸中的條數；場景原有的魚計入庫存。</summary>
        private static string ShopScenario()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
            var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath);
            Require(catalog != null && economy != null, "請先執行 Build Shop Catalog");
            catalog.TryGet("fish.neon_tetra", out var neon);
            catalog.TryGet("fish.corydoras", out var cory);
            Require(neon != null && cory != null, "目錄缺少活體");
            using var rig = new Rig();
            // 場景原有 2 條鼠魚（例如示範魚）。
            rig.Release(cory.Fish);
            rig.Release(cory.Fish);
            var game = rig.Root.AddComponent<AquariumGame>();
            game.Configure(catalog, economy, rig.Spawner);
            game.SyncLivestock();
            Require(game.Inventory.Count(cory.Id) == 2, $"原有的鼠魚沒有計入庫存（{game.Inventory.Count(cory.Id)}）");

            var money = game.Wallet.Money;
            for (var i = 0; i < 3; i++)
            {
                var result = game.Purchase(neon);
                Require(result.Succeeded, $"第 {i + 1} 條燈科魚購買失敗：{result.Message}");
            }
            // 編輯模式補上 Awake，才能模擬。
            for (var i = 0; i < rig.School.Count; i++)
            {
                var motor = rig.School.FishAt(i).GetComponent<FishMotor>();
                MotorAwake.Invoke(motor, null);
            }
            Require(game.Wallet.Money == money - neon.Price * 3, "購買的金額不對");
            Require(rig.Spawner.CountOf(neon.Fish) == 3 && game.Inventory.Count(neon.Id) == 3, "買 3 條燈科魚後缸中與庫存應都是 3");
            Simulate(rig.School, 1f / 60f, 5f);
            Require(game.RemoveFish(neon) && rig.Spawner.CountOf(neon.Fish) == 2 && game.Inventory.Count(neon.Id) == 2, "撈出後缸中與庫存應都是 2");
            Require(game.Wallet.Money == money - neon.Price * 3, "撈出不應退款");
            var guppy = catalog.TryGet("fish.guppy", out var g) ? g : null;
            Require(!game.RemoveFish(guppy), "缸中沒有孔雀魚卻撈出成功");
            RequireSlots(rig.School, 4);
            Require(rig.School.HardClampCount == 0, "商店放魚後觸發硬夾回");
            return $"商店：原有 2 條鼠魚計入庫存；買 3 條燈科魚扣款 {neon.Price * 3} 並放入缸中；撈出一條後缸中與庫存都是 2、不退款；槽位一致、零硬夾回";
        }

        private static void Simulate(FishSchool school, float dt, float seconds)
        {
            var frames = Mathf.RoundToInt(seconds / dt);
            for (var i = 0; i < frames; i++) school.Simulate(dt);
        }

        /// <summary>每個槽位的魚都知道自己的索引，FishAt 與 agent 一致。</summary>
        private static void RequireSlots(FishSchool school, int expected)
        {
            Require(school.Count == expected, $"魚群應有 {expected} 條，實際 {school.Count}");
            for (var i = 0; i < school.Count; i++)
            {
                var fish = school.FishAt(i);
                Require(fish != null && fish.TryGetComponent<FishAgent>(out var agent) && agent.Index == i, $"第 {i} 個槽位不一致");
            }
        }

        private static void RequireInside(FishSchool school, Bounds water)
        {
            for (var i = 0; i < school.Count; i++)
                Require(water.Contains(school.FishAt(i).position), $"第 {i} 條魚跑出水體（{school.FishAt(i).position}）");
        }

        private static FishProfile Load(string name)
        {
            var profile = AssetDatabase.LoadAssetAtPath<FishProfile>($"Assets/_Project/Data/{name}.asset");
            Require(profile != null, $"找不到 {name}，請先執行 Build Fish Species");
            return profile;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-118] " + message);
        }
    }
}

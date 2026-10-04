using System;
using System.Reflection;
using Aquarium.Fish;
using Aquarium.Tank;
using Aquarium.Water;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 魚的進食行為（AQ-121）：坡地底砂上 14 條燈科魚與 5 條鼠魚，從水面撒 20 片飼料，固定步長模擬 30／10 fps。
    /// 檢查燈科魚在幾秒內開始吃、游到水面附近；鼠魚吃沉到底砂的飼料；所有飼料在時限內被吃掉或淡出；
    /// 吃完後回到平常的游動；全程零硬夾回、魚體不穿進底砂也不伸出水面。不更動場景與資產。
    /// </summary>
    public static class ValidateFishFeeding
    {
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
        private const int NeonCount = 14;
        private const int CoryCount = 5;
        private const int FishCount = NeonCount + CoryCount;

        [MenuItem("Aquarium/Validation/Validate Fish Feeding")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行進食驗證。");
                return;
            }
            var randomState = UnityEngine.Random.state;
            try
            {
                var lines = "";
                foreach (var fps in new[] { 30, 10 }) lines += "\n  " + Validate(fps);
                Debug.Log("[AQ-121] 進食驗證通過：" + lines);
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

        private static string Validate(int fps)
        {
            UnityEngine.Random.InitState(12100 + fps);
            var root = new GameObject("__AQ121Validation") { hideFlags = HideFlags.HideAndDontSave };
            var profiles = new FishProfile[2];
            FoodFlakes flakes = null;
            try
            {
                root.transform.position = new Vector3(0f, 0.7f, 0f);
                var substrateObject = new GameObject("Substrate", typeof(MeshFilter), typeof(MeshRenderer));
                substrateObject.transform.SetParent(root.transform, false);
                substrateObject.transform.localPosition = new Vector3(0f, 0.008f, 0f);
                var substrate = substrateObject.AddComponent<SubstrateHeightfield>();
                substrate.Configure(new Vector2(0.884f, 0.434f));
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, substrate.MinHeight, 0.03f);
                var water = bounds.WorldBounds;

                profiles[0] = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_NeonTetra.asset"));
                profiles[1] = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_Corydoras.asset"));
                Require(profiles[0] != null && profiles[1] != null, "請先執行 Build Fish Species");
                var material = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);

                var flakesObject = new GameObject("Flakes");
                flakesObject.transform.SetParent(root.transform, false);
                flakes = flakesObject.AddComponent<FoodFlakes>();
                flakes.Configure(AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Materials/Atmosphere_Particles.mat"), substrate);
                flakes.UseWater(water);

                var school = root.AddComponent<FishSchool>();
                school.Configure(bounds, substrate);
                school.Food = flakes;
                var motors = new FishMotor[FishCount];
                for (var i = 0; i < FishCount; i++)
                {
                    var neon = i < NeonCount;
                    var fish = new GameObject((neon ? "Neon" : "Cory") + i);
                    fish.transform.SetParent(root.transform);
                    var column = neon ? i : i - NeonCount;
                    fish.transform.position = water.center + new Vector3((column - ((neon ? NeonCount : CoryCount) - 1) * 0.5f) * (neon ? 0.04f : 0.12f),
                        neon ? 0.04f : -0.06f, (column % 3 - 1) * 0.08f);
                    fish.transform.rotation = Quaternion.Euler(0f, 35f + i * 61f, 0f);
                    fish.AddComponent<MeshRenderer>().sharedMaterial = material;
                    motors[i] = fish.AddComponent<FishMotor>();
                    Set(motors[i], "profile", profiles[neon ? 0 : 1]);
                    Set(motors[i], "currentResponse", 0f);
                    var agent = fish.AddComponent<FishAgent>();
                    agent.Configure(school, 12107 + i * 83);
                    typeof(FishMotor).GetMethod("Awake", Flags).Invoke(motors[i], null);
                    Require(school.Register(agent) == i, "註冊槽位與預期不符");
                }

                var step = typeof(FishSchool).GetMethod("Simulate", Flags);
                var dt = 1f / fps;
                var args = new object[] { dt };
                // 先游 10 秒散開，再從缸中央的水面撒飼料。
                for (var frame = 0; frame < 10 * fps; frame++)
                {
                    step.Invoke(school, args);
                    flakes.Step(dt);
                }
                Require(school.HardClampCount == 0, "撒飼料前就觸發硬夾回");
                flakes.Emit(water.center, 20);
                var emitted = flakes.EmittedCount;

                var firstBite = -1f;
                var goneAt = -1f;
                var highestNeon = float.NegativeInfinity;
                var deepest = float.PositiveInfinity;
                var feedingAfterGone = 0;
                for (var frame = 0; frame < 100 * fps; frame++)
                {
                    step.Invoke(school, args);
                    flakes.Step(dt);
                    var time = (frame + 1f) / fps;
                    Require(school.HardClampCount == 0, $"{fps} fps：進食時觸發硬夾回（撒飼料後 {time:F1} 秒）");
                    if (firstBite < 0f && flakes.EatenCount > 0) firstBite = time;
                    if (goneAt < 0f && flakes.AliveCount == 0) goneAt = time;
                    for (var i = 0; i < FishCount; i++)
                    {
                        var fish = motors[i].transform;
                        var profile = profiles[i < NeonCount ? 0 : 1];
                        var gap = BodyGap(substrate, profile, fish);
                        deepest = Mathf.Min(deepest, gap);
                        Require(gap >= -0.0005f, $"{fish.name} 魚體穿進底砂 {-gap * 1000f:F2} mm");
                        var size = motors[i].Individual.Size;
                        var top = fish.position.y + (BodyHalfHeight(profile) + PitchReach(profile) * Mathf.Abs(fish.forward.y)) * size;
                        Require(top <= water.max.y + 1e-5f, $"{fish.name} 魚體伸出水面");
                        if (i < NeonCount && firstBite >= 0f && goneAt < 0f) highestNeon = Mathf.Max(highestNeon, fish.position.y);
                        // 飼料全部消失 2 秒後還在追飼料就是沒有回到平常的游動。
                        if (goneAt >= 0f && time > goneAt + 2f && school.TryGetFeedInfo(i, out _, out var feeding, out _) && feeding) feedingAfterGone++;
                    }
                    if (goneAt >= 0f && time > goneAt + 5f) break;
                }

                int neonBites = 0, coryBites = 0, neonFed = 0;
                for (var i = 0; i < FishCount; i++)
                {
                    Require(school.TryGetFeedInfo(i, out var bites, out _, out _), "取不到進食狀態");
                    if (i < NeonCount)
                    {
                        neonBites += bites;
                        if (bites > 0) neonFed++;
                    }
                    else coryBites += bites;
                }
                var line = $"{fps} fps：撒 {emitted} 片，{firstBite:F1} 秒開始吃、{goneAt:F1} 秒全部吃完或淡出；燈科魚吃 {neonBites} 片（{neonFed}/{NeonCount} 條吃到，" +
                           $"進食中最高到水面下 {(water.max.y - highestNeon) * 100f:F1} cm）、鼠魚吃 {coryBites} 片；被吃掉 {flakes.EatenCount}、淡出 {emitted - flakes.EatenCount}；" +
                           $"魚體下緣離底砂最低 {deepest * 1000f:F2} mm；夾回 {school.HardClampCount}";
                Require(firstBite >= 0f && firstBite <= 10f, $"燈科魚沒有在 10 秒內開始吃飼料｜{line}");
                Require(goneAt >= 0f, $"100 秒後還有 {flakes.AliveCount} 片飼料｜{line}");
                Require(neonBites + coryBites == flakes.EatenCount, $"魚的進食數與被吃掉的飼料數不符｜{line}");
                Require(neonFed >= NeonCount / 2, $"吃到飼料的燈科魚太少｜{line}");
                Require(water.max.y - highestNeon < 0.04f, $"燈科魚沒有游到水面附近吃飼料｜{line}");
                Require(coryBites >= 1, $"鼠魚沒有吃到沉到底砂的飼料｜{line}");
                Require(flakes.EatenCount >= emitted * 0.6f, $"大部分飼料沒有被吃掉｜{line}");
                Require(feedingAfterGone == 0, $"飼料吃完後還有魚在追飼料｜{line}");
                return line;
            }
            finally
            {
                var temporarySchool = root.GetComponent<FishSchool>();
                if (temporarySchool != null) temporarySchool.ReleaseBuffers();
                // 編輯模式不會呼叫 OnDisable：手動釋放飼料的網格。
                if (flakes != null)
                {
                    var mesh = flakes.GetComponent<MeshFilter>().sharedMesh;
                    if (mesh != null) Object.DestroyImmediate(mesh);
                }
                Object.DestroyImmediate(root);
                foreach (var profile in profiles)
                    if (profile != null) Object.DestroyImmediate(profile);
            }
        }

        /// <summary>魚體下緣（中心、頭、尾三點）離各自底下底砂的最小距離。</summary>
        private static float BodyGap(SubstrateHeightfield substrate, FishProfile profile, Transform fish)
        {
            // 以這條魚的實際體長（含 AQ-146 個體差異）計算半身高與頭尾的距離。
            var length = fish.TryGetComponent<FishMotor>(out var motor) && motor.Profile != null ? motor.BodyLength : profile.BodyLength;
            var gap = float.PositiveInfinity;
            foreach (var along in new[] { 0f, 1f, -1f })
            {
                var point = fish.position + fish.forward * (profile.TailReachBodyLengths * length * along);
                gap = Mathf.Min(gap, point.y - profile.BodyHalfHeightBodyLengths(FishNavigationSettings.Default.BodyHalfHeightBodyLengths) * length - substrate.SampleSurfaceY(point));
            }
            return gap;
        }

        private static float BodyHalfHeight(FishProfile profile) =>
            profile.BodyHalfHeightBodyLengths(FishNavigationSettings.Default.BodyHalfHeightBodyLengths) * profile.BodyLength;

        private static float PitchReach(FishProfile profile) => profile.TailReachBodyLengths * profile.BodyLength;

        private static void Set(object target, string name, object value) => target.GetType().GetField(name, Flags).SetValue(target, value);

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-121] " + message);
        }
    }
}

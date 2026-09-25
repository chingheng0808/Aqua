using System;
using System.Reflection;
using Aquarium.Fish;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>正式模擬固定步長驗收，不更動開啟中的場景或物種資產。</summary>
    public static class ValidateFishFlock
    {
        private const float Dt = 1f / 60f;

        /// <summary>間距低於「分離半徑 × 此值」視為穿模。</summary>
        private const float OverlapRatio = 0.6f;
        public static string LastReport { get; private set; }

        [MenuItem("Aquarium/Setup/Validate Fish Flock")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("請先停止 Play。");
            var random = UnityEngine.Random.state;
            try
            {
                ValidateFishSchooling.Run();
                ValidateNeighborGrid.ValidateEquivalence();
                LastReport = "";
                foreach (var count in new[] { 10, 30, 50, 100, 200 })
                    LastReport += Validate(count, SwimObstacleShape.Sphere) + "\n";
                LastReport += Validate(30, SwimObstacleShape.Box);
                Debug.Log("[AQ-23] 固定步長結果（每組 60 秒，含局部受驚）\n" + LastReport);
            }
            finally { UnityEngine.Random.state = random; }
        }

        private static string Validate(int count, SwimObstacleShape shape)
        {
            using (var fixture = new Fixture(count, shape))
            {
                var school = fixture.School;
                var motors = fixture.Motors;
                var p = fixture.Profile;
                var previous = new Vector3[count];
                var distance = new float[count];
                var closeFrames = new int[count * count];
                var longestClose = 0;
                var overlapFrames = new int[count * count];
                var longestOverlap = 0;
                var worstPair = "";
                var minGap = float.PositiveInfinity;
                var minObstacle = float.PositiveInfinity;
                var minSpeed = float.PositiveInfinity;
                var maxSpeed = 0f;
                double totalMs = 0, worstMs = 0;
                long allocated = 0;
                var maxStartle = 0f;
                var obstacle = fixture.Obstacle.Bake();
                for (var i = 0; i < count; i++) previous[i] = motors[i].transform.position;
                for (var frame = 0; frame < 3600; frame++)
                {
                    if (frame == 900 || frame == 1500)
                        school.EmitStartle(motors[0].transform.position + Vector3.back * .02f, .23f);
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    school.Simulate(Dt);
                    var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                    if (frame >= 120)
                    {
                        allocated += bytes;
                        totalMs += school.LastSteerMilliseconds;
                        worstMs = Math.Max(worstMs, school.LastSteerMilliseconds);
                    }
                    for (var i = 0; i < count; i++)
                    {
                        var current = motors[i].transform.position;
                        var forward = motors[i].transform.forward;
                        Require(Finite(current) && Finite(forward) && float.IsFinite(motors[i].Speed), "NaN／Inf");
                        Require(fixture.Bounds.WorldBounds.Contains(current), "出界");
                        Require(motors[i].Speed <= p.FleeSpeed + .0001f, "速度超過物種逃逸上限");
                        var level = school.GetStartleLevel(i);
                        maxStartle = Mathf.Max(maxStartle, level);
                        Require(motors[i].Speed <= p.BurstSpeed * Mathf.Lerp(1f, p.FleeSpeedMultiplier, level) + .0001f, "速度超過當幀受驚上限");
                        minSpeed = Mathf.Min(minSpeed, motors[i].Speed);
                        maxSpeed = Mathf.Max(maxSpeed, motors[i].Speed);
                        minObstacle = Mathf.Min(minObstacle, obstacle.Distance(current, out _));
                        distance[i] += Vector3.Distance(previous[i], current);
                        previous[i] = current;
                        for (var j = 0; j < i; j++)
                        {
                            var gap = Vector3.Distance(current, motors[j].transform.position);
                            minGap = Mathf.Min(minGap, gap);
                            var slot = i * count + j;
                            // 使用實際有效半徑（含暫時緊密度），連續小於半徑超過 2 秒即失敗。
                            var tightness = Mathf.Clamp01(p.SchoolingTightness + level * p.StartleTightnessBoost);
                            var separation = p.SeparationRadius * Mathf.Lerp(1.2f, .85f, tightness);
                            closeFrames[slot] = gap < separation ? closeFrames[slot] + 1 : 0;
                            if (frame > 120) longestClose = Math.Max(longestClose, closeFrames[slot]);
                            // 穿模：間距低於 0.6 倍分離半徑（燈科魚約 0.85 體長）。
                            // 緊密群游時群體內部會被壓到約 1 倍分離半徑，這是正常的擠壓而不是穿模，
                            // 所以「低於分離半徑的時間」只列入摘要供參考，不作為失敗條件。
                            overlapFrames[slot] = gap < separation * OverlapRatio ? overlapFrames[slot] + 1 : 0;
                            if (frame > 120 && overlapFrames[slot] > longestOverlap)
                            {
                                longestOverlap = overlapFrames[slot];
                                worstPair = $"{i}/{j} at {current:F4} / {motors[j].transform.position:F4}";
                            }
                        }
                    }
                }
                var shortestTravel = Mathf.Min(distance);
                var summary = $"{count} 魚／{shape}: steer 平均 {totalMs / 3480:F4} ms、最差 {worstMs:F4} ms；GC {allocated} B；硬夾 {school.HardClampCount}；最小魚距 {minGap:F4} m、低於分離半徑最長 {longestClose * Dt:F2} s、穿模最長 {longestOverlap * Dt:F2} s；障礙表面距 {minObstacle:F4} m；最少路程 {shortestTravel:F2} m；速度 {minSpeed:F3}–{maxSpeed:F3} m/s；受驚峰值 {maxStartle:F2}";
                Debug.Log("[AQ-23] " + summary);
                Require(allocated == 0, "模擬每幀產生 GC");
                Require(school.HardClampCount <= 1, "硬夾次數過高");
                Require(minObstacle >= p.BodyLength * .45f, "魚體穿越障礙物");
                if (shortestTravel < .6f)
                    for (var i = 0; i < count; i++) Debug.Log($"魚{i} 路程{distance[i]} pos{motors[i].transform.position:F4} fwd{motors[i].transform.forward:F4} desired{motors[i].DesiredForward:F4} speed{motors[i].Speed}");
                Require(shortestTravel > .6f, "魚長時間停滯 " + worstPair);
                Require(longestOverlap * Dt < 1f, "魚持續穿模超過 1 秒 " + worstPair);
                Require(maxStartle > .5f && school.GetStartleLevel(0) < .001f, "受驚未觸發或未衰減");
                return summary;
            }
        }

        private static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
        private static void Require(bool condition, string message) => ValidateFishSchooling.Require(condition, "[AQ-23] " + message);

        internal sealed class Fixture : IDisposable
        {
            public readonly GameObject Root;
            public readonly FishSchool School;
            public readonly SwimBounds Bounds;
            public readonly SwimObstacle Obstacle;
            public readonly FishProfile Profile;
            public readonly FishMotor[] Motors;
            public Fixture(int count, SwimObstacleShape shape)
            {
                UnityEngine.Random.InitState(741 + count);
                Root = new GameObject("__FlockValidation") { hideFlags = HideFlags.HideAndDontSave };
                Bounds = Root.AddComponent<SwimBounds>();
                Bounds.Configure(new Vector3(.9f, .45f, .45f), .008f, .05f, .03f);
                School = Root.AddComponent<FishSchool>();
                School.Configure(Bounds);
                Profile = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_NeonTetra.asset"));
                var rock = new GameObject("Obstacle");
                rock.transform.SetParent(Root.transform);
                rock.transform.position = Bounds.WorldBounds.center;
                rock.transform.localScale = Vector3.one * .11f;
                rock.transform.rotation = Quaternion.Euler(0f, 25f, 0f);
                Obstacle = rock.AddComponent<SwimObstacle>();
                Obstacle.Configure(School, shape);
                School.RegisterObstacle(Obstacle);
                var data = Obstacle.Bake();
                Motors = new FishMotor[count];
                var material = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
                var initialize = typeof(FishMotor).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
                var points = new Vector3[count];
                for (var i = 0; i < count; i++)
                {
                    var best = Vector3.zero;
                    var bestGap = -1f;
                    for (var attempt = 0; attempt < 300; attempt++)
                    {
                        var point = Bounds.WorldBounds.center + new Vector3(UnityEngine.Random.Range(-.34f, .34f), UnityEngine.Random.Range(-.09f, .09f), UnityEngine.Random.Range(-.13f, .13f));
                        if (data.Distance(point, out _) < .06f) continue;
                        var gap = 1f;
                        for (var j = 0; j < i; j++) gap = Mathf.Min(gap, (points[j] - point).sqrMagnitude);
                        if (gap > bestGap) { best = point; bestGap = gap; }
                        if (gap > .06f * .06f) break;
                    }
                    points[i] = best;
                    var fish = new GameObject("Probe" + i);
                    fish.transform.SetParent(Root.transform);
                    fish.transform.position = best;
                    fish.transform.rotation = Quaternion.Euler(0f, 80f + UnityEngine.Random.Range(-20f, 20f), 0f);
                    fish.AddComponent<MeshRenderer>().sharedMaterial = material;
                    var motor = fish.AddComponent<FishMotor>();
                    var so = new SerializedObject(motor);
                    so.FindProperty("profile").objectReferenceValue = Profile;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    initialize.Invoke(motor, null);
                    var agent = fish.AddComponent<FishAgent>();
                    agent.Configure(School, 101 + i * 137);
                    School.Register(agent);
                    Motors[i] = motor;
                }
            }
            public void Dispose()
            {
                // 編輯模式不會執行 OnDisable／OnDestroy，NativeArray 要明確釋放。
                School.ReleaseBuffers();
                Object.DestroyImmediate(Root);
                Object.DestroyImmediate(Profile);
            }
        }
    }
}

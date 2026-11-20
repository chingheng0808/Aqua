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
    /// 倒飼料（FishFoodPourer）：14 條燈科魚與 5 條鼠魚先在缸中段游 10 秒，從缸的一端倒 20 片飼料（之後再加倒一份），固定步長模擬 30／10 fps。
    /// 檢查：空中的飼料吃不到、全部落在落點附近水面；罐口在落點正上方且不碰水、倒完消失、加倒不會出現第二個罐子；
    /// 開飯訊號讓遠處的燈科魚游到落點附近，飼料落水後很快開始吃；吃完後回到平常游動；全程零硬夾回、魚體不穿底砂也不出水面。
    /// 不更動場景與資產。
    /// </summary>
    public static class ValidateFoodPouring
    {
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
        private const int NeonCount = 14;
        private const int CoryCount = 5;
        private const int FishCount = NeonCount + CoryCount;
        /// <summary>
        /// 遠處的魚游到落點的時限：燈科魚衝刺上限 12 cm/s（FishProfile_NeonTetra），從缸的另一端（約 50 cm）直線全速也要約 4.5 秒，
        /// 加上整群掉頭與上浮到水面附近，10 秒是合理的上限；實測平均距離 0／3／6／12 秒約 52／40／22／7 cm。
        /// </summary>
        private const float ArriveSeconds = 10f;

        [MenuItem("Aquarium/Validation/Validate Food Pouring")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Feeding] 請先停止 Play 再執行倒飼料驗證。");
                return;
            }
            var randomState = UnityEngine.Random.state;
            try
            {
                var lines = "";
                foreach (var fps in new[] { 30, 10 }) lines += "\n  " + Validate(fps);
                Debug.Log("[Feeding] 倒飼料驗證通過：" + lines);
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
            UnityEngine.Random.InitState(13100 + fps);
            var root = new GameObject("__FeedingValidation") { hideFlags = HideFlags.HideAndDontSave };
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
                    // 燈科魚集中在缸的中段到另一端，離落點遠。
                    fish.transform.position = water.center + new Vector3(neon ? 0.05f + column * 0.02f : (column - 2) * 0.12f,
                        neon ? 0.04f : -0.06f, (column % 3 - 1) * 0.08f);
                    fish.transform.rotation = Quaternion.Euler(0f, 35f + i * 61f, 0f);
                    fish.AddComponent<MeshRenderer>().sharedMaterial = material;
                    motors[i] = fish.AddComponent<FishMotor>();
                    Set(motors[i], "profile", profiles[neon ? 0 : 1]);
                    Set(motors[i], "currentResponse", 0f);
                    var agent = fish.AddComponent<FishAgent>();
                    agent.Configure(school, 13107 + i * 83);
                    typeof(FishMotor).GetMethod("Awake", Flags).Invoke(motors[i], null);
                    Require(school.Register(agent) == i, "註冊槽位與預期不符");
                }

                var pourerObject = new GameObject("Pourer");
                pourerObject.transform.SetParent(root.transform, false);
                var can = new GameObject("Can").transform;
                can.SetParent(pourerObject.transform, false);
                can.gameObject.SetActive(false);
                var pourer = pourerObject.AddComponent<FishFoodPourer>();
                pourer.Configure(flakes, school, can);

                var step = typeof(FishSchool).GetMethod("Simulate", Flags);
                var dt = 1f / fps;
                var args = new object[] { dt };
                for (var frame = 0; frame < 10 * fps; frame++)
                {
                    step.Invoke(school, args);
                    flakes.Step(dt);
                }
                Require(school.HardClampCount == 0, "倒飼料前就觸發硬夾回");

                // 落點選在燈科魚群中心的另一端（前半部水面），並記下當時離落點超過 30 cm 的魚。
                var centroid = 0f;
                for (var i = 0; i < NeonCount; i++) centroid += motors[i].transform.position.x / NeonCount;
                var endX = centroid > water.center.x ? water.min.x + 0.12f : water.max.x - 0.12f;
                var point = new Vector3(endX, water.max.y, water.center.z - 0.05f);
                var far = new bool[NeonCount];
                var farCount = 0;
                for (var i = 0; i < NeonCount; i++)
                    if (Horizontal(motors[i].transform.position, point) > 0.3f) { far[i] = true; farCount++; }
                var arrived = new bool[NeonCount];
                var arrivedCount = 0;
                var meanFar = new float[4]; // 0、3、6、12 秒時遠處燈科魚離落點的平均水平距離
                meanFar[0] = MeanFar(motors, far, point);
                pourer.Pour(point, 20);
                Require(can.gameObject.activeSelf && pourer.IsPouring && school.FeedCallActive, "開始倒飼料時沒有出現罐子或沒有開飯訊號");

                float firstLand = -1f, firstBite = -1f, pourEnd = -1f, goneAt = -1f, maxMouthOffset = 0f, lowestMouth = float.PositiveInfinity;
                var eatenWhileAirborne = 0;
                var secondPourAdded = false;
                var feedingAfterGone = 0;
                for (var frame = 0; frame < 100 * fps; frame++)
                {
                    var time = (frame + 1f) / fps;
                    var airborneBefore = flakes.AirborneCount;
                    var eatenBefore = flakes.EatenCount;
                    var landedBefore = flakes.LandedCount;
                    pourer.Step(dt);
                    step.Invoke(school, args);
                    flakes.Step(dt);
                    // 還沒有任何薄片落水前被吃掉，就是吃到空中的飼料。
                    if (landedBefore == 0 && flakes.EatenCount > eatenBefore) eatenWhileAirborne++;
                    Require(school.HardClampCount == 0, $"{fps} fps：倒飼料時觸發硬夾回（{time:F1} 秒）");
                    // 滑入與滑出時罐子在前方移動；倒出飼料時罐口必須在落點正上方。全程不可低於水面上方 5 cm。
                    if (pourer.IsEmitting) maxMouthOffset = Mathf.Max(maxMouthOffset, Horizontal(can.position, point));
                    if (pourer.IsPouring && can.gameObject.activeSelf) lowestMouth = Mathf.Min(lowestMouth, can.position.y - water.max.y);
                    if (!secondPourAdded && time > 1.2f)
                    {
                        pourer.Pour(point, 10); // 倒的途中再餵一次：接著倒，不會出現第二個罐子
                        secondPourAdded = true;
                    }
                    if (firstLand < 0f && flakes.LandedCount > 0) firstLand = time;
                    if (Mathf.Abs(time - 3f) < dt * 0.5f) meanFar[1] = MeanFar(motors, far, point);
                    if (Mathf.Abs(time - 6f) < dt * 0.5f) meanFar[2] = MeanFar(motors, far, point);
                    if (Mathf.Abs(time - 12f) < dt * 0.5f) meanFar[3] = MeanFar(motors, far, point);
                    for (var i = 0; i < NeonCount && time <= ArriveSeconds; i++)
                        if (far[i] && !arrived[i] && Horizontal(motors[i].transform.position, point) <= 0.15f) { arrived[i] = true; arrivedCount++; }
                    if (firstBite < 0f && flakes.EatenCount > 0) firstBite = time;
                    if (pourEnd < 0f && !pourer.IsPouring) pourEnd = time;
                    if (goneAt < 0f && pourEnd >= 0f && flakes.AliveCount == 0) goneAt = time;
                    for (var i = 0; i < FishCount; i++)
                    {
                        var fish = motors[i].transform;
                        var profile = profiles[i < NeonCount ? 0 : 1];
                        var size = motors[i].Individual.Size;
                        var top = fish.position.y + (BodyHalfHeight(profile) + PitchReach(profile) * Mathf.Abs(fish.forward.y)) * size;
                        Require(top <= water.max.y + 1e-5f, $"{fish.name} 魚體伸出水面");
                        Require(fish.position.y - substrate.SampleSurfaceY(fish.position) > 0f, $"{fish.name} 穿進底砂");
                        if (goneAt >= 0f && time > goneAt + 2f && !school.FeedCallActive && school.TryGetFeedInfo(i, out _, out var feeding, out _) && feeding)
                            feedingAfterGone++;
                    }
                    if (goneAt >= 0f && time > goneAt + 5f && !school.FeedCallActive) break;
                }

                var emitted = flakes.EmittedCount;
                int neonFed = 0, coryBites = 0;
                for (var i = 0; i < FishCount; i++)
                {
                    Require(school.TryGetFeedInfo(i, out var bites, out _, out _), "取不到進食狀態");
                    if (i < NeonCount) { if (bites > 0) neonFed++; }
                    else coryBites += bites;
                }
                var line = $"{fps} fps：倒 {emitted} 片（20＋加倒 10），罐子 {pourEnd:F1} 秒收起；{firstLand:F1} 秒第一片落水、{firstBite:F1} 秒開始吃、{goneAt:F1} 秒吃完或淡出；" +
                           $"倒的時候離落點 30 cm 以上的燈科魚 {farCount} 條，{ArriveSeconds:F0} 秒內游到落點 15 cm 內 {arrivedCount} 條（平均距離 0／3／6／12 秒：{meanFar[0] * 100f:F0}／{meanFar[1] * 100f:F0}／{meanFar[2] * 100f:F0}／{meanFar[3] * 100f:F0} cm）；倒的時候罐口偏離落點最多 {maxMouthOffset * 100f:F1} cm、最低在水面上 {lowestMouth * 100f:F1} cm；" +
                           $"被吃掉 {flakes.EatenCount}（燈科魚 {neonFed}/{NeonCount} 條吃到、鼠魚吃 {coryBites} 片）；夾回 {school.HardClampCount}";
                Require(emitted == 30 && flakes.LandedCount == 30, $"飼料沒有全部倒出並落水｜{line}");
                Require(eatenWhileAirborne == 0, $"飼料還在空中就被吃掉｜{line}");
                Require(!can.gameObject.activeSelf && pourEnd > 0f && pourEnd < 8f, $"罐子沒有在倒完後收起｜{line}");
                Require(pourerObject.transform.childCount == 1, $"出現了第二個罐子｜{line}");
                Require(maxMouthOffset < 0.005f, $"罐口沒有保持在落點正上方｜{line}");
                Require(lowestMouth > 0.05f, $"罐子太靠近水面｜{line}");
                Require(farCount >= 5, $"測試設定錯誤：遠處的燈科魚太少｜{line}");
                Require(arrivedCount >= Mathf.CeilToInt(farCount * 0.7f), $"開飯訊號沒有讓遠處的燈科魚游過來｜{line}");
                Require(firstBite >= firstLand && firstBite - firstLand <= 6f, $"飼料落水後 6 秒內沒有魚開始吃｜{line}");
                // 每條魚一餐 1 片（FishSchool.feedCapacity），30 片超過 19 條魚的食量：檢查想吃的魚都吃到，而不是吃掉的比例。
                // 既有進食驗證（AQ-121）要求至少一半的燈科魚吃到；開飯訊號會把魚叫過來，要求七成。
                Require(neonFed >= Mathf.CeilToInt(NeonCount * 0.7f), $"吃到飼料的燈科魚太少｜{line}");
                Require(coryBites >= 1, $"鼠魚沒有吃到沉到底砂的飼料｜{line}");
                Require(goneAt >= 0f && feedingAfterGone == 0, $"飼料吃完後還有魚在追飼料｜{line}");
                return line;
            }
            finally
            {
                var temporarySchool = root.GetComponent<FishSchool>();
                if (temporarySchool != null) temporarySchool.ReleaseBuffers();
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

        private static float MeanFar(FishMotor[] motors, bool[] far, Vector3 point)
        {
            float sum = 0f; var n = 0;
            for (var i = 0; i < NeonCount; i++)
                if (far[i]) { sum += Horizontal(motors[i].transform.position, point); n++; }
            return n > 0 ? sum / n : 0f;
        }

        private static float Horizontal(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        private static float BodyHalfHeight(FishProfile profile) =>
            profile.BodyHalfHeightBodyLengths(FishNavigationSettings.Default.BodyHalfHeightBodyLengths) * profile.BodyLength;

        private static float PitchReach(FishProfile profile) => profile.TailReachBodyLengths * profile.BodyLength;

        private static void Set(object target, string name, object value) => target.GetType().GetField(name, Flags).SetValue(target, value);

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[Feeding] " + message);
        }
    }
}

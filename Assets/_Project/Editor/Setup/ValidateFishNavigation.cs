using System;
using System.Reflection;
using Aquarium.Fish;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 五分鐘固定步長壓力測試，直接驅動正式的 FishSchool 與 FishMotor。
    ///
    /// AQ-10 原本驗證的是每條魚各自的 FishNavigator；AQ-19 把 steering 集中到 FishSchool 之後，
    /// 這裡的斷言一字不改地沿用，用途正好是證明重構沒有改變行為。
    /// </summary>
    public static class ValidateFishNavigation
    {
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;

        [MenuItem("Aquarium/Validation/Validate Fish Navigation")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行固定步長測試。");
                return;
            }
            var randomState = UnityEngine.Random.state;
            try
            {
                foreach (var fps in new[] { 30, 60, 120 }) Validate(fps, 1f);
                Validate(60, 10f);
                Validate(10, 10f);
                Debug.Log("[AQ-19] 群游管理器驗證通過：三魚各 5 分鐘，30／60／120 fps，以及 10 倍速度的 60／10 fps 壓力測試。正常游動零硬夾回，越界復原、目標更換、轉向上限、魚體留白與獨立材質參數通過。");
                ValidateBottomDweller(60, 1f);
                ValidateBottomDweller(30, 1f);
                ValidateBottomDweller(10, 10f);
                Debug.Log("[AQ-50] 底棲魚驗證通過：鼠魚 5 條各 2 分鐘，60／30 fps 與 10 倍速度 10 fps。貼近底砂、魚體不穿進底砂、零硬夾回、俯仰與轉向上限通過。");
                ValidateSlope(60, 1f, true);
                ValidateSlope(30, 1f, true);
                ValidateSlope(10, 10f, true);
                ValidateSlope(60, 1f, false);
                ValidateSlope(10, 10f, false);
                Debug.Log("[AQ-54] 坡地底砂驗證通過：鼠魚 12 條與三種測試魚 6 條各 2 分鐘，60／30 fps 與 10 倍速度 10 fps。魚體頭、尾、中心都不穿進底下的底砂、零硬夾回、俯仰與轉向上限通過，鼠魚沿坡貼底游到後段。");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                UnityEngine.Random.state = randomState;
            }
        }

        private static void Validate(int fps, float speedMultiplier)
        {
            UnityEngine.Random.InitState(981 + fps);
            var root = new GameObject("__AQ19Validation") { hideFlags = HideFlags.HideAndDontSave };
            var profiles = new FishProfile[3];
            try
            {
                root.transform.position = new Vector3(0f, 0.7f, 0f);
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                Require(Mathf.Abs(bounds.WorldBounds.min.y - 0.758f) < 0.00001f &&
                    Mathf.Abs(bounds.WorldBounds.max.y - 1.12f) < 0.00001f, "水域未扣除底砂或水位");
                var material = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
                Require(material != null && material.enableInstancing, "魚材質未啟用 instancing");

                var school = root.AddComponent<FishSchool>();
                school.Configure(bounds);

                var motors = new FishMotor[3];
                var agents = new FishAgent[3];
                var renderers = new MeshRenderer[3];
                var coverage = new Bounds[3];
                var distance = new float[3];
                var phase = new float[3];
                var block = new MaterialPropertyBlock();
                for (var i = 0; i < 3; i++)
                {
                    var source = AssetDatabase.LoadAssetAtPath<FishProfile>($"Assets/_Project/Data/FishProfile_Test_{i + 1:00}.asset");
                    Require(source != null, "請先執行 Build Test Scene");
                    profiles[i] = Object.Instantiate(source);
                    foreach (var field in new[] { "cruiseSpeed", "burstSpeed", "burstAcceleration" })
                    {
                        var info = typeof(FishProfile).GetField(field, Flags);
                        info.SetValue(profiles[i], (float)info.GetValue(profiles[i]) * speedMultiplier);
                    }
                    var fish = new GameObject("Probe" + i);
                    fish.transform.SetParent(root.transform);
                    fish.transform.position = bounds.WorldBounds.center + new Vector3((i - 1) * 0.2f, 0f, 0f);
                    fish.transform.rotation = Quaternion.Euler(0f, 70f + i * 115f, 0f);
                    renderers[i] = fish.AddComponent<MeshRenderer>();
                    renderers[i].sharedMaterial = material;
                    motors[i] = fish.AddComponent<FishMotor>();
                    Set(motors[i], "profile", profiles[i]);
                    // 測試水域與場景魚缸同位置，場景的流場（ExecuteAlways）也會作用；導航驗證排除水流姿態（AQ-38）。
                    Set(motors[i], "currentResponse", 0f);
                    agents[i] = fish.AddComponent<FishAgent>();
                    agents[i].Configure(school, 101 + i * 137);
                    // 編輯模式不會發出 Awake / OnEnable，手動補上初始化與註冊。
                    typeof(FishMotor).GetMethod("Awake", Flags).Invoke(motors[i], null);
                    Require(school.Register(agents[i]) == i, "註冊槽位與預期不符");
                    renderers[i].GetPropertyBlock(block);
                    phase[i] = block.GetFloat("_Phase");
                    coverage[i] = new Bounds(fish.transform.position, Vector3.zero);
                }
                Require(school.Count == 3, "FishSchool 未收滿三條魚");
                Require(Mathf.Abs(phase[0] - phase[1]) > 0.001f && Mathf.Abs(phase[1] - phase[2]) > 0.001f, "三魚初始相位同步");
                Require(profiles[0].StrideLength != profiles[1].StrideLength && profiles[1].BurstSpeed != profiles[2].BurstSpeed, "三魚參數未區分");

                var step = typeof(FishSchool).GetMethod("Simulate", Flags);
                var dt = 1f / fps;
                var args = new object[] { dt };
                var previousPositions = new Vector3[3];
                var previousForwards = new Vector3[3];
                for (var frame = 0; frame < 300 * fps; frame++)
                {
                    for (var i = 0; i < 3; i++)
                    {
                        previousPositions[i] = motors[i].transform.position;
                        previousForwards[i] = motors[i].transform.forward;
                    }
                    // 整群一次推進，而不是每條魚各自模擬。
                    step.Invoke(school, args);
                    for (var i = 0; i < 3; i++)
                    {
                        var current = motors[i].transform.position;
                        Require(CenterBounds(bounds, profiles[i]).Contains(current), "魚中心超出留白邊界");
                        RequireBodyInsideWater(bounds, profiles[i], motors[i].transform);
                        Require(school.HardClampCount == 0, "正常游動觸發硬夾回");
                        Require(Mathf.Abs(motors[i].transform.forward.y) <= Mathf.Sin(25f * Mathf.Deg2Rad) + 0.001f, "導航俯仰超過限制");
                        Require(Vector3.Angle(previousForwards[i], motors[i].transform.forward) <= profiles[i].MaxTurnRate * dt + 0.05f, "轉向瞬間反彈");
                        Require(renderers[i].sharedMaterial == material, "產生獨立材質");
                        renderers[i].GetPropertyBlock(block);
                        Require(Mathf.Abs(block.GetFloat("_Amplitude") - profiles[i].WaveAmplitude) < 0.00001f, "逐魚振幅參數遭覆寫");
                        distance[i] += Vector3.Distance(current, previousPositions[i]);
                        coverage[i].Encapsulate(current);
                    }
                }
                for (var i = 0; i < 3; i++)
                {
                    Require(school.TryGetDebugInfo(i, out _, out _, out var targetChanges), "取不到導航狀態");
                    Debug.Log($"[AQ-19] {fps} fps／{speedMultiplier} 倍速度，魚 {i + 1}：路程 {distance[i]:F2}m、覆蓋 {coverage[i].size}、目標 {targetChanges}、夾回 {school.HardClampCount}");
                    Require(distance[i] > 7.5f, "魚長時間停滯，總路程不足");
                    Require(coverage[i].size.x > 0.3f && coverage[i].size.z > 0.06f, "魚未探索缸內範圍");
                    Require(targetChanges > 20 && targetChanges < 1200, "選點停滯或每幀重選");
                }

                // 外部傳送出缸，保險需一次復原，之後恢復正常導航。
                motors[0].transform.position = bounds.WorldBounds.max + Vector3.one;
                step.Invoke(school, args);
                Require(CenterBounds(bounds, profiles[0]).Contains(motors[0].transform.position) && school.HardClampCount == 1, "越界保險未復原");
                for (var i = 0; i < fps * 10; i++) step.Invoke(school, args);
                Require(school.HardClampCount == 1, "復原後持續夾回");
            }
            finally
            {
                // 編輯模式不會執行 OnDisable／OnDestroy，NativeArray 要明確釋放。
                var temporarySchool = root.GetComponent<FishSchool>();
                if (temporarySchool != null) temporarySchool.ReleaseBuffers();
                Object.DestroyImmediate(root);
                foreach (var profile in profiles) if (profile != null) Object.DestroyImmediate(profile);
            }
        }

        /// <summary>
        /// 底棲魚（鼠魚，泳層 0～0.25）要能貼近底砂游動（AQ-50）。
        /// 修正前上下也用體長留白，魚中心最低只到底砂上 6.05 公分，整段偏好泳層只剩約 3 公分可用。
        /// 這裡要求魚體下緣實際游到離底砂 1.5 公分以內，而且全程不穿進底砂、不觸發硬夾回。
        /// </summary>
        private static void ValidateBottomDweller(int fps, float speedMultiplier)
        {
            const int FishCount = 5;
            UnityEngine.Random.InitState(4050 + fps);
            var root = new GameObject("__AQ50Validation") { hideFlags = HideFlags.HideAndDontSave };
            FishProfile profile = null;
            try
            {
                root.transform.position = new Vector3(0f, 0.7f, 0f);
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                var source = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_Corydoras.asset");
                Require(source != null, "請先執行 Build Fish Species");
                profile = Object.Instantiate(source);
                var material = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
                foreach (var field in new[] { "cruiseSpeed", "burstSpeed", "burstAcceleration" })
                {
                    var info = typeof(FishProfile).GetField(field, Flags);
                    info.SetValue(profile, (float)info.GetValue(profile) * speedMultiplier);
                }

                var school = root.AddComponent<FishSchool>();
                school.Configure(bounds);
                var motors = new FishMotor[FishCount];
                for (var i = 0; i < FishCount; i++)
                {
                    // 從缸中央高度出發，驗證魚是自己游下去貼底，而不是一開始就放在底部。
                    var fish = new GameObject("Probe" + i);
                    fish.transform.SetParent(root.transform);
                    fish.transform.position = bounds.WorldBounds.center + new Vector3((i - 2) * 0.12f, 0f, (i % 2 - 0.5f) * 0.1f);
                    fish.transform.rotation = Quaternion.Euler(0f, 40f + i * 83f, 0f);
                    fish.AddComponent<MeshRenderer>().sharedMaterial = material;
                    motors[i] = fish.AddComponent<FishMotor>();
                    Set(motors[i], "profile", profile);
                    Set(motors[i], "currentResponse", 0f);
                    var agent = fish.AddComponent<FishAgent>();
                    agent.Configure(school, 307 + i * 59);
                    typeof(FishMotor).GetMethod("Awake", Flags).Invoke(motors[i], null);
                    Require(school.Register(agent) == i, "註冊槽位與預期不符");
                }

                var step = typeof(FishSchool).GetMethod("Simulate", Flags);
                var dt = 1f / fps;
                var args = new object[] { dt };
                var previousPositions = new Vector3[FishCount];
                var previousForwards = new Vector3[FishCount];
                var travelled = new float[FishCount];
                var lowestGap = float.PositiveInfinity;
                var gapSum = 0.0;
                var gapSamples = 0;
                var warmup = 30 * fps;
                for (var frame = 0; frame < 120 * fps; frame++)
                {
                    for (var i = 0; i < FishCount; i++)
                    {
                        previousPositions[i] = motors[i].transform.position;
                        previousForwards[i] = motors[i].transform.forward;
                    }
                    step.Invoke(school, args);
                    for (var i = 0; i < FishCount; i++)
                    {
                        var fish = motors[i].transform;
                        Require(CenterBounds(bounds, profile).Contains(fish.position), "魚中心超出留白邊界");
                        var gap = RequireBodyInsideWater(bounds, profile, fish);
                        Require(school.HardClampCount == 0, "正常游動觸發硬夾回");
                        Require(Mathf.Abs(fish.forward.y) <= Mathf.Sin(25f * Mathf.Deg2Rad) + 0.001f, "導航俯仰超過限制");
                        Require(Vector3.Angle(previousForwards[i], fish.forward) <= profile.MaxTurnRate * dt + 0.05f, "轉向瞬間反彈");
                        travelled[i] += Vector3.Distance(fish.position, previousPositions[i]);
                        if (frame < warmup) continue;
                        lowestGap = Mathf.Min(lowestGap, gap);
                        gapSum += gap;
                        gapSamples++;
                    }
                }

                var averageGap = (float)(gapSum / gapSamples);
                var minTravelled = Mathf.Min(travelled);
                Debug.Log($"[AQ-50] {fps} fps／{speedMultiplier} 倍速度，鼠魚 {FishCount} 條：魚體下緣離底砂平均 {averageGap * 100f:F2} cm、" +
                    $"最低 {lowestGap * 100f:F2} cm；最短路程 {minTravelled:F2} m；夾回 {school.HardClampCount}");
                Require(lowestGap < 0.015f, "鼠魚沒有貼近底砂");
                Require(averageGap < 0.06f, "鼠魚平均離底砂太遠，沒有停留在底層");
                Require(minTravelled > 1f * Mathf.Min(speedMultiplier, 3f), "鼠魚長時間停滯，總路程不足");
            }
            finally
            {
                var temporarySchool = root.GetComponent<FishSchool>();
                if (temporarySchool != null) temporarySchool.ReleaseBuffers();
                Object.DestroyImmediate(root);
                if (profile != null) Object.DestroyImmediate(profile);
            }
        }

        /// <summary>
        /// 坡地底砂（AQ-54）：高度場前緣 3 cm、後緣 10 cm，SwimBounds 底部在最低點。
        /// 鼠魚要沿坡貼底游動、而且游得到後段；一般魚只檢查不穿進底砂與零硬夾回。
        /// 魚體下緣分別在中心、頭、尾三點和各自底下的底砂比較，不假設底部是平面。
        /// </summary>
        private static void ValidateSlope(int fps, float speedMultiplier, bool bottomDweller)
        {
            // 鼠魚用 12 條：魚多時互相推擠、在坡上原地轉身，才測得到邊界隨朝向跳動的問題。
            var fishCount = bottomDweller ? 12 : 6;
            UnityEngine.Random.InitState(5400 + fps + (bottomDweller ? 0 : 1));
            var root = new GameObject("__AQ54Validation") { hideFlags = HideFlags.HideAndDontSave };
            var profiles = new FishProfile[fishCount];
            try
            {
                root.transform.position = new Vector3(0f, 0.7f, 0f);
                var substrateObject = new GameObject("Substrate", typeof(MeshFilter), typeof(MeshRenderer))
                    { hideFlags = HideFlags.HideAndDontSave };
                substrateObject.transform.SetParent(root.transform, false);
                substrateObject.transform.localPosition = new Vector3(0f, 0.008f, 0f);
                var substrate = substrateObject.AddComponent<SubstrateHeightfield>();
                substrate.Configure(new Vector2(0.884f, 0.434f));
                Require(substrate.BackHeight - substrate.FrontHeight > 0.05f, "高度場沒有坡度");

                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, substrate.MinHeight, 0.03f);
                var material = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
                for (var i = 0; i < fishCount; i++)
                {
                    var path = bottomDweller
                        ? "Assets/_Project/Data/FishProfile_Corydoras.asset"
                        : $"Assets/_Project/Data/FishProfile_Test_{i % 3 + 1:00}.asset";
                    var source = AssetDatabase.LoadAssetAtPath<FishProfile>(path);
                    Require(source != null, "請先執行 Build Fish Species");
                    profiles[i] = Object.Instantiate(source);
                    foreach (var field in new[] { "cruiseSpeed", "burstSpeed", "burstAcceleration" })
                    {
                        var info = typeof(FishProfile).GetField(field, Flags);
                        info.SetValue(profiles[i], (float)info.GetValue(profiles[i]) * speedMultiplier);
                    }
                }

                var school = root.AddComponent<FishSchool>();
                school.Configure(bounds, substrate);
                var motors = new FishMotor[fishCount];
                for (var i = 0; i < fishCount; i++)
                {
                    var fish = new GameObject("Probe" + i);
                    fish.transform.SetParent(root.transform);
                    fish.transform.position = bounds.WorldBounds.center + new Vector3((i - (fishCount - 1) * 0.5f) * 0.06f, 0f, (i % 2 - 0.5f) * 0.1f);
                    fish.transform.rotation = Quaternion.Euler(0f, 40f + i * 83f, 0f);
                    fish.AddComponent<MeshRenderer>().sharedMaterial = material;
                    motors[i] = fish.AddComponent<FishMotor>();
                    Set(motors[i], "profile", profiles[i]);
                    Set(motors[i], "currentResponse", 0f);
                    var agent = fish.AddComponent<FishAgent>();
                    agent.Configure(school, 541 + i * 73);
                    typeof(FishMotor).GetMethod("Awake", Flags).Invoke(motors[i], null);
                    Require(school.Register(agent) == i, "註冊槽位與預期不符");
                }

                var step = typeof(FishSchool).GetMethod("Simulate", Flags);
                var dt = 1f / fps;
                var args = new object[] { dt };
                var previousPositions = new Vector3[fishCount];
                var previousForwards = new Vector3[fishCount];
                var travelled = new float[fishCount];
                var lowestGap = float.PositiveInfinity;
                var gapSum = 0.0;
                var gapSamples = 0;
                var backNearFloor = 0;
                var deepest = float.PositiveInfinity;
                var warmup = 30 * fps;
                var water = bounds.WorldBounds;
                for (var frame = 0; frame < 120 * fps; frame++)
                {
                    for (var i = 0; i < fishCount; i++)
                    {
                        previousPositions[i] = motors[i].transform.position;
                        previousForwards[i] = motors[i].transform.forward;
                    }
                    step.Invoke(school, args);
                    for (var i = 0; i < fishCount; i++)
                    {
                        var fish = motors[i].transform;
                        var gap = BodyGapAboveSubstrate(substrate, profiles[i], fish);
                        deepest = Mathf.Min(deepest, gap);
                        Require(gap >= -0.0005f, $"魚體穿進坡地底砂 {-gap * 1000f:F2} mm");
                        var reach = BodyHalfHeight(profiles[i]) + PitchReach(profiles[i]) * Mathf.Abs(fish.forward.y);
                        Require(fish.position.y + reach <= water.max.y + 1e-5f, "魚體伸出水面");
                        Require(school.HardClampCount == 0, "正常游動觸發硬夾回");
                        Require(Mathf.Abs(fish.forward.y) <= Mathf.Sin(25f * Mathf.Deg2Rad) + 0.001f, "導航俯仰超過限制");
                        Require(Vector3.Angle(previousForwards[i], fish.forward) <= profiles[i].MaxTurnRate * dt + 0.05f, "轉向瞬間反彈");
                        travelled[i] += Vector3.Distance(fish.position, previousPositions[i]);
                        if (frame < warmup || !bottomDweller) continue;
                        lowestGap = Mathf.Min(lowestGap, gap);
                        gapSum += gap;
                        gapSamples++;
                        // 後段（離缸中心往後 5 cm 以上，底砂比前緣高 3 cm 以上）也要貼底。
                        if (fish.position.z > 0.05f && gap < 0.03f) backNearFloor++;
                    }
                }

                var minTravelled = Mathf.Min(travelled);
                if (bottomDweller)
                {
                    var averageGap = (float)(gapSum / gapSamples);
                    Debug.Log($"[AQ-54] 坡地 {fps} fps／{speedMultiplier} 倍速度，鼠魚 {fishCount} 條：魚體下緣離底砂平均 {averageGap * 100f:F2} cm、" +
                        $"最低 {lowestGap * 100f:F2} cm；後段貼底樣本 {backNearFloor}；最短路程 {minTravelled:F2} m；夾回 {school.HardClampCount}");
                    // 門檻比平面（1.5 cm）寬：steering 讓魚中心保持在頭、尾、中心三點中最高的底砂上方
                    // 半身高加邊界俯仰位移（鼠魚約 1.7 cm），坡上較低的那一端離底砂自然較遠。
                    Require(lowestGap < 0.025f, "鼠魚沒有貼近坡地底砂");
                    Require(averageGap < 0.06f, "鼠魚平均離底砂太遠");
                    Require(backNearFloor > 0, "鼠魚沒有沿坡貼底游到後段");
                }
                else
                {
                    Debug.Log($"[AQ-54] 坡地 {fps} fps／{speedMultiplier} 倍速度，測試魚 {fishCount} 條：魚體下緣離底砂最低 {deepest * 100f:F2} cm；" +
                        $"最短路程 {minTravelled:F2} m；夾回 {school.HardClampCount}");
                }
                Require(minTravelled > 1f * Mathf.Min(speedMultiplier, 3f), "魚長時間停滯，總路程不足");
            }
            finally
            {
                var temporarySchool = root.GetComponent<FishSchool>();
                if (temporarySchool != null) temporarySchool.ReleaseBuffers();
                Object.DestroyImmediate(root);
                foreach (var profile in profiles)
                    if (profile != null) Object.DestroyImmediate(profile);
            }
        }

        /// <summary>
        /// 魚體下緣離底砂的最小距離：中心、頭、尾三點各自和底下的底砂高度比較（坡地用）。
        /// 頭尾沿魚的前向相距 PitchReach，下緣為該點高度減半身高。
        /// </summary>
        private static float BodyGapAboveSubstrate(SubstrateHeightfield substrate, FishProfile profile, Transform fish)
        {
            var halfHeight = BodyHalfHeight(profile);
            var reach = PitchReach(profile);
            var gap = float.PositiveInfinity;
            foreach (var along in new[] { 0f, 1f, -1f })
            {
                var point = fish.position + fish.forward * (reach * along);
                gap = Mathf.Min(gap, point.y - halfHeight - substrate.SampleSurfaceY(point));
            }
            return gap;
        }

        /// <summary>
        /// 魚中心可活動的範圍。
        /// 刻意在驗證端重算一次留白公式，而不是向 FishSchool 問答案：
        /// 公式若被改動，這裡就會發現不一致。
        /// </summary>
        private static Bounds CenterBounds(SwimBounds bounds, FishProfile profile)
        {
            var bodyLength = profile.BodyLength;
            var radius = Mathf.Max(
                FishNavigationSettings.Default.ClearanceBodyLengths * bodyLength,
                bodyLength * 0.9f + profile.WaveAmplitude + profile.MaxTurnBend);
            // 上下方向只留半身高加邊界俯仰角的頭尾位移（AQ-50）。
            var vertical = BodyHalfHeight(profile) +
                PitchReach(profile) * Mathf.Sin(FishNavigationSettings.Default.BoundaryPitch * Mathf.Deg2Rad);
            // 容差 0.01 mm：steering 的留白會乘上 lossyScale，而 lossyScale 由旋轉矩陣反算，
            // 依朝向在 0.99999994～1.0000007 之間浮動。硬夾回剛好落在角落時，
            // 兩邊只差最後一個位元就會被判定出界，曾讓驗證隨軌跡偶發失敗。
            var inset = bounds.WorldBounds;
            inset.size = Vector3.Max(Vector3.zero, inset.size - new Vector3(radius, vertical, radius) * 2f);
            inset.Expand(1e-5f);
            return inset;
        }

        private static float BodyHalfHeight(FishProfile profile) =>
            FishNavigationSettings.Default.BodyHalfHeightBodyLengths * profile.BodyLength;

        private static float PitchReach(FishProfile profile) => 0.9f * profile.BodyLength;

        /// <summary>
        /// 依目前的俯仰算出魚體上下緣，檢查頭尾沒有穿進底砂、也沒有伸出水面。
        /// 回傳魚體下緣離底砂的距離（公尺）。
        /// </summary>
        private static float RequireBodyInsideWater(SwimBounds bounds, FishProfile profile, Transform fish)
        {
            var water = bounds.WorldBounds;
            var reach = BodyHalfHeight(profile) + PitchReach(profile) * Mathf.Abs(fish.forward.y);
            var y = fish.position.y;
            Require(y - reach >= water.min.y - 1e-5f, $"魚體穿進底砂（下緣低於底砂 {(water.min.y - (y - reach)) * 1000f:F2} mm）");
            Require(y + reach <= water.max.y + 1e-5f, $"魚體伸出水面（上緣高於水面 {(y + reach - water.max.y) * 1000f:F2} mm）");
            return y - reach - water.min.y;
        }

        private static void Set(object target, string name, object value) => target.GetType().GetField(name, Flags).SetValue(target, value);
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-19] " + message);
        }
    }
}

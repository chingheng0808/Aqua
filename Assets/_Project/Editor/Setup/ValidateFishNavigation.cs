using System;
using System.Reflection;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Tank;
using UnityEditor;
using Unity.Mathematics;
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
                foreach (var fps in new[] { 60, 30 })
                {
                    ValidateInsideClearance(fps, "Assets/_Project/Data/FishProfile_Corydoras.asset", SwimObstacleShape.Box, false);
                    ValidateInsideClearance(fps, "Assets/_Project/Data/FishProfile_Corydoras.asset", SwimObstacleShape.Sphere, false);
                    ValidateInsideClearance(fps, "Assets/_Project/Data/FishProfile_NeonTetra.asset", SwimObstacleShape.Box, false);
                    ValidateInsideClearance(fps, "Assets/_Project/Data/FishProfile_Corydoras.asset", SwimObstacleShape.Box, true);
                    ValidateInsideClearance(fps, "Assets/_Project/Data/FishProfile_NeonTetra.asset", SwimObstacleShape.Box, true);
                    ValidateShowcasePocket(fps);
                }
                ValidateBottomBehavior(30, 300f, false);
                ValidateBottomBehavior(60, 120f, false);
                ValidateBottomBehavior(60, 180f, true);
                ValidateLowFrameRateTank(10, 300f);
                ValidateLowFrameRateTank(30, 120f);
                Debug.Log("[AQ-98] 鼠魚底棲行為驗證通過：5 條鼠魚 30 fps 5 分鐘與 60 fps 2 分鐘，以及缸的左三分之一種滿紅蝴蝶時 60 fps 3 分鐘；底層時間 ≥ 70%，有翻土與吸附缸壁事件，翻土點不在水草冠層底下，魚體不穿出水體與玻璃，零硬夾回。");
                Debug.Log("[AQ-120] 低幀率完整魚缸驗證通過：坡地底砂、鼠魚底棲行為與燈科魚群，10 fps 5 分鐘與 30 fps 2 分鐘零硬夾回，魚體不穿進底砂、不伸出水面。");
                Debug.Log("[AQ-99] 障礙物留白脫困驗證通過：鼠魚與燈科魚生在造景物留白內（含夾在造景物與前玻璃之間、兩邊留白重疊，以及 Showcase 石頭與沉木圍成的口袋），航向略朝向或正對障礙物，60／30 fps 都在時限內恢復游速並離開留白，零硬夾回。");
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
                    var initialAmplitude = block.GetFloat("_Amplitude");
                    Require(initialAmplitude > 0f && initialAmplitude < profiles[i].WaveAmplitude * 0.3f,
                        "舊有物種資料未套用滑行預設振幅");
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
                        Require(CenterBounds(bounds, profiles[i], SizeOf(motors[i].transform)).Contains(current), "魚中心超出留白邊界");
                        RequireBodyInsideWater(bounds, profiles[i], motors[i].transform);
                        Require(school.HardClampCount == 0, "正常游動觸發硬夾回");
                        Require(Mathf.Abs(motors[i].transform.forward.y) <= Mathf.Sin(25f * Mathf.Deg2Rad) + 0.001f, "導航俯仰超過限制");
                        Require(Vector3.Angle(previousForwards[i], motors[i].transform.forward) <= profiles[i].MaxTurnRate * dt + 0.05f, "轉向瞬間反彈");
                        Require(renderers[i].sharedMaterial == material, "產生獨立材質");
                        renderers[i].GetPropertyBlock(block);
                        Require(school.TryGetMotorState(i, out var motorState), "取不到群游振幅狀態");
                        var amplitudeScale = Mathf.Lerp(profiles[i].CoastWaveAmplitudeScale, 1f, motorState.TailBeatDrive);
                        Require(Mathf.Abs(block.GetFloat("_Amplitude") - profiles[i].WaveAmplitude * amplitudeScale) < 0.00001f,
                            "逐魚振幅未配合群游的衝刺與滑行");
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
                Require(CenterBounds(bounds, profiles[0], SizeOf(motors[0].transform)).Contains(motors[0].transform.position) && school.HardClampCount == 1, "越界保險未復原");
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
                // 這裡驗證貼底與脫困的導航本身，關閉鼠魚的底棲行為（AQ-98 另有情境）：翻土、貼玻璃會刻意超過 25° 俯仰與一般留白。
                Set(profile, "bottomBehavior", false);
                // 驗證貼底留白的幾何，不加個體差異（AQ-146）；含個體差異的整合情境見 AQ-98、AQ-120。
                Set(profile, "variation", FishVariation.None);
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
                        Require(CenterBounds(bounds, profile, SizeOf(fish)).Contains(fish.position), "魚中心超出留白邊界");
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
                    // 這裡驗證貼底與脫困的導航本身，關閉鼠魚的底棲行為（AQ-98 另有情境）：翻土、貼玻璃會刻意超過 25° 俯仰與一般留白。
                    Set(profiles[i], "bottomBehavior", false);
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
                        var reach = BodyHalfHeight(profiles[i], SizeOf(fish)) + PitchReach(profiles[i], SizeOf(fish)) * Mathf.Abs(fish.forward.y);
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
        /// 魚生在造景物的避讓留白內（AQ-99）。每條魚單獨模擬，離表面只有 0.6 倍留白，
        /// 航向從幾乎平行表面（朝內 10°）到正對表面，底層與中層各一條：
        /// 2 秒內要恢復游速（正對表面時要先轉約 90°），時限內魚中心要離開留白，全程零硬夾回。
        ///
        /// nearGlass 重現 Showcase 卡住的情況：造景物離前玻璃 1.9 倍留白，兩邊的留白重疊，
        /// 魚夾在中間離造景物 0.7 倍留白。缸壁最後處理，把期望方向壓回略朝向造景物；
        /// 修正前限速因此永遠是 0，魚停在原地。修正後要沿表面滑出夾縫。
        /// </summary>
        private static void ValidateInsideClearance(int fps, string profilePath, SwimObstacleShape shape, bool nearGlass)
        {
            var source = AssetDatabase.LoadAssetAtPath<FishProfile>(profilePath);
            Require(source != null, "請先執行 Build Fish Species");
            var bodyLength = source.BodyLength;
            var clearance = Mathf.Max(
                FishNavigationSettings.Default.ClearanceBodyLengths * bodyLength,
                bodyLength * 0.9f + source.WaveAmplitude + source.MaxTurnBend);
            var timeLimit = nearGlass ? 12f : 4f;
            var slowestExit = 0f;
            var cases = 0;
            foreach (var azimuth in nearGlass ? new[] { 180f } : new[] { 0f, 90f, 200f, 300f })
            foreach (var inward in new[] { 10f, 35f, 90f })
            foreach (var level in new[] { 0f, 0.5f })
            {
                cases++;
                UnityEngine.Random.InitState(9900 + fps + cases);
                var root = new GameObject("__AQ99Validation") { hideFlags = HideFlags.HideAndDontSave };
                FishProfile profile = null;
                try
                {
                    root.transform.position = new Vector3(0f, 0.7f, 0f);
                    var bounds = root.AddComponent<SwimBounds>();
                    bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                    var water = bounds.WorldBounds;
                    var school = root.AddComponent<FishSchool>();
                    school.Configure(bounds);

                    // 放在底砂上的石頭：盒子 14×10×12 cm 斜 25°（貼近玻璃時不斜），或半徑 6 cm、中心略低於底層魚的球。
                    var rock = new GameObject("Rock");
                    rock.transform.SetParent(root.transform);
                    var rockZ = nearGlass ? water.min.z + clearance * 1.9f + 0.06f : water.center.z;
                    if (shape == SwimObstacleShape.Box)
                    {
                        rock.transform.position = new Vector3(water.center.x, water.min.y + 0.05f, rockZ);
                        rock.transform.rotation = Quaternion.Euler(0f, nearGlass ? 0f : 25f, 0f);
                        rock.transform.localScale = new Vector3(0.14f, 0.1f, 0.12f);
                    }
                    else
                    {
                        rock.transform.position = new Vector3(water.center.x, water.min.y + 0.01f, rockZ);
                        rock.transform.localScale = Vector3.one * 0.12f;
                    }
                    var obstacle = rock.AddComponent<SwimObstacle>();
                    obstacle.Configure(school, shape);
                    school.RegisterObstacle(obstacle);
                    var data = obstacle.Bake();

                    profile = Object.Instantiate(source);
                    // 這裡驗證貼底與脫困的導航本身，關閉鼠魚的底棲行為（AQ-98 另有情境）：翻土、貼玻璃會刻意超過 25° 俯仰與一般留白。
                    Set(profile, "bottomBehavior", false);
                    // 單一探測魚驗證留白與脫困的幾何，不加個體差異（AQ-146）。
                    Set(profile, "variation", FishVariation.None);
                    var centerBounds = CenterBounds(bounds, profile);
                    // 從障礙物中心沿方位角往外，找到離表面指定倍數留白的位置。
                    var direction = Quaternion.Euler(0f, azimuth, 0f) * Vector3.forward;
                    var y = Mathf.Lerp(centerBounds.min.y + 0.002f, rock.transform.position.y + 0.06f, level);
                    var origin = new Vector3(data.Center.x, y, data.Center.z);
                    var start = origin;
                    for (var t = 0f; t < 0.5f; t += 0.0005f)
                    {
                        start = origin + direction * t;
                        if (data.Distance(start, out _) >= clearance * (nearGlass ? 0.7f : 0.6f)) break;
                    }
                    Require(centerBounds.Contains(start), "測試起點在缸壁留白外");
                    data.Distance(start, out var normal);
                    var outward = new Vector3(normal.x, 0f, normal.z).normalized;
                    var tangent = Vector3.Cross(Vector3.up, outward);
                    var heading = tangent * Mathf.Cos(inward * Mathf.Deg2Rad) - outward * Mathf.Sin(inward * Mathf.Deg2Rad);

                    var fish = new GameObject("Probe");
                    fish.transform.SetParent(root.transform);
                    fish.transform.position = start;
                    fish.transform.rotation = Quaternion.LookRotation(heading, Vector3.up);
                    fish.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
                    var motor = fish.AddComponent<FishMotor>();
                    Set(motor, "profile", profile);
                    Set(motor, "currentResponse", 0f);
                    var agent = fish.AddComponent<FishAgent>();
                    agent.Configure(school, 4111 + cases * 17);
                    typeof(FishMotor).GetMethod("Awake", Flags).Invoke(motor, null);
                    Require(school.Register(agent) == 0, "註冊槽位與預期不符");

                    var step = typeof(FishSchool).GetMethod("Simulate", Flags);
                    var args = new object[] { 1f / fps };
                    var movedAt = -1f;
                    var exitedAt = -1f;
                    for (var frame = 0; frame < timeLimit * fps && exitedAt < 0f; frame++)
                    {
                        step.Invoke(school, args);
                        var time = (frame + 1f) / fps;
                        if (movedAt < 0f && motor.Speed > 0.2f * profile.CruiseSpeed) movedAt = time;
                        if (data.Distance(fish.transform.position, out _) >= clearance - 1e-4f) exitedAt = time;
                        Require(school.HardClampCount == 0, "脫困時觸發硬夾回");
                    }
                    var label = $"{fps} fps／{source.name}／{shape}{(nearGlass ? "／貼近玻璃" : "")}／方位 {azimuth}°、朝內 {inward}°、{(level > 0f ? "中層" : "底層")}";
                    Require(movedAt >= 0f && movedAt <= 2f, $"魚在留白內被限速卡住：{label}，2 秒內游速未恢復（目前 {motor.Speed * 100f:F2} cm/s）");
                    Require(exitedAt >= 0f, $"魚沒有離開留白：{label}，{timeLimit} 秒後離障礙物表面 {data.Distance(fish.transform.position, out _) * 100f:F2} cm（留白 {clearance * 100f:F2} cm）");
                    slowestExit = Mathf.Max(slowestExit, exitedAt);
                }
                finally
                {
                    var temporarySchool = root.GetComponent<FishSchool>();
                    if (temporarySchool != null) temporarySchool.ReleaseBuffers();
                    Object.DestroyImmediate(root);
                    if (profile != null) Object.DestroyImmediate(profile);
                }
            }
            Debug.Log($"[AQ-99] {fps} fps／{source.name}／{shape}{(nearGlass ? "／貼近玻璃" : "")}：{cases} 個起始狀態都脫離留白，最慢 {slowestExit:F2} 秒");
        }

        /// <summary>
        /// Showcase 實測卡住的口袋（AQ-99）：鼠魚在兩顆青龍石與沉木之間，貼著青龍石 2 的留白邊界、
        /// 略在青龍石 0 的留白內。造景物的法線都帶向上分量，舊的切線（水平 side 投影到法線平面）
        /// 因此大幅朝下，把魚壓向底砂，水平方向又轉不出去，限速為 0、俯仰逐幀上下翻轉。
        /// 避障盒的中心、旋轉與半尺寸取自 Showcase 烘出的資料，缸底與 Showcase 該處的底砂幾乎同高（0.758／0.759 m）；
        /// 沉木的 4 個盒子設為同一組（AQ-102）。
        /// 修正後魚先沿表面滑行，在口袋深處停住時由卡住保險接手、轉向開闊處游出。
        /// 要求 2 秒內恢復游速、15 秒內游離起點 5 cm 以上且曾離開所有留白、
        /// 連續停住不超過 2.5 秒（保險 1 秒後啟動，加上最多約 1.5 秒的原地轉身），全程零硬夾回。
        /// </summary>
        private static void ValidateShowcasePocket(int fps)
        {
            var boxes = new[]
            {
                // 青龍石 2、青龍石 0、沉木 Obstacle_10／11／0／4
                (new Vector3(-0.07727921f, 0.8165117f, 0.0257934555f), new Quaternion(0.0362310372f, 0.177242413f, -0.09476748f, 0.9789237f), new Vector3(0.0491626672f, 0.07989107f, 0.04666852f)),
                (new Vector3(-0.179935724f, 0.77509284f, -0.0509450249f), new Quaternion(0f, 0.819152f, 0f, -0.57357645f), new Vector3(0.0264827479f, 0.035885103f, 0.027500879f)),
                (new Vector3(-0.2420382f, 0.794114f, 0.1231393f), new Quaternion(0.126973644f, 0.9345658f, 0.3100674f, -0.119677231f), new Vector3(0.00720000034f, 0.00720000034f, 0.0221551266f)),
                (new Vector3(-0.246316507f, 0.790119767f, 0.159183443f), new Quaternion(-0.192529455f, -0.2066944f, -0.147360235f, 0.9478898f), new Vector3(0.00720000127f, 0.007200001f, 0.0223504119f)),
                (new Vector3(-0.242592379f, 0.8214001f, 0.158898875f), new Quaternion(-0.500772953f, -0.208511859f, -0.25027895f, 0.801941156f), new Vector3(0.0099f, 0.009899999f, 0.0449555926f)),
                (new Vector3(-0.245623738f, 0.863832235f, 0.185068518f), new Quaternion(-0.450851232f, -0.153116822f, -0.197267413f, 0.8569562f), new Vector3(0.00467775f, 0.0046777497f, 0.0349524f)),
            };
            var source = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_Corydoras.asset");
            Require(source != null, "請先執行 Build Fish Species");
            var clearance = Mathf.Max(
                FishNavigationSettings.Default.ClearanceBodyLengths * source.BodyLength,
                source.BodyLength * 0.9f + source.WaveAmplitude + source.MaxTurnBend);
            var root = new GameObject("__AQ99Pocket") { hideFlags = HideFlags.HideAndDontSave };
            FishProfile profile = null;
            try
            {
                // 與 Showcase 相同的水平範圍與水面，缸底 0.758 m。
                root.transform.position = new Vector3(0f, 0.7f, 0f);
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                var school = root.AddComponent<FishSchool>();
                school.Configure(bounds);
                var data = new FishObstacleData[boxes.Length];
                GameObject wood = null;
                for (var i = 0; i < boxes.Length; i++)
                {
                    var rock = new GameObject("Obstacle" + i);
                    rock.transform.SetParent(root.transform);
                    rock.transform.SetPositionAndRotation(boxes[i].Item1, boxes[i].Item2);
                    var obstacle = rock.AddComponent<SwimObstacle>();
                    obstacle.ConfigureBox(school, Vector3.zero, boxes[i].Item3 * 2f);
                    // 沉木的 4 個避障盒屬於同一個造景物（AQ-102），和 Showcase 裡掛在同一個 HardscapeObject 下相同。
                    if (i >= 2)
                    {
                        wood ??= rock;
                        obstacle.SetGroup(wood);
                    }
                    school.RegisterObstacle(obstacle);
                    data[i] = obstacle.Bake();
                }

                profile = Object.Instantiate(source);
                // 這裡驗證貼底與脫困的導航本身，關閉鼠魚的底棲行為（AQ-98 另有情境）：翻土、貼玻璃會刻意超過 25° 俯仰與一般留白。
                Set(profile, "bottomBehavior", false);
                var fish = new GameObject("Probe");
                fish.transform.SetParent(root.transform);
                var start = new Vector3(-0.199946791f, 0.8286149f, 0.0263988283f);
                fish.transform.SetPositionAndRotation(start, Quaternion.LookRotation(new Vector3(0.839578f, -0.09070933f, 0.535612464f), Vector3.up));
                fish.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
                var motor = fish.AddComponent<FishMotor>();
                Set(motor, "profile", profile);
                Set(motor, "currentResponse", 0f);
                var agent = fish.AddComponent<FishAgent>();
                agent.Configure(school, 9701 + 4 * 137);
                typeof(FishMotor).GetMethod("Awake", Flags).Invoke(motor, null);
                Require(school.Register(agent) == 0, "註冊槽位與預期不符");
                Require(CenterBounds(bounds, profile).Contains(start), "口袋起點在缸壁留白外");

                var step = typeof(FishSchool).GetMethod("Simulate", Flags);
                var args = new object[] { 1f / fps };
                var movedAt = -1f;
                var exitedAt = -1f;
                var farthest = 0f;
                var stalledSince = 0f;
                var longestStall = 0f;
                for (var frame = 0; frame < 15 * fps; frame++)
                {
                    step.Invoke(school, args);
                    var time = (frame + 1f) / fps;
                    var position = fish.transform.position;
                    var moving = motor.Speed > 0.2f * profile.CruiseSpeed;
                    if (movedAt < 0f && moving) movedAt = time;
                    if (moving) stalledSince = time;
                    longestStall = Mathf.Max(longestStall, time - stalledSince);
                    var nearest = float.PositiveInfinity;
                    foreach (var box in data) nearest = Mathf.Min(nearest, box.Distance(position, out _));
                    if (exitedAt < 0f && nearest >= clearance - 1e-4f) exitedAt = time;
                    farthest = Mathf.Max(farthest, (position - start).magnitude);
                    Require(school.HardClampCount == 0, "口袋脫困時觸發硬夾回");
                }
                var label = $"{fps} fps／Showcase 口袋";
                Require(movedAt >= 0f && movedAt <= 2f, $"魚在留白內被限速卡住：{label}，2 秒內游速未恢復（目前 {motor.Speed * 100f:F2} cm/s）");
                Require(exitedAt >= 0f && farthest > 0.05f, $"魚沒有游出口袋：{label}，15 秒內最遠離起點 {farthest * 100f:F2} cm");
                Require(longestStall <= 2.5f, $"魚在口袋裡停住太久：{label}，最長連續 {longestStall:F2} 秒");
                Debug.Log($"[AQ-99] {label}：{movedAt:F2} 秒恢復游速、{exitedAt:F2} 秒離開所有留白，最長連續停住 {longestStall:F2} 秒，最遠離起點 {farthest * 100f:F1} cm");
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
        /// 鼠魚的底棲行為（AQ-98）：貼底滑行、停下翻土、吸附缸壁、偶爾上浮換氣。
        /// 5 條鼠魚從缸中央高度出發，統計魚體下緣（依俯仰算頭尾）離底砂 2 cm 內的時間比例，
        /// 並檢查翻土與吸附缸壁的事件、頭尾與體側不穿出水體與玻璃、零硬夾回。
        /// </summary>
        /// <summary>
        /// 鼠魚底棲行為（AQ-98）。withPlants：缸的左三分之一種滿紅蝴蝶（水草是軟障礙，會把魚往上推），
        /// 其中一條鼠魚生在草叢裡；目標點與翻土點要避開冠層底下，底層時間與事件數的要求不變。
        /// </summary>
        private static void ValidateBottomBehavior(int fps, float seconds, bool withPlants)
        {
            const int FishCount = 5;
            UnityEngine.Random.InitState(9800 + fps);
            var root = new GameObject("__AQ98Validation") { hideFlags = HideFlags.HideAndDontSave };
            FishProfile profile = null;
            try
            {
                root.transform.position = new Vector3(0f, 0.7f, 0f);
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                var water = bounds.WorldBounds;
                var source = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_Corydoras.asset");
                Require(source != null, "請先執行 Build Fish Species");
                Require(source.BottomBehavior, "鼠魚沒有開啟底棲行為，請重新執行 Build Fish Species");
                profile = Object.Instantiate(source);
                var material = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);

                var school = root.AddComponent<FishSchool>();
                school.Configure(bounds);
                var cover = default(PlantCoverSampler);
                if (withPlants)
                {
                    var rotala = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.RotalaPath);
                    Require(rotala != null, "請先執行 Build Plant Species");
                    var field = new GameObject("Plants").AddComponent<PlantField>();
                    field.transform.SetParent(root.transform, false);
                    var random = new System.Random(98);
                    for (var x = water.min.x + 0.01f; x <= water.min.x + 0.3f; x += 0.02f)
                    for (var z = water.min.z + 0.01f; z <= water.max.z - 0.01f; z += 0.02f)
                        field.Add(rotala, random.Next(rotala.VariantCount),
                            new Vector3(x + ((float)random.NextDouble() - 0.5f) * 0.006f, water.min.y, z + ((float)random.NextDouble() - 0.5f) * 0.006f),
                            (float)random.NextDouble() * 360f, 1f, 0.5f);
                    typeof(FishSchool).GetField("plants", Flags).SetValue(school, field);
                    cover = field.CreateCoverSampler();
                    Require(cover.Valid, "覆蓋格沒有建立");
                }
                var motors = new FishMotor[FishCount];
                for (var i = 0; i < FishCount; i++)
                {
                    var fish = new GameObject("Probe" + i);
                    fish.transform.SetParent(root.transform);
                    fish.transform.position = water.center + new Vector3((i - 2) * 0.14f, 0.02f, (i % 2 - 0.5f) * 0.12f);
                    fish.transform.rotation = Quaternion.Euler(0f, 30f + i * 71f, 0f);
                    fish.AddComponent<MeshRenderer>().sharedMaterial = material;
                    motors[i] = fish.AddComponent<FishMotor>();
                    Set(motors[i], "profile", profile);
                    Set(motors[i], "currentResponse", 0f);
                    var agent = fish.AddComponent<FishAgent>();
                    agent.Configure(school, 7301 + i * 97);
                    typeof(FishMotor).GetMethod("Awake", Flags).Invoke(motors[i], null);
                    Require(school.Register(agent) == i, "註冊槽位與預期不符");
                }

                var step = typeof(FishSchool).GetMethod("Simulate", Flags);
                var args = new object[] { 1f / fps };
                var warmup = 20 * fps;
                var samples = 0;
                var bottom = 0;
                var stateSamples = new int[4];
                var stateBottom = new int[4];
                var stateGap = new double[4];
                var digSamples = 0;
                var digCovered = 0;
                var maxDown = 0f;
                var maxUp = 0f;
                for (var frame = 0; frame < seconds * fps; frame++)
                {
                    step.Invoke(school, args);
                    if (school.HardClampCount != 0)
                    {
                        var detail = "";
                        for (var i = 0; i < FishCount; i++)
                        {
                            school.TryGetBehaviorInfo(i, out var b, out var ph, out _, out _, out _);
                            var f = motors[i].transform;
                            detail += $"\n  魚 {i}：行為 {b}／階段 {ph}、位置 {f.position:F3}、離水底 {(f.position.y - water.min.y) * 100f:F2} cm、俯仰 {Mathf.Asin(Mathf.Clamp(f.forward.y, -1f, 1f)) * Mathf.Rad2Deg:F1}°";
                        }
                        Require(false, $"底棲行為觸發硬夾回（第 {frame} 幀）{detail}");
                    }
                    for (var i = 0; i < FishCount; i++)
                    {
                        var fish = motors[i].transform;
                        var gap = RequireBodyInsideWater(bounds, profile, fish);
                        // 頭尾與體側不穿出玻璃：頭、尾兩端與魚中心都要在水體的水平範圍內，體側至少留半個體寬。
                        foreach (var end in new[] { 1f, -1f })
                        {
                            var point = fish.position + fish.forward * (PitchReach(profile, SizeOf(fish)) * end);
                            Require(point.x > water.min.x - 1e-4f && point.x < water.max.x + 1e-4f &&
                                    point.z > water.min.z - 1e-4f && point.z < water.max.z + 1e-4f,
                                $"鼠魚的{(end > 0f ? "頭" : "尾")}穿出玻璃（{point}）");
                        }
                        var side = Mathf.Min(Mathf.Min(fish.position.x - water.min.x, water.max.x - fish.position.x),
                            Mathf.Min(fish.position.z - water.min.z, water.max.z - fish.position.z));
                        Require(side > BodyHalfHeight(profile, SizeOf(fish)) * 0.5f, $"鼠魚的體側貼進玻璃（魚中心離玻璃 {side * 100f:F2} cm）");
                        var pitch = Mathf.Asin(Mathf.Clamp(fish.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                        maxDown = Mathf.Max(maxDown, -pitch);
                        maxUp = Mathf.Max(maxUp, pitch);
                        if (frame < warmup) continue;
                        samples++;
                        school.TryGetBehaviorInfo(i, out var state, out var phase, out _, out _, out _);
                        stateSamples[state]++;
                        if (state == FishBehavior.Forage && phase == 1)
                        {
                            digSamples++;
                            if (cover.Valid)
                            {
                                var canopy = cover.Sample(new float2(fish.position.x, fish.position.z));
                                if (canopy.x > 0.2f && canopy.y > fish.position.y) digCovered++;
                            }
                        }
                        stateGap[state] += gap;
                        if (gap < 0.02f) { bottom++; stateBottom[state]++; }
                    }
                }

                int forage = 0, cling = 0, breathe = 0;
                for (var i = 0; i < FishCount; i++)
                {
                    Require(school.TryGetBehaviorInfo(i, out _, out _, out var f, out var c, out var b), "取不到行為狀態");
                    forage += f;
                    cling += c;
                    breathe += b;
                }
                var bottomRatio = (float)bottom / samples;
                Debug.Log($"[AQ-98] {(withPlants ? "左三分之一種紅蝴蝶，" : "")}{fps} fps／{seconds:F0} 秒，鼠魚 {FishCount} 條：底層（下緣離底砂 2 cm 內）{bottomRatio:P1}；" +
                          $"翻土 {forage} 次（在冠層底下 {(digSamples > 0 ? (float)digCovered / digSamples : 0f):P1}）、吸附缸壁 {cling} 次、上浮換氣 {breathe} 次；頭朝下最大 {maxDown:F0}°、頭朝上最大 {maxUp:F0}°；夾回 {school.HardClampCount}；" +
                          $"時間占比（底層比例）滑行 {Share(0)}、翻土 {Share(1)}、吸附 {Share(2)}、換氣 {Share(3)}");
                string Share(int state) => $"{(float)stateSamples[state] / samples:P0}（{(stateSamples[state] > 0 ? (float)stateBottom[state] / stateSamples[state] : 0f):P0}、平均 {(stateSamples[state] > 0 ? stateGap[state] / stateSamples[state] * 100.0 : 0.0):F1} cm）";
                Require(bottomRatio >= 0.7f, $"鼠魚待在底層的時間不足（{bottomRatio:P1}）");
                Require(forage >= FishCount, $"翻土事件太少（{forage} 次）");
                Require(cling >= 1, "沒有吸附缸壁的事件");
                Require(digCovered <= digSamples * 0.02f, $"翻土點在水草冠層底下（{digCovered}／{digSamples} 個樣本）");
                Require(maxDown > 25f, $"翻土時頭沒有朝下（最大 {maxDown:F0}°）");
                Require(maxUp > 40f, $"吸附缸壁時頭沒有朝上（最大 {maxUp:F0}°）");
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
        /// 低幀率的完整魚缸（AQ-120）：坡地底砂上 6 條開啟底棲行為的鼠魚（翻土、吸附缸壁、上浮換氣）與 14 條燈科魚，
        /// 以 Game 場景在 Editor 背景節流時的步長（10 fps）長時間模擬：零硬夾回、魚體不穿進底砂、不伸出水面。
        /// 修正前鼠魚在坡上起伏處爬坡時，夾制用「三點最高的底砂 + 最大俯仰下沉」把魚持續往上推。
        /// </summary>
        private static void ValidateLowFrameRateTank(int fps, float seconds)
        {
            const int CoryCount = 6;
            const int NeonCount = 14;
            const int FishCount = CoryCount + NeonCount;
            UnityEngine.Random.InitState(12000 + fps);
            var root = new GameObject("__AQ120Validation") { hideFlags = HideFlags.HideAndDontSave };
            var profiles = new FishProfile[2];
            try
            {
                root.transform.position = new Vector3(0f, 0.7f, 0f);
                var substrateObject = new GameObject("Substrate", typeof(MeshFilter), typeof(MeshRenderer))
                    { hideFlags = HideFlags.HideAndDontSave };
                substrateObject.transform.SetParent(root.transform, false);
                substrateObject.transform.localPosition = new Vector3(0f, 0.008f, 0f);
                var substrate = substrateObject.AddComponent<SubstrateHeightfield>();
                substrate.Configure(new Vector2(0.884f, 0.434f));
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, substrate.MinHeight, 0.03f);
                var water = bounds.WorldBounds;

                profiles[0] = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_Corydoras.asset"));
                profiles[1] = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_NeonTetra.asset"));
                Require(profiles[0] != null && profiles[1] != null && profiles[0].BottomBehavior, "請先執行 Build Fish Species");
                var material = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
                var school = root.AddComponent<FishSchool>();
                school.Configure(bounds, substrate);
                var motors = new FishMotor[FishCount];
                for (var i = 0; i < FishCount; i++)
                {
                    var cory = i < CoryCount;
                    var fish = new GameObject((cory ? "Cory" : "Neon") + i);
                    fish.transform.SetParent(root.transform);
                    var column = cory ? i : i - CoryCount;
                    var spread = cory ? CoryCount : NeonCount;
                    fish.transform.position = water.center + new Vector3((column - (spread - 1) * 0.5f) * (cory ? 0.1f : 0.04f),
                        cory ? 0f : 0.08f, (column % 3 - 1) * 0.08f);
                    fish.transform.rotation = Quaternion.Euler(0f, 25f + i * 67f, 0f);
                    fish.AddComponent<MeshRenderer>().sharedMaterial = material;
                    motors[i] = fish.AddComponent<FishMotor>();
                    Set(motors[i], "profile", profiles[cory ? 0 : 1]);
                    Set(motors[i], "currentResponse", 0f);
                    var agent = fish.AddComponent<FishAgent>();
                    agent.Configure(school, 12011 + i * 89);
                    typeof(FishMotor).GetMethod("Awake", Flags).Invoke(motors[i], null);
                    Require(school.Register(agent) == i, "註冊槽位與預期不符");
                }

                var step = typeof(FishSchool).GetMethod("Simulate", Flags);
                var args = new object[] { 1f / fps };
                var deepest = float.PositiveInfinity;
                for (var frame = 0; frame < seconds * fps; frame++)
                {
                    var before = new Vector3[FishCount];
                    var beforeForward = new Vector3[FishCount];
                    for (var i = 0; i < FishCount; i++)
                    {
                        before[i] = motors[i].transform.position;
                        beforeForward[i] = motors[i].transform.forward;
                    }
                    step.Invoke(school, args);
                    if (school.HardClampCount != 0)
                    {
                        var detail = "";
                        for (var i = 0; i < FishCount; i++)
                        {
                            var f = motors[i].transform;
                            school.TryGetBehaviorInfo(i, out var b, out var ph, out _, out _, out _);
                            detail += $"\n  {f.name}：行為 {b}／{ph}、{before[i]:F4} → {f.position:F4}、前向 {beforeForward[i]:F3} → {f.forward:F3}、速度 {motors[i].Speed * 100f:F2} cm/s";
                        }
                        Require(false, $"{fps} fps 第 {frame} 幀觸發硬夾回{detail}");
                    }
                    for (var i = 0; i < FishCount; i++)
                    {
                        var fish = motors[i].transform;
                        var profile = profiles[i < CoryCount ? 0 : 1];
                        var gap = BodyGapAboveSubstrate(substrate, profile, fish);
                        deepest = Mathf.Min(deepest, gap);
                        Require(gap >= -0.0005f, $"{fish.name} 魚體穿進坡地底砂 {-gap * 1000f:F2} mm");
                        var reach = BodyHalfHeight(profile, SizeOf(fish)) + PitchReach(profile, SizeOf(fish)) * Mathf.Abs(fish.forward.y);
                        Require(fish.position.y + reach <= water.max.y + 1e-5f, $"{fish.name} 魚體伸出水面");
                    }
                }
                int forage = 0, cling = 0, breathe = 0;
                for (var i = 0; i < CoryCount; i++)
                {
                    school.TryGetBehaviorInfo(i, out _, out _, out var f, out var c, out var b);
                    forage += f;
                    cling += c;
                    breathe += b;
                }
                Debug.Log($"[AQ-120] 低幀率完整魚缸 {fps} fps／{seconds:F0} 秒：鼠魚 {CoryCount}、燈科魚 {NeonCount}；翻土 {forage}、吸附缸壁 {cling}、換氣 {breathe} 次；" +
                          $"魚體下緣離底砂最低 {deepest * 1000f:F2} mm；夾回 {school.HardClampCount}");
                Require(forage >= CoryCount && cling >= 1, $"底棲行為沒有發生（翻土 {forage}、吸附 {cling}）");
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
            // 以這條魚的實際體長（含 AQ-146 個體差異）計算半身高與頭尾的距離。
            var length = fish.TryGetComponent<FishMotor>(out var motor) && motor.Profile != null ? motor.BodyLength : profile.BodyLength;
            var halfHeight = FishNavigationSettings.Default.BodyHalfHeightBodyLengths * length;
            var reach = 0.9f * length;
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
        /// <param name="size">這條魚的體長倍率（AQ-146 個體差異），留白與 steering 一樣依體長縮放。</param>
        private static Bounds CenterBounds(SwimBounds bounds, FishProfile profile, float size = 1f)
        {
            var bodyLength = profile.BodyLength * size;
            var radius = Mathf.Max(
                FishNavigationSettings.Default.ClearanceBodyLengths * bodyLength * (profile.TailReachBodyLengths / 0.9f),
                bodyLength * profile.TailReachBodyLengths + (profile.WaveAmplitude + profile.MaxTurnBend) * size);
            // 上下方向只留半身高加邊界俯仰角的頭尾位移（AQ-50）；物種有較小的俯仰上限時取較小者（AQ-149）。
            var boundaryPitch = Mathf.Min(FishNavigationSettings.Default.BoundaryPitch, profile.MaxPitchDegrees(FishNavigationSettings.Default.MaxPitch));
            var vertical = BodyHalfHeight(profile, size) +
                PitchReach(profile, size) * Mathf.Sin(boundaryPitch * Mathf.Deg2Rad);
            // 容差 0.01 mm：steering 的留白會乘上 lossyScale，而 lossyScale 由旋轉矩陣反算，
            // 依朝向在 0.99999994～1.0000007 之間浮動。硬夾回剛好落在角落時，
            // 兩邊只差最後一個位元就會被判定出界，曾讓驗證隨軌跡偶發失敗。
            var inset = bounds.WorldBounds;
            inset.size = Vector3.Max(Vector3.zero, inset.size - new Vector3(radius, vertical, radius) * 2f);
            inset.Expand(1e-5f);
            return inset;
        }

        // 物種的半高與頭尾距離（AQ-149 游泳風格）；沒有設定時與導航預設相同。
        private static float BodyHalfHeight(FishProfile profile, float size = 1f) =>
            profile.BodyHalfHeightBodyLengths(FishNavigationSettings.Default.BodyHalfHeightBodyLengths) * profile.BodyLength * size;

        private static float PitchReach(FishProfile profile, float size = 1f) => profile.TailReachBodyLengths * profile.BodyLength * size;

        /// <summary>這條魚的體長倍率（AQ-146 個體差異）；沒有 FishMotor 時為 1。</summary>
        private static float SizeOf(Transform fish) =>
            fish != null && fish.TryGetComponent<FishMotor>(out var motor) && motor.Profile != null ? motor.Individual.Size : 1f;

        /// <summary>
        /// 依目前的俯仰算出魚體上下緣，檢查頭尾沒有穿進底砂、也沒有伸出水面。
        /// 回傳魚體下緣離底砂的距離（公尺）。
        /// </summary>
        private static float RequireBodyInsideWater(SwimBounds bounds, FishProfile profile, Transform fish)
        {
            var size = SizeOf(fish);
            var water = bounds.WorldBounds;
            var reach = BodyHalfHeight(profile, size) + PitchReach(profile, size) * Mathf.Abs(fish.forward.y);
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

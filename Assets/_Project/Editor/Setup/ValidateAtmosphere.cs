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
    /// <summary>固定步長驗證正式運算，不需新增測試套件，不更動已開啟的魚缸。</summary>
    public static class ValidateAtmosphere
    {
        private const float MaxPitch = 7f * Mathf.Deg2Rad;
        private const float MaxRoll = 8f * Mathf.Deg2Rad;

        [MenuItem("Aquarium/Validation/Validate Atmosphere")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請停止 Play 再執行氛圍固定步長驗證。"); return;
            }
            var root = new GameObject("__AtmosphereValidation") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                // 遠離實際魚缸，驗證共用 API 不會選到既有場景流場。
                root.transform.position = new Vector3(100f, 100f, 100f);
                var water = root.AddComponent<WaterBody>();
                water.Configure(Vector3.zero, new Vector3(0.9f, 0.45f, 0.45f));
                var sourceObject = new GameObject("Source") { hideFlags = HideFlags.HideAndDontSave };
                sourceObject.transform.SetParent(root.transform, false);
                sourceObject.transform.localPosition = new Vector3(-0.38f, 0f, 0f);
                sourceObject.transform.rotation = Quaternion.LookRotation(Vector3.right);
                var source = sourceObject.AddComponent<WaterFlowSource>();
                source.Configure(WaterFlowSourceKind.FilterOutlet, 0.16f, 0.065f, 0.8f);
                var field = root.AddComponent<WaterFlowField>();
                field.Configure(water, new[] { source });
                Require(field.CellCount == 2880, "網格解析度錯誤");
                var p = root.transform.position + Vector3.left * 0.2f;
                Require(field.SampleVelocity(p).x > 0.03f, "出水口前方應有正向射流");
                Require((WaterFlowField.GetVelocity(p) - field.SampleVelocity(p)).sqrMagnitude < 1e-10f, "共用 API 未選到位置所在流場");
                Require(field.SampleVelocity(water.WorldBounds.max + Vector3.one) == Vector3.zero, "缸外不是零流速");
                var boundary = p; boundary.x = water.WorldBounds.min.x;
                Require(Mathf.Abs(field.SampleVelocity(boundary).x) < 1e-6f, "側壁存在穿牆流速");
                Require((field.SampleVelocity(p + Vector3.right * 0.0001f) - field.SampleVelocity(p)).magnitude < 0.001f, "網格取樣不連續");
                ValidateFlowTexture(water);
                ValidateFlowObstacle(root.transform, field, source.transform.position);
                ValidateFishMotorCurrent(root.transform, p);
                ValidateSchoolCurrent(root.transform, field, p);
                ValidateLightShafts(root.transform, water);
                ValidateReloadLeak(root.transform, field, source, water);
                source.enabled = false; field.RebuildImmediate();
                Require(field.SampleVelocity(p) == Vector3.zero, "停用來源後仍有流速");
                source.enabled = true;
                sourceObject.transform.localPosition = new Vector3(0f, -0.2f, 0f);
                source.Configure(WaterFlowSourceKind.AirStone, 0.1f, 0.06f, 0.5f); field.RebuildImmediate();
                Require(field.SampleVelocity(root.transform.position).y > 0.025f, "打氣石未產生上升流");
                field.enabled = false;
                Require(WaterFlowField.GetVelocity(root.transform.position) == Vector3.zero, "停用流場仍可由靜態 API 取得");
                field.enabled = true;
                // 暖機後驗證任意位置的頻繁取樣不產生 GC。
                field.SampleVelocity(p);
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 10000; i++) field.SampleVelocity(p);
                Require(GC.GetAllocatedBytesForCurrentThread() == allocated, "流場取樣產生 GC");
                // AQ-41：網格烘焙（Burst Job）重跑不配置 managed 記憶體。
                field.RebuildImmediate();
                allocated = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 100; i++) field.RebuildImmediate();
                Require(GC.GetAllocatedBytesForCurrentThread() == allocated, "流場烘焙產生 GC");
                foreach (var fps in new[] { 30, 60, 120 }) ValidateDynamics(fps);
                Debug.Log("[Aquarium] Atmosphere 驗證通過：2880 節點、GPU 3D 貼圖取樣與 CPU 一致、造景物衰減體（盒內近零、下游遮蔽、上游不變）、射流／氣升流、缸外／壁面、來源與流場開關、連續取樣、10000 次取樣與 100 次 Burst 烘焙 0 B GC、FishMotor 逆流姿態與步長無關、群游 Burst 姿態與單魚公式一致、光柱（水體內／折射／燈光開關／重建一致／0 B GC）、domain reload 不累積 mesh；30/60/120 fps 大小浮速、平流、擺動、水面破裂、池回收、微粒邊界與逆流／順流／側流／停流回正。");
            }
            finally { Object.DestroyImmediate(root); }
        }

        /// <summary>
        /// AQ-65：造景物衰減體。在出水口射流路徑上放一個盒子：盒內流速接近零、
        /// 下游遮蔽區明顯變慢、上游不受影響；衰減體的烘焙不配置 GC。驗證完移除盒子，不影響其他檢查。
        /// </summary>
        private static void ValidateFlowObstacle(Transform parent, WaterFlowField field, Vector3 outlet)
        {
            var box = new GameObject("FlowObstacle") { hideFlags = HideFlags.HideAndDontSave };
            box.transform.SetParent(parent, false);
            box.transform.position = outlet + Vector3.right * 0.2f;
            var obstacle = box.AddComponent<WaterFlowObstacle>();
            obstacle.Configure(Vector3.zero, new Vector3(0.1f, 0.12f, 0.12f));
            try
            {
                var inside = box.transform.position;
                var downstream = inside + Vector3.right * 0.1f;
                var upstream = inside - Vector3.right * 0.12f;
                obstacle.enabled = false;
                field.RebuildImmediate();
                var freeInside = field.SampleVelocity(inside).magnitude;
                var freeDownstream = field.SampleVelocity(downstream).magnitude;
                var freeUpstream = field.SampleVelocity(upstream).magnitude;
                obstacle.enabled = true;
                field.RebuildImmediate();
                var blockedInside = field.SampleVelocity(inside).magnitude;
                var blockedDownstream = field.SampleVelocity(downstream).magnitude;
                var blockedUpstream = field.SampleVelocity(upstream).magnitude;
                Require(freeInside > 0.02f && freeDownstream > 0.01f, "驗證用的盒子沒有放在射流上");
                Require(blockedInside < freeInside * 0.1f, $"衰減體內流速沒有降到接近零（{blockedInside * 1000f:F1} mm/s）");
                Require(blockedDownstream < freeDownstream * 0.6f, $"下游遮蔽區流速沒有明顯變慢（{blockedDownstream / freeDownstream:P0}）");
                Require(blockedUpstream > freeUpstream * 0.9f, "上游流速被衰減體影響");
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 50; i++) field.RebuildImmediate();
                Require(GC.GetAllocatedBytesForCurrentThread() == allocated, "含衰減體的流場烘焙產生 GC");
                Debug.Log($"[AQ-65] 流場衰減體：盒內 {freeInside * 1000f:F0} → {blockedInside * 1000f:F1} mm/s，" +
                          $"下游 {freeDownstream * 1000f:F0} → {blockedDownstream * 1000f:F0} mm/s（{blockedDownstream / freeDownstream:P0}），" +
                          $"上游 {freeUpstream * 1000f:F0} → {blockedUpstream * 1000f:F0} mm/s，50 次烘焙 0 B GC");
            }
            finally
            {
                Object.DestroyImmediate(box);
                field.RebuildImmediate();
            }
        }

        /// <summary>
        /// AQ-56：流場上傳的全域 3D 貼圖，在 GPU 上以 WaterFlow.hlsl 取樣，與 CPU 的 SampleVelocity 比對。
        /// 範圍內隨機 248 點＋範圍外 8 點；半精度與硬體過濾的誤差應在 3 mm/s 內，範圍外必須是零。
        /// </summary>
        private static void ValidateFlowTexture(WaterBody water)
        {
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/_Project/Editor/Setup/ValidateFlowTexture.compute");
            Require(shader != null, "找不到 ValidateFlowTexture.compute");
            Require(SystemInfo.supportsComputeShaders, "此平台不支援 compute shader，無法驗證 GPU 取樣");
            const int Count = 256;
            const int Outside = 8;
            var bounds = water.WorldBounds;
            var points = new Vector4[Count];
            var random = new System.Random(56);
            for (var i = 0; i < Count; i++)
            {
                var t = new Vector3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble());
                Vector3 point = i < Count - Outside
                    ? bounds.min + Vector3.Scale(bounds.size, t * 0.98f + Vector3.one * 0.01f)
                    : bounds.max + t * 0.1f + Vector3.one * 0.01f;
                points[i] = point;
            }
            var result = new Vector4[Count];
            var pointBuffer = new ComputeBuffer(Count, 16);
            var resultBuffer = new ComputeBuffer(Count, 16);
            try
            {
                pointBuffer.SetData(points);
                var kernel = shader.FindKernel("SampleFlow");
                // 從全域屬性讀回再綁定：compute shader 不保證繼承全域值，這樣也同時驗證流場設定的全域屬性。
                shader.SetTexture(kernel, "_AquaFlowPrevious", Shader.GetGlobalTexture("_AquaFlowPrevious"));
                shader.SetTexture(kernel, "_AquaFlowCurrent", Shader.GetGlobalTexture("_AquaFlowCurrent"));
                shader.SetVector("_AquaFlowMin", Shader.GetGlobalVector("_AquaFlowMin"));
                shader.SetVector("_AquaFlowMax", Shader.GetGlobalVector("_AquaFlowMax"));
                shader.SetVector("_AquaFlowGrid", Shader.GetGlobalVector("_AquaFlowGrid"));
                shader.SetInt("_Count", Count);
                shader.SetBuffer(kernel, "_Points", pointBuffer);
                shader.SetBuffer(kernel, "_Result", resultBuffer);
                shader.Dispatch(kernel, (Count + 63) / 64, 1, 1);
                resultBuffer.GetData(result);
            }
            finally
            {
                pointBuffer.Release();
                resultBuffer.Release();
            }

            var maxError = 0f;
            var maxSpeed = 0f;
            for (var i = 0; i < Count - Outside; i++)
            {
                var cpu = WaterFlowField.GetVelocity(points[i]);
                maxError = Mathf.Max(maxError, (cpu - (Vector3)result[i]).magnitude);
                maxSpeed = Mathf.Max(maxSpeed, cpu.magnitude);
            }
            for (var i = Count - Outside; i < Count; i++)
                Require((Vector3)result[i] == Vector3.zero, "GPU 取樣在流場範圍外不是零");
            Require(maxSpeed > 0.03f, "驗證點沒有涵蓋有流速的區域");
            Require(maxError < 0.003f, $"GPU 3D 貼圖取樣與 CPU 不一致（最大誤差 {maxError * 1000f:F2} mm/s）");
            Debug.Log($"[AQ-56] 流場 3D 貼圖：GPU 取樣 {Count - Outside} 點與 CPU 最大誤差 {maxError * 1000f:F2} mm/s（最大流速 {maxSpeed * 1000f:F0} mm/s），範圍外 {Outside} 點皆為零。");
        }

        /// <summary>
        /// 透過正式的 FishMotor 入口驗證逆流姿態：頭朝出水口放在射流中，
        /// 以兩種步長推進同樣的總時間，結果應一致（姿態只依傳入的 dt，不依 Time.frameCount）。
        /// </summary>
        private static void ValidateFishMotorCurrent(Transform parent, Vector3 position)
        {
            FishMotor Create(string name)
            {
                var fish = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
                fish.transform.SetParent(parent, false);
                fish.transform.SetPositionAndRotation(position, Quaternion.LookRotation(Vector3.left));
                fish.AddComponent<MeshRenderer>();
                return fish.AddComponent<FishMotor>();
            }
            var coarse = Create("CoarseFish");
            var fine = Create("FineFish");
            for (var i = 0; i < 60; i++) coarse.TickCurrent(1f / 60f);
            for (var i = 0; i < 120; i++) fine.TickCurrent(1f / 120f);
            Require(coarse.CurrentEffort > 0.9f, "FishMotor 在射流中逆流卻未出力");
            Require(Mathf.Abs(coarse.CurrentEffort - fine.CurrentEffort) < 1e-4f, "FishMotor 姿態與步長耦合");
            Require(coarse.transform.position == position, "水流姿態不應移動導航 Transform");
            coarse.PushToShader(0f, 0.006f, 0f);
            var block = new MaterialPropertyBlock();
            coarse.GetComponent<MeshRenderer>().GetPropertyBlock(block);
            Require(block.GetFloat("_Amplitude") > 0.006f * 1.3f, "逆流未增加擺尾振幅");
            Require(block.GetVector("_CurrentPose").x < 0f, "逆流未抬頭");
        }

        /// <summary>
        /// AQ-40：群游魚的逆流姿態由 FishCurrentJob（Burst）推進。每一步都以主執行緒的
        /// SampleVelocity + InverseTransformDirection 重算一次，結果必須與 Job 一致。
        /// </summary>
        private static void ValidateSchoolCurrent(Transform parent, WaterFlowField field, Vector3 position)
        {
            var source = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_Test_01.asset");
            Require(source != null, "找不到 FishProfile_Test_01，請先執行 Build Test Scene");
            var profile = Object.Instantiate(source);
            var schoolObject = new GameObject("School") { hideFlags = HideFlags.HideAndDontSave };
            schoolObject.transform.SetParent(parent, false);
            // SwimBounds 的原點在缸底；驗證水體中心在 parent，高 0.45 m。
            schoolObject.transform.position = parent.position + Vector3.down * 0.225f;
            var bounds = schoolObject.AddComponent<SwimBounds>();
            bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
            var school = schoolObject.AddComponent<FishSchool>();
            school.Configure(bounds);
            try
            {
                var fish = new GameObject("SchoolFish") { hideFlags = HideFlags.HideAndDontSave };
                fish.transform.SetParent(schoolObject.transform, false);
                fish.transform.SetPositionAndRotation(position, Quaternion.LookRotation(Vector3.left));
                fish.AddComponent<MeshRenderer>();
                var motor = fish.AddComponent<FishMotor>();
                typeof(FishMotor).GetField("profile", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(motor, profile);
                var agent = fish.AddComponent<FishAgent>();
                agent.Configure(school, 7);
                // 編輯模式不會發出 Awake / OnEnable，手動補上初始化與註冊。
                typeof(FishMotor).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(motor, null);
                Require(school.Register(agent) == 0, "群游註冊失敗");

                var expected = motor.FlowPose;
                var parameters = motor.FlowParams;
                const float dt = 1f / 60f;
                for (var i = 0; i < 30; i++)
                {
                    school.Simulate(dt);
                    var local = fish.transform.InverseTransformDirection(field.SampleVelocity(fish.transform.position));
                    FishCurrentResponse.Tick(ref expected, local, parameters, dt);
                    var actual = motor.FlowPose;
                    Require(Vector3.Distance(actual.Pose, expected.Pose) < 1e-4f && Mathf.Abs(actual.Phase - expected.Phase) < 1e-3f,
                        "群游 Job 的逆流姿態與單魚公式不一致");
                }
                Require(motor.CurrentEffort > 0.05f, "群游魚在射流中未出力");
            }
            finally
            {
                school.ReleaseBuffers();
                Object.DestroyImmediate(profile);
            }
        }

        /// <summary>
        /// AQ-44：模擬 Play 中 domain reload——非序列化欄位歸零、且未經 OnDisable 釋放——再重新初始化，
        /// 氣泡、微粒、光柱的 mesh 都不得累積；最後 OnDisable 會全部釋放。
        /// </summary>
        private static void ValidateReloadLeak(Transform parent, WaterFlowField field, WaterFlowSource source, WaterBody water)
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var particleShader = Shader.Find("Aquarium/Water Particles");
            var shaftShader = Shader.Find("Aquarium/Light Shafts");
            Require(particleShader != null && shaftShader != null, "找不到 Water Particles／Light Shafts shader");
            var particleMaterial = new Material(particleShader) { hideFlags = HideFlags.HideAndDontSave };
            var shaftMaterial = new Material(shaftShader) { hideFlags = HideFlags.HideAndDontSave };
            GameObject Create(string name)
            {
                var go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
                go.transform.SetParent(parent, false);
                go.AddComponent<MeshFilter>();
                go.AddComponent<MeshRenderer>();
                return go;
            }
            int Count(string meshName)
            {
                var total = 0;
                foreach (var mesh in Resources.FindObjectsOfTypeAll<Mesh>()) if (mesh.name == meshName) total++;
                return total;
            }
            var particles = Create("ReloadParticles").AddComponent<SuspendedParticles>();
            var bubbles = Create("ReloadBubbles").AddComponent<BubbleEmitter>();
            particles.Configure(field, particleMaterial);
            bubbles.Configure(field, source, particleMaterial);
            var particleUpdate = typeof(SuspendedParticles).GetMethod("Update", flags);
            var bubbleUpdate = typeof(BubbleEmitter).GetMethod("Update", flags);
            var batchesBefore = Count("Atmosphere Particle Batch");
            var shaftsBefore = Count(LightShafts.MeshName);
            var light = new GameObject("ReloadLight") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<Light>();
            light.transform.SetParent(parent, false);
            light.transform.localPosition = new Vector3(0f, 0.45f, 0f);
            light.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            light.type = LightType.Spot;
            var shafts = Create("ReloadShafts").AddComponent<LightShafts>();
            try
            {
                particleUpdate.Invoke(particles, null);
                bubbleUpdate.Invoke(bubbles, null);
                shafts.Configure(water, new[] { light }, shaftMaterial);
                Require(Count("Atmosphere Particle Batch") == batchesBefore + 2 && Count(LightShafts.MeshName) == shaftsBefore + 1,
                    "初始化後 mesh 數量不符");
                for (var reload = 0; reload < 3; reload++)
                {
                    typeof(SuspendedParticles).GetField("batch", flags).SetValue(particles, null);
                    typeof(SuspendedParticles).GetField("positions", flags).SetValue(particles, null);
                    typeof(BubbleEmitter).GetField("batch", flags).SetValue(bubbles, null);
                    typeof(BubbleEmitter).GetField("bubbles", flags).SetValue(bubbles, null);
                    typeof(LightShafts).GetField("mesh", flags).SetValue(shafts, null);
                    typeof(LightShafts).GetField("colors", flags).SetValue(shafts, null);
                    typeof(LightShafts).GetField("dirty", flags).SetValue(shafts, true);
                    particleUpdate.Invoke(particles, null);
                    bubbleUpdate.Invoke(bubbles, null);
                    shafts.Refresh();
                    Require(Count("Atmosphere Particle Batch") == batchesBefore + 2, "domain reload 後氣泡／微粒 mesh 累積");
                    Require(Count(LightShafts.MeshName) == shaftsBefore + 1, "domain reload 後光柱 mesh 累積");
                    Require(particles.Count > 0 && shafts.ShaftCount > 0, "reload 後未重新初始化");
                }
            }
            finally
            {
                typeof(SuspendedParticles).GetMethod("OnDisable", flags).Invoke(particles, null);
                typeof(BubbleEmitter).GetMethod("OnDisable", flags).Invoke(bubbles, null);
                shafts.enabled = false;
                Object.DestroyImmediate(particleMaterial);
                Object.DestroyImmediate(shaftMaterial);
            }
            Require(Count("Atmosphere Particle Batch") == batchesBefore && Count(LightShafts.MeshName) == shaftsBefore,
                "OnDisable 後 mesh 未釋放");
        }

        /// <summary>AQ-39 光柱：數量、水體內、折射方向、跟隨燈光開關、重建一致、穩定狀態 0 GC、停用即不畫。</summary>
        private static void ValidateLightShafts(Transform parent, WaterBody water)
        {
            var shader = Shader.Find("Aquarium/Light Shafts");
            Require(shader != null, "找不到 Light Shafts shader");
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var lightObject = new GameObject("ShaftLight") { hideFlags = HideFlags.HideAndDontSave };
                lightObject.transform.SetParent(parent, false);
                lightObject.transform.localPosition = new Vector3(0.1f, 0.45f, 0f);
                lightObject.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                var light = lightObject.AddComponent<Light>();
                light.type = LightType.Spot;
                light.spotAngle = 110f;
                light.innerSpotAngle = 45f;
                light.intensity = 3f;

                var shaftObject = new GameObject("Shafts") { hideFlags = HideFlags.HideAndDontSave };
                shaftObject.transform.SetParent(parent, false);
                shaftObject.AddComponent<MeshFilter>();
                var shaftRenderer = shaftObject.AddComponent<MeshRenderer>();
                var shafts = shaftObject.AddComponent<LightShafts>();
                shafts.Configure(water, new[] { light }, material);
                Require(shafts.ShaftCount == 4, "光柱數量錯誤");

                var bounds = water.WorldBounds;
                var inflated = bounds;
                inflated.Expand(0.0002f);
                var ends = new Vector3[shafts.ShaftCount];
                for (var i = 0; i < shafts.ShaftCount; i++)
                {
                    var start = shafts.GetShaftStart(i);
                    var end = shafts.GetShaftEnd(i);
                    Require(Mathf.Abs(start.y - bounds.max.y) < 1e-4f, "光柱未從水面開始");
                    Require(inflated.Contains(start) && inflated.Contains(end), "光柱超出水體");
                    var incident = (start - light.transform.position).normalized;
                    var axis = (end - start).normalized;
                    Require(axis.y < 0f && Vector3.Angle(axis, Vector3.down) <= Vector3.Angle(incident, Vector3.down) + 1e-3f,
                        "折射後光柱應比入射光更接近垂直");
                    Require(shafts.GetShaftColor(i).maxColorComponent > 0f, "開燈時光柱沒有亮度");
                    ends[i] = end;
                }

                light.enabled = false;
                shafts.Refresh();
                for (var i = 0; i < shafts.ShaftCount; i++)
                    Require(shafts.GetShaftColor(i).maxColorComponent == 0f, "關燈後光柱仍亮");
                light.enabled = true;
                shafts.Refresh();
                Require(shafts.GetShaftColor(0).maxColorComponent > 0f, "重新開燈後光柱未恢復");

                // 燈移動會重建，移回原位後結果與先前完全一致（固定亂數種子）。
                light.transform.position += Vector3.right * 0.05f;
                shafts.Refresh();
                Require(shafts.GetShaftEnd(0) != ends[0], "燈移動後光柱未重建");
                light.transform.position -= Vector3.right * 0.05f;
                shafts.Refresh();
                for (var i = 0; i < shafts.ShaftCount; i++)
                    Require((shafts.GetShaftEnd(i) - ends[i]).sqrMagnitude < 1e-10f, "重建結果不一致");

                shafts.Refresh();
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 1000; i++) shafts.Refresh();
                Require(GC.GetAllocatedBytesForCurrentThread() == allocated, "光柱每幀更新產生 GC");

                var sin30 = Mathf.Sin(30f * Mathf.Deg2Rad);
                var refracted = LightShafts.Refract(new Vector3(sin30, -Mathf.Cos(30f * Mathf.Deg2Rad), 0f), 1.333f);
                Require(Mathf.Abs(refracted.x - sin30 / 1.333f) < 1e-4f, "Snell 折射錯誤");

                shafts.enabled = false;
                Require(!shaftRenderer.enabled, "停用光柱後仍會繪製");
            }
            finally
            {
                Object.DestroyImmediate(material);
            }
        }

        private static void ValidateDynamics(int fps)
        {
            var dt = 1f / fps;
            var tuning = new BubbleEmitter.Tuning
            {
                PopDuration = 0.14f, MaxLifetime = 20f, WallMargin = 0.012f,
                WobbleStartDiameter = 0.0025f, WobbleFullDiameter = 0.006f, WobbleAmplitude = 0.008f,
            };
            var bounds = new Bounds(Vector3.zero, Vector3.one);
            var small = new BubbleEmitter.Bubble { Alive = true, Diameter = 0.0015f, Position = Vector3.down * 0.4f };
            var large = new BubbleEmitter.Bubble { Alive = true, Diameter = 0.006f, Position = small.Position };
            for (var i = 0; i < fps; i++)
            {
                BubbleEmitter.Advance(ref small, Vector3.right * 0.04f, bounds, dt, tuning);
                BubbleEmitter.Advance(ref large, Vector3.right * 0.04f, bounds, dt, tuning);
            }
            Require(large.Position.y > small.Position.y + 0.04f, "大泡未比小泡快");
            Require(Mathf.Abs(small.Position.x - 0.04f) < 1e-5f, "氣泡未受水流平流");
            Require(BubbleEmitter.Wobble(0.0015f, 0.3f, 0f, tuning) == Vector3.zero &&
                    BubbleEmitter.Wobble(0.006f, 0.3f, 0f, tuning).sqrMagnitude > 1e-6f, "大小泡擺動未區別");
            var popped = false;
            for (var i = 0; i < fps * 10; i++) popped |= BubbleEmitter.Advance(ref large, Vector3.zero, bounds, dt, tuning);
            Require(popped && !large.Alive && Mathf.Abs(large.Position.y - 0.5005f) < 1e-5f, "水面破裂或回收失敗");
            Require(bounds.Contains(SuspendedParticles.Wrap(new Vector3(-2.1f, 7.2f, 1.8f), bounds)), "微粒越界循環失敗");
            var upstream = FishCurrentResponse.Target(Vector3.back * 0.08f, 0.08f, MaxPitch, MaxRoll);
            Require(upstream.x == 1f && upstream.y < 0f, "逆流未出力或抬頭");
            Require(FishCurrentResponse.Target(Vector3.forward * 0.08f, 0.08f, MaxPitch, MaxRoll) == Vector3.zero, "順流誤判為逆流");
            Require(FishCurrentResponse.Target(Vector3.right, 0.08f, MaxPitch, MaxRoll).z > 0f &&
                    FishCurrentResponse.Target(Vector3.left, 0.08f, MaxPitch, MaxRoll).z < 0f, "側流姿態方向錯誤");
            var pose = Vector3.zero;
            for (var i = 0; i < fps; i++) pose = FishCurrentResponse.Smooth(pose, upstream, 5f, dt);
            Require(Mathf.Abs(pose.x - (1f - Mathf.Exp(-5f))) < 1e-5f, "姿態平滑與幀率耦合");
            for (var i = 0; i < fps * 2; i++) pose = FishCurrentResponse.Smooth(pose, Vector3.zero, 5f, dt);
            Require(pose.magnitude < 0.0001f, "停流未回正");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[Atmosphere] " + message);
        }
    }
}

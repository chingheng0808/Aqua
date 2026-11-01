using System;
using System.Collections.Generic;
using System.Reflection;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Tank;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 水草與魚互動的固定步長驗證（AQ-74），在遠離場景的位置建立暫時物件，不更動場景與資產。
    /// ① 擾動場（GPU 讀回）：魚側面的格子被往外推、推力隨距離衰減、遠處為零；魚離開後依恢復時間衰減。
    /// ② 覆蓋格：紅蝴蝶叢內密度高、冠層高度約為葉尖高度，叢外為零。
    /// ③ 軟障礙：同一群魚、同樣的初始狀態各游 60 秒，開啟軟障礙時待在水草冠層以下的時間比例與速度都比關閉時低。
    /// </summary>
    public static class ValidatePlantFishInteraction
    {
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly Vector3 Origin = new Vector3(-200f, 50f, 200f);

        [MenuItem("Aquarium/Validation/Validate Plant Fish Interaction")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行水草與魚互動驗證。");
                return;
            }
            var randomState = UnityEngine.Random.state;
            GameObject root = null;
            try
            {
                root = new GameObject("__PlantFishValidation") { hideFlags = HideFlags.HideAndDontSave };
                root.transform.position = Origin;
                var push = ValidatePushField(root.transform);
                var (cover, schooling) = ValidateSoftObstacle(root.transform);
                Debug.Log($"[AQ-74] 水草與魚互動驗證通過：{push}；{cover}；{schooling}");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                if (root != null)
                {
                    foreach (var push in root.GetComponentsInChildren<PlantFishPush>(true)) push.ReleaseResources();
                    foreach (var school in root.GetComponentsInChildren<FishSchool>(true)) school.ReleaseBuffers();
                    Object.DestroyImmediate(root);
                }
                Shader.SetGlobalVector("_AquaFishPushMin", Vector4.zero);
                UnityEngine.Random.state = randomState;
            }
        }

        private static string ValidatePushField(Transform parent)
        {
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(BuildAquascapeScene.FishPushShaderPath);
            Require(shader != null, $"找不到 {BuildAquascapeScene.FishPushShaderPath}");
            var go = new GameObject("PushField") { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(parent, false);
            var bounds = go.AddComponent<SwimBounds>();
            bounds.Configure(new Vector3(0.6f, 0.3f, 0.3f), 0.008f, 0f, 0.03f);
            var driver = go.AddComponent<PlantFishPush>();
            driver.Configure(shader, null, bounds);

            // 一條 4 cm 的魚在中央往 +X 游（8 cm/s）。
            var center = bounds.WorldBounds.center;
            const float BodyLength = 0.04f;
            driver.SetBodies(new[] { new Vector4(center.x, center.y, center.z, BodyLength) }, new[] { new Vector4(1f, 0f, 0f, 0.08f) });
            driver.Step(1f / 60f, 1);
            var area = driver.Area;
            var data = Read(driver.Latest);
            float3 At(Vector3 world) => Sample(data, driver.Latest, area, world);

            var side = At(center + new Vector3(0f, 0f, 0.015f));
            var farther = At(center + new Vector3(0f, 0f, 0.03f));
            var far = At(center + new Vector3(0f, 0f, 0.12f));
            Require(side.z > 0.2f && math.length(side) > math.length(farther) + 1e-3f,
                $"魚側面的格子沒有被往外推，或推力沒有隨距離衰減（1.5 cm {side}、3 cm {farther}）");
            Require(side.x > 0f, $"推力沒有順著游動方向拖曳（{side}）");
            Require(math.length(far) < 1e-3f, $"遠處（12 cm）仍有推力（{far}）");
            var initial = math.length(side);

            // 魚離開後：1.5 秒（恢復時間常數 0.5 秒的 3 倍）後剩不到 10%。
            for (var i = 0; i < 90; i++) driver.Step(1f / 60f, 0);
            var recovered = math.length(Sample(Read(driver.Latest), driver.Latest, area, center + new Vector3(0f, 0f, 0.015f)));
            Require(recovered < initial * 0.1f, $"魚離開後推力沒有衰減（{initial:F3} → {recovered:F3}）");
            driver.enabled = false;
            // 編輯模式元件未經 OnEnable 時，改 enabled 不會觸發 OnDisable；必須明確釋放。
            driver.ReleaseResources();
            driver.ReleaseResources();
            Require(driver.Latest == null && typeof(PlantFishPush).GetField("positionBuffer", Flags).GetValue(driver) == null &&
                    typeof(PlantFishPush).GetField("motionBuffer", Flags).GetValue(driver) == null,
                "AQ-152：重複釋放後 GPU 緩衝仍存在");
            return $"擾動場：魚側 1.5 cm 推力 {initial:F2}（向外、順游動方向拖曳）、3 cm {math.length(farther):F2}、12 cm 為零，離開 1.5 秒後剩 {recovered / initial:P0}";
        }

        private static (string cover, string schooling) ValidateSoftObstacle(Transform parent)
        {
            var rotala = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.RotalaPath);
            Require(rotala != null, "請先執行 Build Plant Species");
            var substrateObject = new GameObject("Substrate", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider)) { hideFlags = HideFlags.HideAndDontSave };
            substrateObject.transform.SetParent(parent, false);
            substrateObject.transform.localPosition = new Vector3(0f, 0.008f, 0f);
            var substrate = substrateObject.AddComponent<SubstrateHeightfield>();
            substrate.Configure(new Vector2(0.884f, 0.434f));
            var tank = new GameObject("Tank") { hideFlags = HideFlags.HideAndDontSave };
            tank.transform.SetParent(parent, false);
            var bounds = tank.AddComponent<SwimBounds>();
            bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, substrate.MinHeight, 0.03f);

            // 缸的左半邊種滿紅蝴蝶（2 cm 格點，固定種子的小抖動）。
            var field = new GameObject("Plants") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<PlantField>();
            field.transform.SetParent(parent, false);
            var random = new System.Random(74);
            var region = new Rect(Origin.x - 0.42f, Origin.z - 0.2f, 0.4f, 0.4f);
            for (var x = region.xMin; x <= region.xMax; x += 0.02f)
            for (var z = region.yMin; z <= region.yMax; z += 0.02f)
            {
                var p = new Vector3(x + ((float)random.NextDouble() - 0.5f) * 0.006f, 0f, z + ((float)random.NextDouble() - 0.5f) * 0.006f);
                p.y = substrate.SampleSurfaceY(p);
                field.Add(rotala, random.Next(rotala.VariantCount), p, (float)random.NextDouble() * 360f, 1f, 0.5f);
            }
            var sampler = field.CreateCoverSampler();
            Require(sampler.Valid, "覆蓋格沒有建立");
            var inside = sampler.Sample(new float2(region.center.x, region.center.y));
            var outside = sampler.Sample(new float2(Origin.x + 0.3f, Origin.z));
            var expectedTop = substrate.SampleSurfaceY(new Vector3(region.center.x, 0f, region.center.y)) + 0.1f;
            Require(inside.x > 0.5f, $"紅蝴蝶叢內的密度太低（{inside.x:F2}）");
            Require(inside.y > expectedTop, $"冠層高度太低（{inside.y:F3}，底砂上 10 cm 為 {expectedTop:F3}）");
            Require(outside.x < 1e-4f, $"叢外仍有密度（{outside.x:F3}）");
            var coverReport = $"覆蓋格：叢內密度 {inside.x:F2}、冠層高出底砂 {(inside.y - expectedTop + 0.1f) * 100f:F1} cm，叢外為零";

            // 魚群的軌跡對初始狀態很敏感，三組種子合計比較。
            // 開啟組用 FishSchool 的預設權重。
            var probe = new GameObject("Probe") { hideFlags = HideFlags.HideAndDontSave };
            var weight = (float)typeof(FishSchool).GetField("plantAvoidWeight", Flags).GetValue(probe.AddComponent<FishSchool>());
            Object.DestroyImmediate(probe);
            var off = SwimSeeds(parent, bounds, substrate, field, 0f, sampler);
            var on = SwimSeeds(parent, bounds, substrate, field, weight, sampler);
            Require(off.fraction > 0.02f, $"對照組（關閉軟障礙）的魚幾乎沒進入水草冠層以下（{off.fraction:P1}），無法比較");
            Require(on.fraction < off.fraction * 0.85f, $"開啟軟障礙後在水草冠層以下的時間沒有明顯減少（{off.fraction:P1} → {on.fraction:P1}）");
            Require(on.speed < off.speed, $"開啟軟障礙後在水草中的速度沒有降低（{off.speed * 100f:F1} → {on.speed * 100f:F1} cm/s）");
            Require(on.clamps == 0, $"開啟軟障礙後觸發硬夾回 {on.clamps} 次");
            return (coverReport,
                $"軟障礙（權重 {weight}）：12 條燈科魚 × 3 組初始狀態各 60 秒，冠層以下時間 {off.fraction:P1} → {on.fraction:P1}、在水草中平均速度 {off.speed * 100f:F1} → {on.speed * 100f:F1} cm/s、零硬夾回");
        }

        private static (float fraction, float speed, int clamps) SwimSeeds(Transform parent, SwimBounds bounds, SubstrateHeightfield substrate,
            PlantField field, float avoidWeight, PlantCoverSampler sampler)
        {
            float fraction = 0f, speed = 0f;
            var clamps = 0;
            for (var seed = 0; seed < 3; seed++)
            {
                var result = Swim(parent, bounds, substrate, field, avoidWeight, sampler, seed);
                fraction += result.fraction / 3f;
                speed += result.speed / 3f;
                clamps += result.clamps;
            }
            return (fraction, speed, clamps);
        }

        /// <summary>同樣的初始狀態游 60 秒，回傳待在水草冠層以下（密度 ≥ 0.3）的時間比例、該處的平均速度與硬夾回次數。</summary>
        private static (float fraction, float speed, int clamps) Swim(Transform parent, SwimBounds bounds, SubstrateHeightfield substrate,
            PlantField field, float avoidWeight, PlantCoverSampler sampler, int seed)
        {
            var host = new GameObject("School") { hideFlags = HideFlags.HideAndDontSave };
            host.transform.SetParent(parent, false);
            var school = host.AddComponent<FishSchool>();
            school.Configure(bounds, substrate);
            typeof(FishSchool).GetField("plants", Flags).SetValue(school, field);
            typeof(FishSchool).GetField("plantAvoidWeight", Flags).SetValue(school, avoidWeight);

            UnityEngine.Random.InitState(7474 + seed);
            var template = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_NeonTetra.asset");
            Require(template != null, "請先執行 Build Fish Species");
            var profile = Object.Instantiate(template);
            var material = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
            var fish = new List<Transform>();
            var center = bounds.WorldBounds.center;
            for (var i = 0; i < 12; i++)
            {
                var go = new GameObject("Fish" + i) { hideFlags = HideFlags.HideAndDontSave };
                go.transform.SetParent(host.transform);
                go.transform.position = center + new Vector3((i % 4 - 1.5f) * 0.12f, -0.08f + (i / 4) * 0.05f, ((i * 7) % 5 - 2f) * 0.05f);
                go.transform.rotation = Quaternion.Euler(0f, i * 67f + seed * 29f, 0f);
                go.AddComponent<MeshRenderer>().sharedMaterial = material;
                var motor = go.AddComponent<FishMotor>();
                typeof(FishMotor).GetField("profile", Flags).SetValue(motor, profile);
                typeof(FishMotor).GetField("currentResponse", Flags).SetValue(motor, 0f);
                var agent = go.AddComponent<FishAgent>();
                agent.Configure(school, 740 + i * 13 + seed * 1000);
                typeof(FishMotor).GetMethod("Awake", Flags).Invoke(motor, null);
                school.Register(agent);
                fish.Add(go.transform);
            }
            try
            {
                var clampsBefore = school.HardClampCount;
                var samples = 0;
                var below = 0;
                var speedSum = 0f;
                var last = new Vector3[fish.Count];
                for (var i = 0; i < fish.Count; i++) last[i] = fish[i].position;
                const float Step = 1f / 60f;
                for (var frame = 0; frame < 60 * 60; frame++)
                {
                    school.Simulate(Step);
                    for (var i = 0; i < fish.Count; i++)
                    {
                        var p = fish[i].position;
                        var c = sampler.Sample(new float2(p.x, p.z));
                        samples++;
                        if (c.x >= 0.3f && p.y < c.y)
                        {
                            below++;
                            speedSum += (p - last[i]).magnitude / Step;
                        }
                        last[i] = p;
                    }
                }
                return (below / (float)samples, below > 0 ? speedSum / below : 0f, school.HardClampCount - clampsBefore);
            }
            finally
            {
                school.ReleaseBuffers();
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(profile);
            }
        }

        /// <summary>讀回 3D 貼圖（每層一個陣列）。</summary>
        private static List<Vector4[]> Read(RenderTexture texture)
        {
            var request = AsyncGPUReadback.Request(texture, 0, 0, texture.width, 0, texture.height, 0, texture.volumeDepth, TextureFormat.RGBAHalf);
            request.WaitForCompletion();
            Require(!request.hasError, "擾動貼圖讀回失敗");
            var layers = new List<Vector4[]>();
            for (var z = 0; z < texture.volumeDepth; z++)
            {
                var raw = request.GetData<ushort>(z);
                var layer = new Vector4[texture.width * texture.height];
                for (var i = 0; i < layer.Length; i++)
                    layer[i] = new Vector4(Mathf.HalfToFloat(raw[i * 4]), Mathf.HalfToFloat(raw[i * 4 + 1]), Mathf.HalfToFloat(raw[i * 4 + 2]), Mathf.HalfToFloat(raw[i * 4 + 3]));
                layers.Add(layer);
            }
            return layers;
        }

        /// <summary>取最近的格子（與 shader 的格中心對應）。</summary>
        private static float3 Sample(List<Vector4[]> data, RenderTexture texture, Bounds area, Vector3 world)
        {
            var n = (world - area.min);
            var x = Mathf.Clamp(Mathf.FloorToInt(n.x / area.size.x * texture.width), 0, texture.width - 1);
            var y = Mathf.Clamp(Mathf.FloorToInt(n.y / area.size.y * texture.height), 0, texture.height - 1);
            var z = Mathf.Clamp(Mathf.FloorToInt(n.z / area.size.z * texture.volumeDepth), 0, texture.volumeDepth - 1);
            var v = data[z][y * texture.width + x];
            return new float3(v.x, v.y, v.z);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-74] " + message);
        }
    }
}

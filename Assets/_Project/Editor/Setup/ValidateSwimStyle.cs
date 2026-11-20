using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Aquarium.Fish;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 游泳風格（AQ-149）的驗證，不更動場景與資產：
    /// ① shader 的剛性前段：rigidFront = 0 時與原本的擺動公式完全相同；設定後前段完全不擺動、尾段照常擺動（GPU 執行 FishDeform.hlsl）。
    /// ② 導航參數：物種的半高、頭尾距離與俯仰上限改變留白；沒有設定的物種與原本相同。
    /// ③ 高身的魚（體長 12 cm、半高 0.65 體長、俯仰上限 10°）4 條在 90×45×45 cm 的水體游 60 秒（30 fps）：零硬夾回、俯仰不超過上限。
    /// ④ FishMotor 把剛性前段寫入逐魚的 shader 參數。
    /// </summary>
    public static class ValidateSwimStyle
    {
        private const string ComputePath = "Assets/_Project/Editor/Setup/ValidateSwimStyle.compute";
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
        private const int Count = 1024;

        [StructLayout(LayoutKind.Sequential)]
        private struct LateralSample
        {
            public float T, Phase, Amplitude, WaveLength, TurnBend, TailStart, RigidFront;
        }

        [MenuItem("Aquarium/Validation/Validate Swim Style")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行游泳風格驗證。");
                return;
            }
            try
            {
                var deform = ValidateDeform();
                var steering = ValidateSteering();
                var swim = ValidateSwimming();
                var motor = ValidateMotorWrite();
                Debug.Log($"[AQ-149] 游泳風格驗證通過：{deform}；{steering}；{swim}；{motor}");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
        }

        private static string ValidateDeform()
        {
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(ComputePath);
            Require(shader != null, $"找不到 {ComputePath}");
            var random = new Random(149);
            float R(float min, float max) => min + (float)random.NextDouble() * (max - min);
            var samples = new LateralSample[Count];
            for (var i = 0; i < Count; i++)
                samples[i] = new LateralSample
                {
                    T = R(0f, 1f), Phase = R(0f, 6.28f), Amplitude = R(0.001f, 0.008f), WaveLength = R(0.6f, 1.6f),
                    TurnBend = R(-0.004f, 0.004f), TailStart = R(0.6f, 0.95f), RigidFront = R(0.2f, 0.55f),
                };
            var sampleBuffer = new ComputeBuffer(Count, Marshal.SizeOf<LateralSample>());
            var resultBuffer = new ComputeBuffer(Count, 16);
            var result = new Vector4[Count];
            try
            {
                sampleBuffer.SetData(samples);
                var kernel = shader.FindKernel("LateralParity");
                shader.SetBuffer(kernel, "_Samples", sampleBuffer);
                shader.SetBuffer(kernel, "_Result", resultBuffer);
                shader.SetInt("_Count", Count);
                shader.Dispatch(kernel, (Count + 63) / 64, 1, 1);
                resultBuffer.GetData(result);
            }
            finally
            {
                sampleBuffer.Release();
                resultBuffer.Release();
            }
            var legacyError = 0f;
            var frontMax = 0f;
            var tailSwing = 0;
            var strongTurns = 0;
            for (var i = 0; i < Count; i++)
            {
                legacyError = Mathf.Max(legacyError, Mathf.Abs(result[i].x - result[i].y));
                if (samples[i].T <= samples[i].RigidFront) frontMax = Mathf.Max(frontMax, Mathf.Abs(result[i].z));
                else if (samples[i].T > samples[i].TailStart && Mathf.Abs(result[i].z) > 1e-4f) tailSwing++;
                Require(float.IsFinite(result[i].w) && result[i].w * samples[i].TurnBend >= 0f, "弧線方向錯誤或產生非有限值");
                if (samples[i].T > .9f && Mathf.Abs(samples[i].TurnBend) > .0025f && Mathf.Abs(result[i].w) > .005f) strongTurns++;
            }
            Require(legacyError < 1e-6f, $"rigidFront = 0 時與原本的擺動公式不同（最大差 {legacyError:E1}）");
            Require(frontMax < 1e-7f, $"剛性前段仍有擺動（{frontMax:E1} 公尺）");
            Require(tailSwing > 50, "尾段沒有擺動");
            Require(strongTurns > 10, "強轉時尾段沒有呈現清楚的弧線位移");
            return $"剛性前段：0 時與原本公式相同（差 {legacyError:E1}）、前段不擺動、尾段照常擺動";
        }

        private static FishProfile TallProfile()
        {
            var profile = ScriptableObject.CreateInstance<FishProfile>();
            Set(profile, "bodyLength", 0.12f);
            Set(profile, "bodyHalfHeight", 0.65f);
            Set(profile, "tailReach", 0.55f);
            Set(profile, "maxPitch", 10f);
            Set(profile, "rigidFront", 0.45f);
            Set(profile, "strideLength", 0.9f);
            Set(profile, "minSpeed", 0.012f);
            Set(profile, "cruiseSpeed", 0.035f);
            Set(profile, "burstSpeed", 0.09f);
            Set(profile, "burstAcceleration", 0.12f);
            Set(profile, "burstDuration", 0.8f);
            Set(profile, "burstIntervalMin", 4f);
            Set(profile, "burstIntervalMax", 9f);
            Set(profile, "dragCoefficient", 0.5f);
            Set(profile, "maxTurnRate", 45f);
            Set(profile, "maxTurnBend", 0.003f);
            Set(profile, "waveAmplitude", 0.003f);
            Set(profile, "preferredDepthMin", 0.35f);
            Set(profile, "preferredDepthMax", 0.75f);
            return profile;
        }

        private static string ValidateSteering()
        {
            var settings = FishNavigationSettings.Default;
            var plain = ScriptableObject.CreateInstance<FishProfile>();
            var tall = TallProfile();
            try
            {
                var p0 = new FishSteeringParams(plain, settings, 1f, 0);
                Require(Math.Abs(p0.BodyHalfHeight - settings.BodyHalfHeightBodyLengths * plain.BodyLength) < 1e-7f &&
                        Math.Abs(p0.PitchReach - FishSteeringParams.TailReachBodyLengths * plain.BodyLength) < 1e-7f &&
                        Math.Abs(p0.MaxPitchTangent - Mathf.Tan(settings.MaxPitch * Mathf.Deg2Rad)) < 1e-6f, "沒有設定游泳風格的物種應與原本相同");
                var p1 = new FishSteeringParams(tall, settings, 1f, 0);
                var expectedVertical = 0.65f * 0.12f + 0.55f * 0.12f * Mathf.Sin(Mathf.Min(settings.BoundaryPitch, 10f) * Mathf.Deg2Rad);
                Require(Math.Abs(p1.BodyHalfHeight - 0.65f * 0.12f) < 1e-6f && Math.Abs(p1.PitchReach - 0.55f * 0.12f) < 1e-6f &&
                        Math.Abs(p1.VerticalClearance - expectedVertical) < 1e-6f && Math.Abs(p1.MaxPitchTangent - Mathf.Tan(10f * Mathf.Deg2Rad)) < 1e-6f,
                    "高身的魚的半高、頭尾距離、上下留白與俯仰上限不正確");
                var defaultClearance = new FishSteeringParams(plain, settings, 1f, 0).ClearanceRadius / plain.BodyLength * 0.12f;
                Require(p1.ClearanceRadius < defaultClearance * 0.75f && p1.ClearanceRadius >= 0.55f * 0.12f, "頭尾距離較短的物種，水平留白應依比例縮小（但不小於頭尾距離）");
                return $"導航：12 cm 高身魚的半高 {p1.BodyHalfHeight * 100f:F1} cm、水平留白 {p1.ClearanceRadius * 100f:F1} cm（細長魚的比例為 {defaultClearance * 100f:F1} cm）、俯仰上限 10°；未設定的物種不變";
            }
            finally
            {
                Object.DestroyImmediate(plain);
                Object.DestroyImmediate(tall);
            }
        }

        private static string ValidateSwimming()
        {
            const int FishCount = 4;
            const int Fps = 30;
            UnityEngine.Random.InitState(149);
            var root = new GameObject("__AQ149SwimValidation") { hideFlags = HideFlags.HideAndDontSave };
            var profile = TallProfile();
            FishSchool school = null;
            try
            {
                root.transform.position = new Vector3(0f, 0.7f, 0f);
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                school = root.AddComponent<FishSchool>();
                school.Configure(bounds);
                var material = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
                var motors = new FishMotor[FishCount];
                for (var i = 0; i < FishCount; i++)
                {
                    var fish = new GameObject("Tall" + i);
                    fish.transform.SetParent(root.transform);
                    fish.transform.position = bounds.WorldBounds.center + new Vector3((i - 1.5f) * 0.15f, 0f, (i % 2 - 0.5f) * 0.05f);
                    fish.transform.rotation = Quaternion.Euler(0f, 30f + i * 77f, 0f);
                    fish.AddComponent<MeshRenderer>().sharedMaterial = material;
                    motors[i] = fish.AddComponent<FishMotor>();
                    Set(motors[i], "profile", profile);
                    Set(motors[i], "currentResponse", 0f);
                    var agent = fish.AddComponent<FishAgent>();
                    agent.Configure(school, 14900 + i * 31);
                    typeof(FishMotor).GetMethod("Awake", Flags).Invoke(motors[i], null);
                    Require(school.Register(agent) == i, "註冊槽位與預期不符");
                }
                var step = typeof(FishSchool).GetMethod("Simulate", Flags);
                var args = new object[] { 1f / Fps };
                var maxPitch = 0f;
                var travelled = 0f;
                var previous = new Vector3[FishCount];
                for (var i = 0; i < FishCount; i++) previous[i] = motors[i].transform.position;
                for (var frame = 0; frame < 60 * Fps; frame++)
                {
                    step.Invoke(school, args);
                    Require(school.HardClampCount == 0, $"高身的魚觸發硬夾回（第 {frame} 幀）");
                    for (var i = 0; i < FishCount; i++)
                    {
                        var t = motors[i].transform;
                        maxPitch = Mathf.Max(maxPitch, Mathf.Abs(Mathf.Asin(Mathf.Clamp(t.forward.y, -1f, 1f)) * Mathf.Rad2Deg));
                        travelled += Vector3.Distance(previous[i], t.position);
                        previous[i] = t.position;
                    }
                }
                Require(maxPitch <= 10.5f, $"俯仰超過 10° 上限（{maxPitch:F1}°）");
                Require(travelled / FishCount > 0.5f, "高身的魚幾乎沒有游動");
                return $"高身的魚 4 條 60 秒：零硬夾回、最大俯仰 {maxPitch:F1}°、每條平均游 {travelled / FishCount:F1} m";
            }
            finally
            {
                if (school != null) school.ReleaseBuffers();
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(profile);
            }
        }

        private static string ValidateMotorWrite()
        {
            var profile = TallProfile();
            var fish = new GameObject("__AQ149Motor") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                fish.SetActive(false);
                fish.AddComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath);
                var renderer = fish.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
                var motor = fish.AddComponent<FishMotor>();
                motor.Configure(profile, 1f, false);
                motor.RefreshIndividual();
                var block = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(block);
                Require(Math.Abs(block.GetFloat("_RigidFront") - 0.45f) < 1e-6f, "剛性前段沒有寫入逐魚的 shader 參數");
                return "FishMotor 寫入 _RigidFront";
            }
            finally
            {
                Object.DestroyImmediate(fish);
                Object.DestroyImmediate(profile);
            }
        }

        private static void Set(object target, string name, object value) => target.GetType().GetField(name, Flags).SetValue(target, value);

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-149] " + message);
        }
    }
}

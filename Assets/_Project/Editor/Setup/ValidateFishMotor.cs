using System;
using System.Reflection;
using Aquarium.Fish;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>直接執行正式 FishMotor，以固定步長驗證行為；不需要額外測試套件。</summary>
    public static class ValidateFishMotor
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [MenuItem("Aquarium/Validation/Validate Fish Motor")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行固定步長驗證。");
                return;
            }

            var randomState = UnityEngine.Random.state;
            try
            {
                foreach (var fps in new[] { 30, 60, 120 })
                {
                    ValidateAtFrameRate(fps);
                }
                ValidateAppearance();
                Debug.Log("[Aquarium] FishMotor 驗證通過：30／60／120 fps 模擬各 20 秒，衝刺與滑行、擺尾振幅平滑變化、stride 耦合、相位連續、左右轉向與阻尼、純俯仰、即時參數、逐魚材質參數、無 Profile 與數值邊界；外觀（AQ-89）寫入逐魚參數、修改後即時更新、不影響擺動參數與共用材質。");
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

        /// <summary>
        /// 外觀（AQ-89）：Profile 引用 FishAppearance 時，推送參數會把外觀寫進 MaterialPropertyBlock；
        /// 在 Inspector 修改（OnValidate 遞增版本）後下一次推送即時更新；擺動參數照常寫入，共用材質不被修改。
        /// </summary>
        private static void ValidateAppearance()
        {
            var profile = ScriptableObject.CreateInstance<FishProfile>();
            var appearance = ScriptableObject.CreateInstance<FishAppearance>();
            var fish = new GameObject("__AQ89Validation") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                Set(profile, "appearance", appearance);
                var renderer = fish.AddComponent<MeshRenderer>();
                var material = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
                renderer.sharedMaterial = material;
                var materialColor = material.GetColor("_BaseColor");
                var motor = fish.AddComponent<FishMotor>();
                Set(motor, "profile", profile);
                Invoke(motor, "Awake");

                var serialized = new SerializedObject(appearance);
                serialized.FindProperty("tint").colorValue = new Color(0.1f, 0.4f, 0.9f);
                serialized.FindProperty("iridescenceStrength").floatValue = 1.3f;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Invoke(appearance, "OnValidate");
                motor.PushToShader(1f, 0.004f, 0f);
                var block = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(block);
                Require(block.GetColor("_BaseColor") == new Color(0.1f, 0.4f, 0.9f), "外觀的色調沒有寫進逐魚參數");
                Require(Mathf.Abs(block.GetVector("_IridescenceParams").x - 1.3f) < 1e-5f, "虹彩強度沒有寫進逐魚參數");
                Require(block.GetFloat("_Amplitude") > 0f, "寫入外觀後擺動參數沒有照常寫入");
                Require(Mathf.Abs(block.GetFloat("_Health") - 1f) < 1e-5f, "健康沒有寫進逐魚參數");

                serialized.Update();
                serialized.FindProperty("tint").colorValue = new Color(0.8f, 0.3f, 0.2f);
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Invoke(appearance, "OnValidate");
                motor.PushToShader(1.1f, 0.004f, 0f);
                renderer.GetPropertyBlock(block);
                Require(block.GetColor("_BaseColor") == new Color(0.8f, 0.3f, 0.2f), "修改外觀後逐魚參數沒有即時更新");
                Require(material.GetColor("_BaseColor") == materialColor, "外觀修改了共用材質");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(fish);
                UnityEngine.Object.DestroyImmediate(appearance);
                UnityEngine.Object.DestroyImmediate(profile);
            }
        }

        private static void ValidateAtFrameRate(int fps)
        {
            var profile = ScriptableObject.CreateInstance<FishProfile>();
            var fish = new GameObject("__AQ9Validation") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var renderer = fish.AddComponent<MeshRenderer>();
                var material = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
                Require(material != null, "找不到 Fish_Basic 材質");
                renderer.sharedMaterial = material;
                var motor = fish.AddComponent<FishMotor>();
                Set(motor, "profile", profile);
                Set(motor, "currentResponse", 0f);
                Invoke(motor, "Awake");
                motor.DesiredForward = Vector3.forward;
                Require(Mathf.Abs(motor.TailBeatFrequency - 1.428571f) < 0.0001f, "初始頻率應為約 1.43 Hz");

                var block = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(block);
                block.SetFloat("_AQ9Probe", 17f);
                renderer.SetPropertyBlock(block);
                var previousPhase = block.GetFloat("_Phase");
                var previousAmplitudeScale = block.GetFloat("_Amplitude") / profile.WaveAmplitude;
                Require(previousAmplitudeScale < 0.3f, "以滑行狀態開始時，擺尾振幅沒有收小");
                var accelerated = false;
                var coasted = false;
                var strongStroke = false;
                var quietGlide = false;
                var wrapped = false;
                var dt = 1f / fps;
                for (var i = 0; i < fps * 20; i++)
                {
                    if (i == fps * 5)
                    {
                        Set(profile, "strideLength", 0.5f);
                        Set(profile, "waveAmplitude", 0.003f);
                    }
                    var previousSpeed = motor.Speed;
                    Invoke(motor, "Simulate", dt);
                    renderer.GetPropertyBlock(block);
                    var phase = block.GetFloat("_Phase");
                    var expected = Mathf.Repeat(previousPhase + dt * 2f * Mathf.PI * motor.TailBeatFrequency, 2f * Mathf.PI);
                    Require(Mathf.Abs(Mathf.DeltaAngle(phase * Mathf.Rad2Deg, expected * Mathf.Rad2Deg)) < 0.01f, "改變頻率或跨週期時相位不連續");
                    Require(Mathf.Abs(motor.TailBeatFrequency * profile.StrideDistance - motor.Speed) < 0.00001f, "游速與擺尾頻率未耦合");
                    var amplitudeScale = block.GetFloat("_Amplitude") / profile.WaveAmplitude;
                    Require(amplitudeScale > 0f && amplitudeScale <= 1f + 0.00001f, "振幅超出物種設定");
                    Require(Mathf.Abs(amplitudeScale - previousAmplitudeScale) < 0.35f, "衝刺與滑行切換時擺尾振幅跳變");
                    Require(motor.IsBursting
                        ? amplitudeScale >= previousAmplitudeScale - 0.00001f
                        : amplitudeScale <= previousAmplitudeScale + 0.00001f, "擺尾振幅變化方向與游動狀態不符");
                    Require(block.GetFloat("_AQ9Probe") == 17f && renderer.sharedMaterial == material, "材質或其他逐魚參數被覆寫");
                    Require(Vector3.Angle(fish.transform.forward, Vector3.forward) < 0.01f, "外部方向遭漂移覆寫");
                    accelerated |= motor.IsBursting && motor.Speed > previousSpeed;
                    coasted |= !motor.IsBursting && motor.Speed < previousSpeed;
                    if (!motor.IsBursting)
                    {
                        Require(Mathf.Abs(motor.Speed - previousSpeed * Mathf.Exp(-profile.DragCoefficient * dt)) < 0.00001f, "滑行不是純阻力衰減");
                    }
                    strongStroke |= motor.IsBursting && amplitudeScale > 0.9f;
                    quietGlide |= strongStroke && !motor.IsBursting && amplitudeScale < 0.3f;
                    wrapped |= phase < previousPhase;
                    previousPhase = phase;
                    previousAmplitudeScale = amplitudeScale;
                }
                Require(accelerated && coasted && wrapped, "未完整經過衝刺、滑行與相位跨週期");
                Require(strongStroke && quietGlide, "未完整經過出力擺尾與低振幅滑行");

                motor.DesiredForward = Vector3.right;
                Invoke(motor, "Simulate", dt);
                renderer.GetPropertyBlock(block);
                var bend = block.GetFloat("_TurnBend");
                Require(bend > 0f && bend < profile.MaxTurnRate * profile.TurnBendGain, "右轉彎曲方向或阻尼不正確");
                Require(Vector3.Angle(Vector3.forward, fish.transform.forward) <= profile.MaxTurnRate * dt + 0.01f, "超過最大轉向速度");
                motor.DesiredForward = fish.transform.forward;
                Invoke(motor, "Simulate", dt);
                renderer.GetPropertyBlock(block);
                Require(block.GetFloat("_TurnBend") > 0f && block.GetFloat("_TurnBend") < bend, "停止轉向時未平滑回正");
                motor.DesiredForward = Vector3.left;
                for (var i = 0; i < fps / 2; i++) Invoke(motor, "Simulate", dt);
                renderer.GetPropertyBlock(block);
                Require(block.GetFloat("_TurnBend") < 0f, "左轉未反向彎曲");

                fish.transform.rotation = Quaternion.identity;
                motor.State.TurnBend = 0f;
                motor.DesiredForward = new Vector3(0f, 0.5f, 1f).normalized;
                Invoke(motor, "Simulate", dt);
                renderer.GetPropertyBlock(block);
                Require(Mathf.Abs(block.GetFloat("_TurnBend")) < 0.000001f, "純俯仰產生側彎");

                motor.State.Bursting = true;
                motor.State.StageElapsed = 0.1f;
                Set(profile, "burstDuration", 0.01f);
                Invoke(motor, "Simulate", dt);
                Require(!motor.IsBursting, "衝刺時間未即時生效");

                motor.State.TailBeatDrive = 0f;
                motor.FlowPose = new FishCurrentState { Pose = new Unity.Mathematics.float3(1f, -0.1f, 0.05f) };
                motor.PushSwimToShader(motor.State, new FishMotorParams(profile));
                renderer.GetPropertyBlock(block);
                var expectedAmplitude = profile.WaveAmplitude * (profile.CoastWaveAmplitudeScale + 0.45f);
                Require(Mathf.Abs(block.GetFloat("_Amplitude") - expectedAmplitude) < 0.00001f, "滑行使逆流擺尾額外振幅變小");
                var expectedBend = motor.State.TurnBend + profile.WaveAmplitude * 0.05f * 0.6f;
                Require(Mathf.Abs(block.GetFloat("_TurnBend") - expectedBend) < 0.000001f, "滑行使側流彎曲變小");

                Set(profile, "bodyLength", 0f);
                Set(profile, "strideLength", 0f);
                Set(profile, "burstIntervalMin", -1f);
                Set(profile, "burstIntervalMax", -2f);
                Require(profile.StrideDistance > 0f && profile.BurstIntervalMax >= profile.BurstIntervalMin && profile.BurstIntervalMin > 0f, "參數邊界未保護");
                Set(motor, "profile", null);
                var position = fish.transform.position;
                Invoke(motor, "Simulate", dt);
                Require(motor.TailBeatFrequency == 0f && fish.transform.position == position, "缺少 Profile 時未安全停止");
            }
            finally
            {
                Object.DestroyImmediate(fish);
                Object.DestroyImmediate(profile);
            }
        }

        private static void Set(object target, string name, object value) =>
            target.GetType().GetField(name, PrivateInstance).SetValue(target, value);

        private static void Invoke(object target, string name, params object[] args) =>
            target.GetType().GetMethod(name, PrivateInstance).Invoke(target, args);

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-9] " + message);
        }
    }
}

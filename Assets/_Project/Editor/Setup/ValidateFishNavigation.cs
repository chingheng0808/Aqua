using System;
using System.Reflection;
using Aquarium.Fish;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>五分鐘固定步長壓力測試，直接驅動正式 FishMotor 與 FishNavigator。</summary>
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
                Debug.Log("[AQ-10] 導航驗證通過：三魚各 5 分鐘，30／60／120 fps，以及 10 倍速度的 60／10 fps 壓力測試。正常游動零硬夾回，越界復原、目標更換、轉向上限、魚體留白與獨立材質參數通過。");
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
            var root = new GameObject("__AQ10Validation") { hideFlags = HideFlags.HideAndDontSave };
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
                var motors = new FishMotor[3];
                var navigators = new FishNavigator[3];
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
                    navigators[i] = fish.AddComponent<FishNavigator>();
                    navigators[i].Configure(bounds, 101 + i * 137);
                    typeof(FishMotor).GetMethod("Awake", Flags).Invoke(motors[i], null);
                    renderers[i].GetPropertyBlock(block);
                    phase[i] = block.GetFloat("_Phase");
                    coverage[i] = new Bounds(fish.transform.position, Vector3.zero);
                }
                Require(Mathf.Abs(phase[0] - phase[1]) > 0.001f && Mathf.Abs(phase[1] - phase[2]) > 0.001f, "三魚初始相位同步");
                Require(profiles[0].StrideLength != profiles[1].StrideLength && profiles[1].BurstSpeed != profiles[2].BurstSpeed, "三魚參數未區分");
                var step = typeof(FishMotor).GetMethod("Simulate", Flags);
                var dt = 1f / fps;
                var args = new object[] { dt };
                for (var frame = 0; frame < 300 * fps; frame++)
                {
                    for (var i = 0; i < 3; i++)
                    {
                        var position = motors[i].transform.position;
                        var forward = motors[i].transform.forward;
                        step.Invoke(motors[i], args);
                        var current = motors[i].transform.position;
                        Require(navigators[i].GetCenterBounds(profiles[i]).Contains(current), "魚中心超出留白邊界");
                        Require(navigators[i].HardClampCount == 0, "正常游動觸發硬夾回");
                        Require(Mathf.Abs(motors[i].transform.forward.y) <= Mathf.Sin(25f * Mathf.Deg2Rad) + 0.001f, "導航俯仰超過限制");
                        Require(Vector3.Angle(forward, motors[i].transform.forward) <= profiles[i].MaxTurnRate * dt + 0.05f, "轉向瞬間反彈");
                        Require(renderers[i].sharedMaterial == material, "產生獨立材質");
                        renderers[i].GetPropertyBlock(block);
                        Require(Mathf.Abs(block.GetFloat("_Amplitude") - profiles[i].WaveAmplitude) < 0.00001f, "逐魚振幅參數遭覆寫");
                        distance[i] += Vector3.Distance(current, position);
                        coverage[i].Encapsulate(current);
                    }
                }
                for (var i = 0; i < 3; i++)
                {
                    Debug.Log($"[AQ-10] {fps} fps／{speedMultiplier} 倍速度，魚 {i + 1}：路程 {distance[i]:F2}m、覆蓋 {coverage[i].size}、目標 {navigators[i].TargetChangeCount}、夾回 {navigators[i].HardClampCount}");
                    Require(distance[i] > 7.5f, "魚長時間停滯，總路程不足");
                    Require(coverage[i].size.x > 0.3f && coverage[i].size.z > 0.06f, "魚未探索缸內範圍");
                    Require(navigators[i].TargetChangeCount > 20 && navigators[i].TargetChangeCount < 1200, "選點停滯或每幀重選");
                }
                // 外部傳送出缸，保險需一次復原，之後恢復正常導航。
                motors[0].transform.position = bounds.WorldBounds.max + Vector3.one;
                step.Invoke(motors[0], args);
                Require(navigators[0].GetCenterBounds(profiles[0]).Contains(motors[0].transform.position) && navigators[0].HardClampCount == 1, "越界保險未復原");
                for (var i = 0; i < fps * 10; i++) step.Invoke(motors[0], args);
                Require(navigators[0].HardClampCount == 1, "復原後持續夾回");
            }
            finally
            {
                Object.DestroyImmediate(root);
                foreach (var profile in profiles) if (profile != null) Object.DestroyImmediate(profile);
            }
        }

        private static void Set(object target, string name, object value) => target.GetType().GetField(name, Flags).SetValue(target, value);
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-10] " + message);
        }
    }
}

using System;
using Aquarium.Lighting;
using Aquarium.Viewing;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 燈具日夜週期的驗證（AQ-81），不更動場景與資產。
    /// ① 設定：每分鐘取樣一整天，強度、色溫（mired）、顏色都連續（沒有跳變），午夜前後接得起來。
    /// ② 各時段：正午全亮接近中性白；日出、日落偏暖且半亮；深夜低亮度的藍光。
    /// ③ 元件（目前場景有 AquariumDayCycle 時）：60 倍時推進現實 60 秒 = 缸內 1 小時；燈具強度、顏色與後製色溫都照設定套用。
    /// </summary>
    public static class ValidateDayCycle
    {
        [MenuItem("Aquarium/Validation/Validate Day Cycle")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行日夜週期驗證。");
                return;
            }
            try
            {
                var profile = AssetDatabase.LoadAssetAtPath<DayCycleProfile>(BuildShowcaseScene.DayCyclePath);
                Require(profile != null, "找不到日夜週期設定，請先執行 Aquarium/Setup/Build Showcase Scene");
                var continuity = ValidateContinuity(profile);
                var periods = ValidatePeriods(profile);
                var component = ValidateComponent();
                Debug.Log($"[AQ-81] 日夜週期驗證通過：{continuity}；{periods}；{component}");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        /// <summary>
        /// 連續性：分別以每分鐘與每 6 秒取樣一整天，比較相鄰取樣的最大變化。連續的曲線縮短取樣間隔後變化量等比例變小
        /// （約 1/10），真正的跳變則不會變小，所以要求 6 秒的最大變化不到 1 分鐘的 1/4；另外限制每分鐘的變化量上限。
        /// </summary>
        private static string ValidateContinuity(DayCycleProfile profile)
        {
            var minute = MaxSteps(profile, 24 * 60);
            var fine = MaxSteps(profile, 24 * 600);
            string[] names = { "強度", "色溫（mired）", "燈光顏色" };
            float[] caps = { 0.03f, 10f, 0.08f };
            for (var i = 0; i < 3; i++)
            {
                Require(minute[i] < caps[i], $"{names[i]}變化太陡（每分鐘最大 {minute[i]:F3}，上限 {caps[i]}）");
                Require(fine[i] < minute[i] * 0.25f + 1e-5f, $"{names[i]}有跳變（每 6 秒最大 {fine[i]:F4}，每分鐘最大 {minute[i]:F4}）");
            }
            return $"連續（每分鐘最大變化：強度 {minute[0]:F3}、色溫 {minute[1]:F1} mired、顏色 {minute[2]:F3}；每 6 秒約為其 {fine[2] / Mathf.Max(minute[2], 1e-6f):P0}）";
        }

        /// <summary>把一天切成 steps 等分，回傳相鄰取樣的最大變化（強度、mired、顏色通道）。</summary>
        private static float[] MaxSteps(DayCycleProfile profile, int steps)
        {
            var max = new float[3];
            var previous = profile.Evaluate(0f);
            for (var i = 1; i <= steps; i++)
            {
                var state = profile.Evaluate(24f * i / steps);
                max[0] = Mathf.Max(max[0], Mathf.Abs(state.Intensity - previous.Intensity));
                max[1] = Mathf.Max(max[1], Mathf.Abs(1e6f / state.Kelvin - 1e6f / previous.Kelvin));
                max[2] = Mathf.Max(max[2], Mathf.Max(Mathf.Abs(state.LightColor.r - previous.LightColor.r),
                    Mathf.Max(Mathf.Abs(state.LightColor.g - previous.LightColor.g), Mathf.Abs(state.LightColor.b - previous.LightColor.b))));
                previous = state;
            }
            return max;
        }

        private static string ValidatePeriods(DayCycleProfile profile)
        {
            var noon = profile.Evaluate(12f);
            Require(noon.Intensity >= 0.95f && noon.Kelvin > 6000f && noon.Kelvin < 7500f && MinChannel(noon.LightColor) > 0.8f,
                $"正午應全亮、接近中性白（強度 {noon.Intensity:F2}、{noon.Kelvin:F0} K、{noon.LightColor}）");
            var sunrise = profile.Evaluate(6.75f);
            Require(sunrise.Kelvin < 4500f && sunrise.Intensity > 0.2f && sunrise.Intensity < 0.9f,
                $"日出應偏暖且半亮（強度 {sunrise.Intensity:F2}、{sunrise.Kelvin:F0} K）");
            var sunset = profile.Evaluate(18.6f);
            Require(sunset.Kelvin < 5000f && sunset.Intensity < 0.6f && sunset.Intensity > 0.1f,
                $"日落應偏暖且轉暗（強度 {sunset.Intensity:F2}、{sunset.Kelvin:F0} K）");
            var night = profile.Evaluate(2f);
            Require(night.Intensity < 0.1f && night.LightColor.b > night.LightColor.r * 1.8f,
                $"深夜應是低亮度的藍光（強度 {night.Intensity:F2}、{night.LightColor}）");
            Require(night.Correction < sunrise.Correction && sunrise.Correction < noon.Correction, "白平衡校正應白天最強、日出日落次之、夜間最弱");
            return $"正午 {noon.Kelvin:F0} K ×{noon.Intensity:F2}、日出 {sunrise.Kelvin:F0} K ×{sunrise.Intensity:F2}、日落 {sunset.Kelvin:F0} K ×{sunset.Intensity:F2}、" +
                   $"深夜藍光 ×{night.Intensity:F2}（RGB {night.LightColor.r:F2}/{night.LightColor.g:F2}/{night.LightColor.b:F2}）";
        }

        private static string ValidateComponent()
        {
            var cycle = Object.FindAnyObjectByType<AquariumDayCycle>();
            if (cycle == null) return "目前場景沒有 AquariumDayCycle，略過元件檢查（請在 AquariumShowcase 執行）";
            var lamps = (Light[])typeof(AquariumDayCycle).GetField("lamps", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(cycle);
            var full = (float)typeof(AquariumDayCycle).GetField("lampIntensity", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(cycle);
            var grading = Object.FindAnyObjectByType<ShowcaseGrading>();
            var savedHour = cycle.Hour;
            var savedScale = cycle.TimeScale;
            var savedPaused = cycle.Paused;
            var savedAmbient = RenderSettings.ambientLight;
            try
            {
                cycle.TimeScale = 60f;
                cycle.Hour = 6f;
                cycle.Advance(60f);
                Require(Mathf.Abs(cycle.Hour - 7f) < 1e-3f, $"60 倍時現實 60 秒應推進 1 小時（{cycle.Hour:F3}）");
                cycle.Hour = 23.5f;
                cycle.Advance(60f);
                Require(Mathf.Abs(cycle.Hour - 0.5f) < 1e-3f, $"跨午夜沒有繞回（{cycle.Hour:F3}）");

                var waterField = typeof(AquariumDayCycle).GetField("water", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                float ScatterAt(float hour)
                {
                    cycle.Hour = hour;
                    cycle.Apply();
                    var water = (Aquarium.Water.UnderwaterVolume)waterField.GetValue(cycle);
                    var c = water != null ? water.scatterColor.value : Color.black;
                    return c.r + c.g + c.b;
                }
                var dayScatter = ScatterAt(12f);
                var nightScatter = ScatterAt(2f);
                Require(dayScatter > 0f && nightScatter < dayScatter * 0.15f, $"夜間的水體散射沒有跟著變暗（白天 {dayScatter:F4}、深夜 {nightScatter:F4}）");

                foreach (var hour in new[] { 2f, 6.75f, 12f, 18.6f })
                {
                    cycle.Hour = hour;
                    cycle.Apply();
                    var state = cycle.State;
                    foreach (var lamp in lamps)
                    {
                        Require(Mathf.Abs(lamp.intensity - full * state.Intensity) < 1e-4f, $"{hour} 時燈具強度沒有照設定（{lamp.intensity:F3}）");
                        Require(((Vector4)(lamp.color - state.LightColor)).magnitude < 1e-4f, $"{hour} 時燈具顏色沒有照設定");
                    }
                    if (grading != null)
                        Require(Mathf.Abs(grading.LampKelvin - state.Kelvin) < 1f && Mathf.Abs(grading.Correction - state.Correction) < 1e-4f,
                            $"{hour} 時後製色溫沒有跟著燈具（{grading.LampKelvin:F0} K）");
                }
                return $"元件：60 倍推進正確、跨午夜繞回，{lamps.Length} 盞燈、後製色溫照設定套用，深夜水體散射為白天的 {nightScatter / dayScatter:P0}";
            }
            finally
            {
                cycle.TimeScale = savedScale;
                cycle.Paused = savedPaused;
                cycle.Hour = savedHour;
                cycle.Apply();
                RenderSettings.ambientLight = savedAmbient;
            }
        }

        private static float MinChannel(Color color) => Mathf.Min(color.r, Mathf.Min(color.g, color.b));

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-81] " + message);
        }
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aquarium.Lighting
{
    /// <summary>日夜週期在某個時刻的燈具狀態（AQ-81）。</summary>
    [Serializable]
    public struct DayCycleKey
    {
        [Tooltip("時刻（0～24 小時）")]
        [Range(0f, 24f)] public float hour;
        [Tooltip("燈具強度倍率（乘在燈具的基準強度上）")]
        [Range(0f, 1.5f)] public float intensity;
        [Tooltip("燈具色溫（K）")]
        [Range(1500f, 20000f)] public float kelvin;
        [Tooltip("疊在色溫上的濾色（月光燈的藍）；白色 = 不濾")]
        public Color tint;
        [Tooltip("後製白平衡的校正強度：白天接近中性，日出日落與夜間保留燈光的色調")]
        [Range(0f, 1f)] public float correction;

        public DayCycleKey(float hour, float intensity, float kelvin, Color tint, float correction)
        {
            this.hour = hour;
            this.intensity = intensity;
            this.kelvin = kelvin;
            this.tint = tint;
            this.correction = correction;
        }
    }

    /// <summary>取樣結果：燈具的強度倍率、最終顏色（線性前的 sRGB，交給 Light.color）與後製參數。</summary>
    public struct DayCycleState
    {
        public float Hour;
        public float Intensity;
        public float Kelvin;
        public Color Tint;
        public float Correction;
        /// <summary>色溫顏色 × 濾色，正規化成最亮通道為 1。</summary>
        public Color LightColor;
    }

    /// <summary>
    /// 日夜週期的設定（AQ-81）：以關鍵時刻定義燈具強度、色溫、濾色與白平衡校正強度，一天 24 小時循環。
    /// 相鄰關鍵之間以 smoothstep 內插；色溫在倒數色溫（mired = 10⁶ / K）空間內插，暖冷變化的速度才均勻。
    /// </summary>
    [CreateAssetMenu(fileName = "DayCycleProfile", menuName = "Aquarium/Day Cycle Profile")]
    public sealed class DayCycleProfile : ScriptableObject
    {
        [SerializeField] private List<DayCycleKey> keys = new List<DayCycleKey>();

        [Header("環境光")]
        [Tooltip("燈具全亮時的房間環境光")]
        [SerializeField] private Color dayAmbient = new Color(0.04f, 0.045f, 0.055f);
        [Tooltip("熄燈（只剩月光）時的房間環境光")]
        [SerializeField] private Color nightAmbient = new Color(0.006f, 0.008f, 0.014f);

        public IReadOnlyList<DayCycleKey> Keys => keys;
        public Color DayAmbient => dayAmbient;
        public Color NightAmbient => nightAmbient;

        public void SetKeys(IEnumerable<DayCycleKey> newKeys, Color day, Color night)
        {
            keys = new List<DayCycleKey>(newKeys);
            keys.Sort((a, b) => a.hour.CompareTo(b.hour));
            dayAmbient = day;
            nightAmbient = night;
        }

        /// <summary>取樣某個時刻（超出 0～24 會繞回）。</summary>
        public DayCycleState Evaluate(float hour)
        {
            hour = Mathf.Repeat(hour, 24f);
            if (keys.Count == 0)
                return new DayCycleState { Hour = hour, Intensity = 1f, Kelvin = 6500f, Tint = Color.white, Correction = 1f, LightColor = Color.white };

            // 找出前後兩個關鍵（跨午夜時繞回）。
            var next = keys.FindIndex(k => k.hour > hour);
            if (next < 0) next = 0;
            var previous = (next - 1 + keys.Count) % keys.Count;
            var a = keys[previous];
            var b = keys[next];
            var span = Mathf.Repeat(b.hour - a.hour, 24f);
            var t = span > 1e-4f ? Mathf.Repeat(hour - a.hour, 24f) / span : 0f;
            t = t * t * (3f - 2f * t);

            var mired = Mathf.Lerp(1e6f / a.kelvin, 1e6f / b.kelvin, t);
            var state = new DayCycleState
            {
                Hour = hour,
                Intensity = Mathf.Lerp(a.intensity, b.intensity, t),
                Kelvin = 1e6f / mired,
                Tint = Color.Lerp(a.tint, b.tint, t),
                Correction = Mathf.Lerp(a.correction, b.correction, t),
            };
            var color = ColorTemperature.ToColor(state.Kelvin) * state.Tint;
            var max = Mathf.Max(color.r, Mathf.Max(color.g, color.b));
            state.LightColor = max > 1e-5f ? new Color(color.r / max, color.g / max, color.b / max, 1f) : Color.white;
            return state;
        }

        /// <summary>環境光：依燈具強度在熄燈與全亮之間內插。</summary>
        public Color AmbientFor(DayCycleState state) =>
            Color.Lerp(nightAmbient, dayAmbient, Mathf.Clamp01(state.Intensity));
    }
}

using Aquarium.Simulation;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor
{
    /// <summary>
    /// Play 中直接把水質設成指定的狀態（AQ-111），方便截圖比較水色。只改執行期的數值，不存檔。
    /// 之後水質照常隨時間變化；要長時間觀察可先按 P 暫停日夜週期。
    /// </summary>
    public static class WaterQualityPresets
    {
        private const string Root = "Aquarium/Dev/Water Quality Preset/";

        [MenuItem(Root + "乾淨")]
        private static void Clean() => Apply("乾淨", (ref WaterQualityState s) => { });

        [MenuItem(Root + "綠水（藻類）")]
        private static void Green() => Apply("綠水", (ref WaterQualityState s) => { s.algae = 0.8f; s.nutrients = 0.5f; });

        [MenuItem(Root + "茶水（單寧）")]
        private static void Tea() => Apply("茶水", (ref WaterQualityState s) => s.tannin = 0.8f);

        [MenuItem(Root + "混濁")]
        private static void Murky() => Apply("混濁", (ref WaterQualityState s) => s.turbidity = 0.8f);

        [MenuItem(Root + "玻璃：乾淨")]
        private static void GlassClean() => ApplyGlass(0f);

        [MenuItem(Root + "玻璃：輕度髒污（0.4）")]
        private static void GlassLight() => ApplyGlass(0.4f);

        [MenuItem(Root + "玻璃：重度髒污（0.8）")]
        private static void GlassHeavy() => ApplyGlass(0.8f);

        [MenuItem(Root + "玻璃：乾淨", true)]
        [MenuItem(Root + "玻璃：輕度髒污（0.4）", true)]
        [MenuItem(Root + "玻璃：重度髒污（0.8）", true)]
        [MenuItem(Root + "乾淨", true)]
        [MenuItem(Root + "綠水（藻類）", true)]
        [MenuItem(Root + "茶水（單寧）", true)]
        [MenuItem(Root + "混濁", true)]
        private static bool CanApply() => EditorApplication.isPlaying && WaterQuality.Active != null;

        internal delegate void Edit(ref WaterQualityState state);

        /// <summary>只改玻璃髒污（AQ-112），水的其他數值不變。</summary>
        private static void ApplyGlass(float dirt)
        {
            var quality = WaterQuality.Active;
            if (quality == null) return;
            var state = quality.State;
            state.glassDirt = dirt;
            quality.State = state;
            foreach (var appearance in Object.FindObjectsByType<WaterAppearance>()) appearance.Apply();
            Debug.Log($"[AQ-112] 玻璃髒污：{dirt:F1}");
        }

        private static void Apply(string label, Edit edit)
        {
            var quality = WaterQuality.Active;
            if (quality == null)
            {
                Debug.LogWarning("[AQ-111] 場景中沒有 WaterQuality（請在 AquariumGame 的 Play 中使用）。");
                return;
            }
            // 從乾淨的水開始，只保留玻璃髒污與餵食狀態，預設之間互不殘留。
            var current = quality.State;
            var state = WaterQualityState.Fresh;
            state.glassDirt = current.glassDirt;
            state.hoursSinceFed = current.hoursSinceFed;
            edit(ref state);
            quality.State = state;
            foreach (var appearance in Object.FindObjectsByType<WaterAppearance>()) appearance.Apply();
            Debug.Log($"[AQ-111] 水質預設：{label}（濁度 {state.turbidity:F2}、藻類 {state.algae:F2}、單寧 {state.tannin:F2}）");
        }
    }
}

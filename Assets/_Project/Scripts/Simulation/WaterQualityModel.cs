using System;
using UnityEngine;

namespace Aquarium.Simulation
{
    /// <summary>水質的狀態（AQ-110）。數值都在 0～1；存檔（AQ-116）直接序列化這個結構。</summary>
    [Serializable]
    public struct WaterQualityState
    {
        [Tooltip("懸浮物造成的混濁")]
        [Range(0f, 1f)] public float turbidity;
        [Tooltip("水中的藻類（綠水）")]
        [Range(0f, 1f)] public float algae;
        [Tooltip("沉木釋出的單寧（茶色）")]
        [Range(0f, 1f)] public float tannin;
        [Tooltip("玻璃內側的藻膜與髒污")]
        [Range(0f, 1f)] public float glassDirt;
        [Tooltip("溶在水中的養分（隱藏的中間量，驅動藻類與魚的壓力）")]
        [Range(0f, 1f)] public float nutrients;
        [Tooltip("距離上次餵食的遊戲小時")]
        [Min(0f)] public float hoursSinceFed;
        [Tooltip("活性碳剩餘的作用時間（遊戲小時，AQ-115）")]
        [Min(0f)] public float carbonHours;

        /// <summary>剛設好的缸：水很清、剛餵過。</summary>
        public static WaterQualityState Fresh => new WaterQualityState { nutrients = 0.05f };

        public void Clamp()
        {
            turbidity = Mathf.Clamp01(turbidity);
            algae = Mathf.Clamp01(algae);
            tannin = Mathf.Clamp01(tannin);
            glassDirt = Mathf.Clamp01(glassDirt);
            nutrients = Mathf.Clamp01(nutrients);
            hoursSinceFed = Mathf.Max(0f, hoursSinceFed);
            carbonHours = Mathf.Max(0f, carbonHours);
        }
    }

    /// <summary>一步之內視為不變的外部條件（AQ-110）。</summary>
    public struct WaterQualityInputs
    {
        /// <summary>生物負荷：Σ(體長 / 標準體長) / 承載量。</summary>
        public float FishLoad;
        /// <summary>水草覆蓋（株數 / 承載株數，0～1）。</summary>
        public float PlantCover;
        /// <summary>缸中沉木的件數（依縮放加權）。</summary>
        public float Wood;
        /// <summary>過濾強度（0 = 沒有過濾器，1 = 圓桶過濾器）。</summary>
        public float Filtration;
        /// <summary>打氣（0 或 1）。</summary>
        public float Aeration;
        /// <summary>燈具的光照（0～1，含燈具等級；日夜週期的強度由 lightAt 在每一步取得）。</summary>
        public float LightScale;
        /// <summary>缸中還沒移除的死魚條數（AQ-122），腐敗增加養分。</summary>
        public float Corpses;
    }

    /// <summary>
    /// 簡化水質模型（AQ-110）：一階微分方程，以固定步長的顯式歐拉法積分，每步後夾在 0～1。
    /// 純運算、不依賴場景，驗證直接呼叫。
    /// </summary>
    public static class WaterQualityModel
    {
        /// <summary>前進 hours 個遊戲小時（呼叫端負責切成固定步長）。light 為這一步的光照（0～1）。</summary>
        public static void Step(ref WaterQualityState s, in WaterQualityInputs input, WaterQualityProfile p, float light, float hours)
        {
            var load = Mathf.Max(0f, input.FishLoad);
            var plants = Mathf.Clamp01(input.PlantCover);
            var filtration = Mathf.Clamp01(input.Filtration);
            light = Mathf.Clamp01(light * Mathf.Max(0f, input.LightScale));

            var n = s.nutrients;
            var a = s.algae;
            var dn = p.wasteRate * load + p.corpseNutrients * Mathf.Max(0f, input.Corpses)
                     - n * (p.plantUptake * plants + p.algaeUptake * a + p.filterExport * filtration + p.nutrientDecay);
            // 藻類只吃超過門檻的養分：養分被壓低的缸（過濾、換水）幾乎不長藻。
            var available = Mathf.Max(0f, n - p.algaeNutrientThreshold) / Mathf.Max(1e-3f, 1f - p.algaeNutrientThreshold);
            var da = p.algaeGrowth * light * available * (1f - a) - a * (p.algaeDecay + p.plantCompetition * plants);
            var dt = p.dustRate * load - s.turbidity * (p.settleRate + p.filterClearing * filtration);
            var carbon = s.carbonHours > 0f ? p.carbonAdsorption : 0f;
            var dtn = p.tanninLeach * Mathf.Max(0f, input.Wood) * (1f - s.tannin) - s.tannin * (p.tanninDecay + p.tanninFilter * filtration + carbon);
            var algaeFilm = p.glassAlgae.y * Mathf.Max(0f, a - p.glassAlgae.x) / Mathf.Max(1e-3f, 1f - p.glassAlgae.x);
            var dg = (p.glassFilm * light + algaeFilm) * (1f - s.glassDirt);

            s.nutrients += dn * hours;
            s.algae += da * hours;
            s.turbidity += dt * hours;
            s.tannin += dtn * hours;
            s.glassDirt += dg * hours;
            s.hoursSinceFed += hours;
            s.carbonHours = Mathf.Max(0f, s.carbonHours - hours);
            s.Clamp();
        }

        /// <summary>
        /// 餵食 portions 份（1 份 = 一天的食量）。食量依距離上次餵食的時間：剛餵過再餵，多出來的腐敗成濁度與養分。
        /// </summary>
        public static void Feed(ref WaterQualityState s, WaterQualityProfile p, float portions)
        {
            if (portions <= 0f) return;
            var appetite = Mathf.Clamp01(s.hoursSinceFed / 24f);
            var eaten = Mathf.Min(portions, appetite);
            var leftover = portions - eaten;
            s.nutrients += eaten * p.eatenNutrients + leftover * p.leftoverNutrients;
            s.turbidity += leftover * p.leftoverTurbidity;
            s.hoursSinceFed = eaten > 0f ? 0f : s.hoursSinceFed;
            s.Clamp();
        }

        /// <summary>換水（AQ-115）：換掉 fraction 比例的水，溶在水中的東西依比例減少；玻璃不受影響。</summary>
        public static void ChangeWater(ref WaterQualityState s, float fraction)
        {
            var keep = 1f - Mathf.Clamp01(fraction);
            s.turbidity *= keep;
            s.algae *= keep;
            s.tannin *= keep;
            s.nutrients *= keep;
            s.Clamp();
        }

        /// <summary>除藻劑（AQ-115）：殺死大部分藻類，死掉的藻類讓水短暫變混濁。</summary>
        public static void RemoveAlgae(ref WaterQualityState s, float strength)
        {
            strength = Mathf.Clamp01(strength);
            var killed = s.algae * 0.8f * strength;
            s.algae -= killed;
            s.turbidity += killed * 0.3f;
            s.Clamp();
        }

        /// <summary>活性碳（AQ-115）：之後一段時間（強度 1 = 4 天）持續吸附單寧；重複使用時取較長者。</summary>
        public static void AddCarbon(ref WaterQualityState s, float strength) =>
            s.carbonHours = Mathf.Max(s.carbonHours, 96f * Mathf.Clamp01(strength));

        /// <summary>刷玻璃（AQ-115）：玻璃變乾淨，刮下的藻屑讓水稍微混濁。</summary>
        public static void ScrubGlass(ref WaterQualityState s)
        {
            s.turbidity += s.glassDirt * 0.08f;
            s.glassDirt = 0f;
            s.Clamp();
        }

        /// <summary>水質造成的健康目標值（未含個體差異），0～1。</summary>
        public static float HealthTarget(in WaterQualityState s, in WaterQualityInputs input, WaterQualityProfile p)
        {
            var stress = Excess(s.turbidity, p.turbidityStress) + Excess(s.algae, p.algaeStress) + Excess(s.nutrients, p.nutrientStress);
            stress += p.hungerStress * Mathf.Clamp01((s.hoursSinceFed - p.hungerGrace) / p.hungerRamp);
            return Mathf.Clamp01(1f - stress + p.aerationBonus * Mathf.Clamp01(input.Aeration));
        }

        /// <summary>一條魚的健康往目標值前進：變差時較快、恢復較慢。hardiness 為 0～1 的個體差異。</summary>
        public static float StepHealth(float health, float target, float hardiness, WaterQualityProfile p, float hours)
        {
            target = Mathf.Clamp01(target + (hardiness - 0.5f) * p.hardinessSpread);
            var rate = target < health ? p.healthDecline : p.healthRecovery;
            // 指數逼近：步長再大也不會越過目標值。
            return Mathf.Clamp01(Mathf.Lerp(health, target, 1f - Mathf.Exp(-rate * hours)));
        }

        private static float Excess(float value, Vector2 threshold) => Mathf.Max(0f, value - threshold.x) * threshold.y;
    }
}

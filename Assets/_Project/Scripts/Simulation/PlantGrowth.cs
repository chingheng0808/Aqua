using Aquarium.Plants;
using UnityEngine;

namespace Aquarium.Simulation
{
    /// <summary>
    /// 水草生長（AQ-131）：依遊戲時間讓還沒長完的水草長大，條件來自水質模型的燈具光照與水中養分。
    /// 每個物種的條件 = min(光照 / 光照需求, 養分 / 養分需求)；達到一半以上才長，速度與條件成正比，
    /// 條件不足時停止生長並慢慢褪色，條件恢復後褪色也慢慢消退。不加入完整的化學模擬。
    /// 生長以 PlantField 的生長階段呈現：階段改變時才重寫 GPU 資料，不每幀重建。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlantGrowth : MonoBehaviour
    {
        [SerializeField] private PlantField plants;
        [SerializeField] private WaterQuality quality;
        [Tooltip("條件（0～1）低於這個值時停止生長")]
        [Range(0f, 1f)] [SerializeField] private float minimumCondition = 0.5f;
        [Tooltip("褪色往目標值靠近的速率（每遊戲小時）")]
        [Min(0f)] [SerializeField] private float paleRate = 1f / 48f;

        private double lastHours = -1.0;

        public void Configure(PlantField field, WaterQuality waterQuality)
        {
            plants = field;
            quality = waterQuality;
        }

        private void Update()
        {
            if (quality == null || plants == null) return;
            var now = quality.ElapsedHours;
            if (lastHours < 0.0 || now < lastHours) lastHours = now;
            var hours = (float)(now - lastHours);
            if (hours <= 0f) return;
            lastHours = now;
            Advance(hours, quality.LightScale, quality.State.nutrients);
        }

        /// <summary>一個物種在指定光照與養分下的條件（0～1）。</summary>
        public static float Condition(PlantProfile profile, float light, float nutrients) =>
            profile == null ? 0f : Mathf.Min(Mathf.Clamp01(light / profile.LightRequirement), Mathf.Clamp01(nutrients / profile.NutrientRequirement));

        /// <summary>前進 hours 個遊戲小時（驗證以固定步長直接呼叫）。</summary>
        public void Advance(float hours, float light, float nutrients)
        {
            if (plants == null || hours <= 0f) return;
            var species = plants.Species;
            for (var s = 0; s < species.Count; s++)
            {
                var condition = Condition(species[s], light, nutrients);
                // 條件好時褪色消退；不足時往 1 − 條件靠近。
                var target = condition >= minimumCondition ? 0f : 1f - condition;
                var pale = plants.PaleOf(s);
                plants.SetSpeciesPale(s, Mathf.MoveTowards(pale, target, paleRate * hours));
            }
            for (var i = 0; i < plants.Count; i++)
            {
                var instance = plants[i];
                if (instance.immaturity <= 0f || instance.species < 0 || instance.species >= species.Count) continue;
                var profile = species[instance.species];
                var condition = Condition(profile, light, nutrients);
                if (condition < minimumCondition) continue;
                plants.SetImmaturity(i, instance.immaturity - condition * hours / profile.GrowthHours);
            }
        }
    }
}

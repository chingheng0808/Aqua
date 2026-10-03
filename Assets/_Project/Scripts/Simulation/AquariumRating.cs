using UnityEngine;

namespace Aquarium.Simulation
{
    /// <summary>評分的輸入（AQ-129）：由 <see cref="AquariumRatingMonitor"/> 從場景收集，驗證直接建立。</summary>
    public struct AquariumRatingInputs
    {
        public int FishCount;
        public float AverageHealth;
        public float MinimumHealth;
        public WaterQualityState Water;
        /// <summary>生物負載（與 WaterQualityInputs.FishLoad 相同的定義）。</summary>
        public float FishLoad;
        /// <summary>水草覆蓋（株數／承載株數，0～1）。</summary>
        public float PlantCover;
        public int PlantSpecies;
        public int HardscapeCount;
        /// <summary>造景材質種類數（石頭、沉木）。</summary>
        public int HardscapeKinds;
    }

    /// <summary>一個分項：0～100 分與一句原因。</summary>
    public struct RatingCategory
    {
        public float Score;
        public string Reason;
        /// <summary>這個分項是否計入總分（例如沒有魚時健康不計分）。</summary>
        public bool Counted;
    }

    /// <summary>評分結果（AQ-129）。</summary>
    public struct AquariumRatingResult
    {
        public float Total;
        public RatingCategory Health;
        public RatingCategory Water;
        public RatingCategory Stocking;
        public RatingCategory Plants;
        public RatingCategory Layout;
    }

    /// <summary>
    /// 水族箱評分（AQ-129）：把魚的健康、水質、飼養負載、水草覆蓋與造景多樣性整合成 0～100 分。
    /// 純運算、只讀輸入，不改變任何狀態；每個分項附上主要原因，讓玩家知道怎麼改善。
    /// </summary>
    public static class AquariumRating
    {
        public static AquariumRatingResult Evaluate(in AquariumRatingInputs input, AquariumRatingProfile p)
        {
            var result = new AquariumRatingResult
            {
                Health = Health(input, p),
                Water = Water(input.Water, p),
                Stocking = Stocking(input, p),
                Plants = Plants(input, p),
                Layout = Layout(input, p),
            };
            double sum = 0, weights = 0;
            Add(result.Health, p.healthWeight);
            Add(result.Water, p.waterWeight);
            Add(result.Stocking, p.stockingWeight);
            Add(result.Plants, p.plantWeight);
            Add(result.Layout, p.layoutWeight);
            result.Total = weights > 0 ? (float)(sum / weights) : 0f;
            return result;

            void Add(in RatingCategory category, float weight)
            {
                if (!category.Counted) return;
                sum += category.Score * weight;
                weights += weight;
            }
        }

        /// <summary>x 以下為 0、y 以上為 1 的平滑扣分比例。</summary>
        private static float Penalty(float value, Vector2 range) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(range.x, Mathf.Max(range.x + 1e-4f, range.y), value));

        private static RatingCategory Health(in AquariumRatingInputs input, AquariumRatingProfile p)
        {
            if (input.FishCount <= 0) return new RatingCategory { Score = 0f, Reason = "缸中沒有魚，不計分", Counted = false };
            var score = 100f * Mathf.Lerp(Mathf.Clamp01(input.AverageHealth), Mathf.Clamp01(input.MinimumHealth), p.minimumHealthShare);
            string reason;
            if (input.MinimumHealth < 0.3f) reason = "有魚非常虛弱，請盡快改善水質與餵食";
            else if (input.AverageHealth < 0.6f) reason = "魚的健康偏差";
            else if (input.MinimumHealth < 0.8f) reason = "大致健康，少數幾條較弱";
            else reason = "魚都很健康";
            return new RatingCategory { Score = score, Reason = reason, Counted = true };
        }

        private static RatingCategory Water(in WaterQualityState s, AquariumRatingProfile p)
        {
            // 每一項：扣分比例（0～1）、在平均中的比重、單獨最嚴重時最多扣掉的比例、原因。
            var items = new[]
            {
                (Penalty(s.turbidity, p.turbidity), p.waterShares.x, p.waterSeverity.x, "水質混濁，換水並檢查過濾器"),
                (Penalty(s.algae, p.algae), p.waterShares.y, p.waterSeverity.y, "藻類讓水偏綠，換水、減少光照或使用除藻劑"),
                (Penalty(s.glassDirt, p.glassDirt), p.waterShares.z, p.waterSeverity.z, "玻璃髒污，刷玻璃"),
                (Penalty(s.tannin, p.tannin), p.waterShares.w, p.waterSeverity.w, "單寧讓水偏茶色，放入活性碳"),
                (Penalty(s.nutrients, p.nutrients), p.nutrientShare, p.nutrientSeverity, "養分過剩，減少餵食並換水"),
            };
            float weighted = 0f, shares = 0f, worst = 0f;
            var reason = "水質清澈";
            foreach (var (penalty, share, severity, text) in items)
            {
                weighted += penalty * share;
                shares += share;
                // 加權平均之外，單一項目很糟時直接以它的嚴重度扣分，不會被其他乾淨的項目平均掉。
                var single = penalty * severity;
                if (single > worst + 1e-4f && single > 0.01f)
                {
                    worst = single;
                    reason = text;
                }
            }
            var total = Mathf.Max(weighted / Mathf.Max(1e-4f, shares), worst);
            return new RatingCategory { Score = 100f * (1f - Mathf.Clamp01(total)), Reason = reason, Counted = true };
        }

        private static RatingCategory Stocking(in AquariumRatingInputs input, AquariumRatingProfile p)
        {
            if (input.FishCount <= 0) return new RatingCategory { Score = 0f, Reason = "缸中沒有魚，可以從商店購買", Counted = true };
            var load = Mathf.Max(0f, input.FishLoad);
            if (load < p.idealLoad.x)
                return new RatingCategory { Score = 100f * Mathf.Lerp(0.6f, 1f, load / Mathf.Max(1e-4f, p.idealLoad.x)), Reason = "魚很少，缸顯得空曠", Counted = true };
            if (load <= p.idealLoad.y) return new RatingCategory { Score = 100f, Reason = "飼養數量適當", Counted = true };
            var over = Mathf.InverseLerp(p.idealLoad.y, Mathf.Max(p.idealLoad.y + 1e-3f, p.overload), load);
            return new RatingCategory
            {
                Score = 100f * (1f - Mathf.SmoothStep(0f, 1f, over)),
                Reason = load >= 1f ? "嚴重過度飼養，水質會快速惡化" : "魚偏多，需要更強的過濾與更頻繁的換水",
                Counted = true,
            };
        }

        private static RatingCategory Plants(in AquariumRatingInputs input, AquariumRatingProfile p)
        {
            var cover = Mathf.Clamp01(input.PlantCover / Mathf.Max(1e-4f, p.idealCover));
            var variety = p.idealPlantSpecies <= 1 ? 1f : Mathf.Clamp01((input.PlantSpecies - 1f) / (p.idealPlantSpecies - 1f));
            var score = 100f * Mathf.Lerp(cover, variety, p.plantSpeciesShare);
            string reason;
            if (input.PlantCover <= 0f) reason = "沒有水草，水草能吸收養分、抑制藻類";
            else if (cover < 0.5f) reason = "水草稀疏，多種一些";
            else if (variety < 1f) reason = "可以增加水草種類";
            else reason = "水草茂密多樣";
            return new RatingCategory { Score = score, Reason = reason, Counted = true };
        }

        private static RatingCategory Layout(in AquariumRatingInputs input, AquariumRatingProfile p)
        {
            var count = Mathf.Clamp01((float)input.HardscapeCount / p.idealHardscapeCount);
            var kinds = Mathf.Clamp01((float)input.HardscapeKinds / p.idealHardscapeKinds);
            var plants = Mathf.Clamp01((float)input.PlantSpecies / p.idealPlantSpecies);
            var shares = p.layoutShares.x + p.layoutShares.y + p.layoutShares.z;
            var score = 100f * (count * p.layoutShares.x + kinds * p.layoutShares.y + plants * p.layoutShares.z) / Mathf.Max(1e-4f, shares);
            string reason;
            if (input.HardscapeCount == 0) reason = "沒有造景物，擺放石頭或沉木";
            else if (kinds < 1f) reason = "可以混合石頭與沉木";
            else if (count < 1f) reason = "造景物偏少";
            else reason = "造景豐富";
            return new RatingCategory { Score = score, Reason = reason, Counted = true };
        }
    }
}

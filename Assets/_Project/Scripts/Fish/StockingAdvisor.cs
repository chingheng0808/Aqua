using System.Collections.Generic;

namespace Aquarium.Fish
{
    /// <summary>入缸建議的輸入（AQ-134）。</summary>
    public struct StockingInput
    {
        public FishProfile Species;
        /// <summary>缸中目前這個物種的條數。</summary>
        public int Owned;
        /// <summary>這次要放入的條數。</summary>
        public int Adding;
        /// <summary>目前的生物負載（WaterQualityInputs.FishLoad，1 = 承載量）。</summary>
        public float LoadBefore;
        /// <summary>這個物種一條的負載（同一個定義）。</summary>
        public float LoadPerFish;
        /// <summary>缸的水量（公升）。</summary>
        public float TankLiters;
        /// <summary>缸中其他物種（相容性判斷）。</summary>
        public IReadOnlyList<FishProfile> OtherSpecies;
    }

    /// <summary>入缸建議（AQ-134）：摘要與警告；第一版只警告、不禁止購買。</summary>
    public struct StockingAdvice
    {
        public int OwnedAfter;
        public int RecommendedGroup;
        public float LoadAfter;
        public FishZone Zone;
        public string Summary;
        public List<string> Warnings;
        public bool HasWarning => Warnings != null && Warnings.Count > 0;
    }

    /// <summary>
    /// 入缸建議（AQ-134）：純運算，商店與之後的評分共用。
    /// 檢查買完後的群體數、生物負載（接近或超過承載量）、缸的水量與相容性（咬鰭的魚與長鰭魚）。
    /// </summary>
    public static class StockingAdvisor
    {
        /// <summary>負載超過這個值時提醒接近承載量（與水族箱評分的理想上限相同）。</summary>
        public const float HighLoad = 0.75f;

        public static StockingAdvice Evaluate(in StockingInput input)
        {
            var species = input.Species;
            var advice = new StockingAdvice { Warnings = new List<string>() };
            if (species == null) return advice;
            advice.OwnedAfter = input.Owned + input.Adding;
            advice.RecommendedGroup = species.MinGroupSize;
            advice.LoadAfter = input.LoadBefore + input.LoadPerFish * input.Adding;
            advice.Zone = species.ActivityZone;
            advice.Summary = $"建議 {species.MinGroupSize} 條以上｜{ZoneName(species.ActivityZone)}｜加入後負載 {advice.LoadAfter * 100f:F0}%";

            if (species.MinGroupSize > 1 && advice.OwnedAfter < species.MinGroupSize)
                advice.Warnings.Add($"群體不足：建議至少 {species.MinGroupSize} 條才自在，買完後只有 {advice.OwnedAfter} 條");
            if (advice.LoadAfter >= 1f)
                advice.Warnings.Add($"超過缸的承載量（{advice.LoadAfter * 100f:F0}%），水質會快速惡化");
            else if (advice.LoadAfter >= HighLoad)
                advice.Warnings.Add($"接近缸的承載量（{advice.LoadAfter * 100f:F0}%），需要更強的過濾並勤換水");
            if (input.TankLiters > 0f && input.TankLiters < species.MinTankLiters)
                advice.Warnings.Add($"缸太小：建議 {species.MinTankLiters:F0} 公升以上，目前約 {input.TankLiters:F0} 公升");
            if (input.OtherSpecies != null)
                foreach (var other in input.OtherSpecies)
                {
                    if (other == null || other == species) continue;
                    if ((species.Temperament & FishTemperament.FinNipper) != 0 && (other.Temperament & FishTemperament.LongFinned) != 0)
                        advice.Warnings.Add($"相容性：這種魚會咬長鰭魚的鰭（缸中有 {other.name.Replace("FishProfile_", "")}）");
                    if ((species.Temperament & FishTemperament.LongFinned) != 0 && (other.Temperament & FishTemperament.FinNipper) != 0)
                        advice.Warnings.Add($"相容性：長鰭容易被缸中的 {other.name.Replace("FishProfile_", "")} 咬傷");
                }
            return advice;
        }

        public static string ZoneName(FishZone zone) => zone switch
        {
            FishZone.Top => "上層",
            FishZone.Bottom => "底層",
            _ => "中層",
        };
    }
}

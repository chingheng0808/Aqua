using System;
using Aquarium.Simulation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 水族箱評分（AQ-129）的驗證：以固定輸入檢查乾淨健康缸高分；綠水、髒玻璃、魚虛弱、過度飼養各自扣到對應分項並給出對應原因；
    /// 沒有魚時健康不計分；分數在 0～100、隨惡化單調下降；從 WaterQuality 收集輸入不改變水質。不動到場景與資產。
    /// </summary>
    public static class ValidateAquariumRating
    {
        [MenuItem("Aquarium/Validation/Validate Aquarium Rating")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行評分驗證。");
                return;
            }
            var profile = ScriptableObject.CreateInstance<AquariumRatingProfile>();
            GameObject probe = null;
            WaterQualityProfile qualityProfile = null;
            try
            {
                var healthy = new AquariumRatingInputs
                {
                    FishCount = 19, AverageHealth = 1f, MinimumHealth = 0.97f,
                    Water = new WaterQualityState { turbidity = 0.03f, algae = 0.1f, glassDirt = 0.05f, tannin = 0.1f, nutrients = 0.1f },
                    FishLoad = 0.48f, PlantCover = 0.9f, PlantSpecies = 4, HardscapeCount = 6, HardscapeKinds = 2,
                };
                var baseline = AquariumRating.Evaluate(healthy, profile);
                Require(baseline.Total >= 90f, $"乾淨健康的缸應 ≥ 90 分（{baseline.Total:F1}）");
                Require(baseline.Water.Score >= 95f && baseline.Health.Score >= 95f && baseline.Stocking.Score >= 99f, "乾淨健康缸的分項應接近滿分");

                var green = healthy;
                green.Water.algae = 0.75f;
                green.Water.nutrients = 0.6f;
                var greenResult = AquariumRating.Evaluate(green, profile);
                Require(greenResult.Water.Score < 60f && greenResult.Water.Reason.Contains("藻類"), $"綠水應扣水質分並指出藻類（{greenResult.Water.Score:F0}、{greenResult.Water.Reason}）");
                Require(Mathf.Approximately(greenResult.Health.Score, baseline.Health.Score), "綠水不應改變健康分（評分只讀健康值）");

                var glass = healthy;
                glass.Water.glassDirt = 0.8f;
                var glassResult = AquariumRating.Evaluate(glass, profile);
                Require(glassResult.Water.Score < baseline.Water.Score - 10f && glassResult.Water.Reason.Contains("玻璃"), $"髒玻璃應扣水質分並指出玻璃（{glassResult.Water.Reason}）");

                var sick = healthy;
                sick.AverageHealth = 0.35f;
                sick.MinimumHealth = 0.1f;
                var sickResult = AquariumRating.Evaluate(sick, profile);
                Require(sickResult.Health.Score < 35f && sickResult.Health.Reason.Contains("虛弱"), $"魚虛弱應大幅扣健康分（{sickResult.Health.Score:F0}、{sickResult.Health.Reason}）");

                var crowded = healthy;
                crowded.FishLoad = 1.2f;
                var crowdedResult = AquariumRating.Evaluate(crowded, profile);
                Require(crowdedResult.Stocking.Score < 20f && crowdedResult.Stocking.Reason.Contains("過度飼養"), $"過度飼養應扣負載分（{crowdedResult.Stocking.Score:F0}、{crowdedResult.Stocking.Reason}）");

                var empty = healthy;
                empty.FishCount = 0;
                var emptyResult = AquariumRating.Evaluate(empty, profile);
                Require(!emptyResult.Health.Counted && emptyResult.Stocking.Score == 0f, "沒有魚時健康不計分、負載為 0");

                var bare = healthy;
                bare.PlantCover = 0f;
                bare.PlantSpecies = 0;
                bare.HardscapeCount = 0;
                bare.HardscapeKinds = 0;
                var bareResult = AquariumRating.Evaluate(bare, profile);
                Require(bareResult.Plants.Score < 10f && bareResult.Layout.Score < 10f, "沒有水草與造景物時對應分項應接近 0");

                // 單調：各項惡化時分數不上升，且都在 0～100。
                foreach (var field in new[] { "turbidity", "algae", "glassDirt", "tannin", "nutrients" })
                {
                    var previous = float.PositiveInfinity;
                    for (var v = 0f; v <= 1.0001f; v += 0.05f)
                    {
                        var input = healthy;
                        object water = input.Water;
                        typeof(WaterQualityState).GetField(field).SetValue(water, v);
                        input.Water = (WaterQualityState)water;
                        var r = AquariumRating.Evaluate(input, profile);
                        Require(r.Total >= 0f && r.Total <= 100f && r.Water.Score >= 0f && r.Water.Score <= 100f, "分數超出 0～100");
                        Require(r.Water.Score <= previous + 1e-3f, $"{field} 上升時水質分不應上升");
                        previous = r.Water.Score;
                    }
                }
                var lastLoad = float.PositiveInfinity;
                for (var load = profile.idealLoad.y; load <= 2f; load += 0.05f)
                {
                    var input = healthy;
                    input.FishLoad = load;
                    var score = AquariumRating.Evaluate(input, profile).Stocking.Score;
                    Require(score <= lastLoad + 1e-3f, "負載超過理想區間後分數不應上升");
                    lastLoad = score;
                }

                // 從 WaterQuality 收集輸入只讀取，不改變水質。
                probe = new GameObject("__AQ129Validation") { hideFlags = HideFlags.HideAndDontSave };
                qualityProfile = ScriptableObject.CreateInstance<WaterQualityProfile>();
                var quality = probe.AddComponent<WaterQuality>();
                quality.Configure(qualityProfile, null, null, null, null, null);
                quality.State = green.Water;
                var before = quality.State;
                var gathered = quality.GatherRatingInputs();
                var after = quality.State;
                Require(before.algae == after.algae && before.nutrients == after.nutrients && before.turbidity == after.turbidity &&
                        Mathf.Approximately(gathered.Water.algae, green.Water.algae) && gathered.FishCount == 0,
                    "收集評分輸入改變了水質或讀錯數值");

                Debug.Log($"[AQ-129] 評分驗證通過：乾淨健康缸 {baseline.Total:F0} 分；綠水 {greenResult.Total:F0}（水質 {greenResult.Water.Score:F0}：{greenResult.Water.Reason}）、" +
                          $"髒玻璃 {glassResult.Total:F0}（水質 {glassResult.Water.Score:F0}）、魚虛弱 {sickResult.Total:F0}（健康 {sickResult.Health.Score:F0}）、" +
                          $"過度飼養 {crowdedResult.Total:F0}（負載 {crowdedResult.Stocking.Score:F0}）、沒有水草與造景 {bareResult.Total:F0}；" +
                          "沒有魚時健康不計分；各項惡化時單調下降並在 0～100；收集輸入不改變水質");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                if (probe != null) Object.DestroyImmediate(probe);
                if (qualityProfile != null) Object.DestroyImmediate(qualityProfile);
                Object.DestroyImmediate(profile);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-129] " + message);
        }
    }
}

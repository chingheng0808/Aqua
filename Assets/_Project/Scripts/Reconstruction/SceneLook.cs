using Aquarium.Aquascape;
using Aquarium.Lighting;
using Aquarium.Plants;
using Aquarium.Simulation;
using UnityEngine;

namespace Aquarium.Reconstruction
{
    /// <summary>
    /// 場景描述的燈光、水色與成熟起始狀態（AQ-158）。
    ///
    /// 燈光：colorTempK 夾在燈具範圍（4000～10000 K）後成為白天燈光的色溫（AquariumDayCycle.SetLampLook，整條日夜曲線在 mired 空間平移）；
    /// intensity01 換算成強度倍率，0.75（照片的典型亮度）對應原本的燈光。
    /// 水色：tannin01／turbidity01 直接寫入水質狀態，意義與 Aquarium/Dev/Water Quality Preset 相同，WaterAppearance 照常依水質覆寫水色。
    /// 成熟（mature）：以水質模型與這座缸的外部條件（魚、水草、沉木、過濾、燈光）模擬數十天、每天餵食一次，取養分與藻類的穩定值；
    /// 玻璃乾淨、剛餵過，單寧與濁度維持照片的值。不寫死數值，參數改了穩定點跟著變。
    /// </summary>
    public static class SceneLook
    {
        /// <summary>照片的典型亮度：intensity01 等於這個值時燈光不變。</summary>
        public const float NeutralIntensity = 0.75f;
        /// <summary>成熟狀態的模擬天數（模型的時間常數最長約數天，30 天足以收斂）。</summary>
        public const int MatureDays = 30;
        /// <summary>每天餵食的時刻（遊戲小時）。</summary>
        public const float FeedingHour = 9f;
        /// <summary>
        /// 匯入的成熟缸假設有足夠的過濾（圓桶過濾器的過濾量）：MVP 不辨識設備，但照片中穩定運作的缸一定有過濾，
        /// AQ-159 套用時安裝對應的設備。以外掛過濾器計算時，水草稀疏的缸藻類穩定值會貼近壓力門檻。
        /// </summary>
        public const float MatureFiltration = 1f;

        /// <summary>白天燈光的色溫（K），夾在燈具範圍內。</summary>
        public static float LampKelvin(AquariumSceneDescription scene) =>
            Mathf.Clamp(scene.lighting.colorTempK, SceneDescriptionValidator.MinColorTempK, SceneDescriptionValidator.MaxColorTempK);

        /// <summary>燈光強度倍率：0.75 → 1；0 → 0.35；1 → 1.25。</summary>
        public static float LampBrightness(AquariumSceneDescription scene)
        {
            var i = Mathf.Clamp01(scene.lighting.intensity01);
            return i <= NeutralIntensity
                ? Mathf.Lerp(0.35f, 1f, i / NeutralIntensity)
                : Mathf.Lerp(1f, 1.25f, (i - NeutralIntensity) / (1f - NeutralIntensity));
        }

        /// <summary>把燈光套到日夜週期，並把時刻設在燈具最亮的時段（與照片比較）。</summary>
        public static void ApplyLighting(AquariumSceneDescription scene, AquariumDayCycle cycle)
        {
            if (cycle == null) return;
            if (cycle.Profile != null) cycle.Hour = cycle.Profile.PeakHour;
            cycle.SetLampLook(LampKelvin(scene), LampBrightness(scene));
        }

        /// <summary>依建構結果估計水質模型的外部條件（魚的負載、水草覆蓋、沉木量），過濾、打氣與燈具由呼叫端提供。</summary>
        public static WaterQualityInputs EstimateInputs(SceneBuildResult build, WaterQualityProfile profile, float filtration, float aeration, float lightScale)
        {
            var inputs = new WaterQualityInputs { Filtration = filtration, Aeration = aeration, LightScale = lightScale };
            if (profile == null || build == null) return inputs;
            var load = 0f;
            foreach (var fish in build.Fish)
                if (fish.Profile != null) load += fish.Profile.BodyLength * fish.Profile.LoadFactor / profile.referenceBodyLength;
            // 承載量依缸的容積縮放（AQ-160），與遊戲中的 WaterQuality.Capacity 相同。
            var inner = build.InnerSizeM;
            var outer = new Vector3(inner.x + 0.016f, inner.y + 0.008f, inner.z + 0.016f);
            inputs.FishLoad = load / (profile.capacity * Aquarium.Tank.TankDimensions.CapacityScaleFor(outer));
            inputs.PlantCover = Mathf.Clamp01(build.Layout.plants.Count / profile.plantCapacity);
            var wood = 0f;
            for (var i = 0; i < build.Layout.hardscape.Count && i < build.HardscapeProfiles.Count; i++)
                if (build.HardscapeProfiles[i] != null && build.HardscapeProfiles[i].Kind == HardscapeKind.Wood)
                    wood += build.Layout.hardscape[i].pose.Scale;
            inputs.Wood = wood;
            return inputs;
        }

        /// <summary>
        /// 成熟的水質狀態：從剛設好的缸開始，以這座缸的外部條件模擬 <see cref="MatureDays"/> 天（每天 <see cref="FeedingHour"/> 時餵食一次），
        /// 單寧與濁度固定為照片的值；結束時玻璃乾淨、剛在 <see cref="FeedingHour"/> 餵過（最後一次餵食包含在狀態中）。
        /// </summary>
        public static WaterQualityState MatureState(WaterQualityProfile profile, in WaterQualityInputs inputs, DayCycleProfile light,
            float tannin01, float turbidity01)
        {
            var state = WaterQualityState.Fresh;
            state.tannin = Mathf.Clamp01(tannin01);
            state.turbidity = Mathf.Clamp01(turbidity01);
            if (profile == null) return state;
            var step = profile.stepHours;
            var steps = Mathf.CeilToInt(MatureDays * 24f / step);
            var clock = FeedingHour;
            for (var i = 0; i < steps; i++)
            {
                if (clock < step * 0.5f + FeedingHour && clock >= FeedingHour - step * 0.5f) WaterQualityModel.Feed(ref state, profile, 1f);
                var intensity = light != null ? Mathf.Clamp01(light.Evaluate(clock + step * 0.5f).Intensity) : 1f;
                WaterQualityModel.Step(ref state, inputs, profile, intensity, step);
                state.tannin = Mathf.Clamp01(tannin01);
                state.turbidity = Mathf.Clamp01(turbidity01);
                clock = Mathf.Repeat(clock + step, 24f);
            }
            // 迴圈結束時正好是下一次餵食的時刻：餵完這一次，狀態就是「剛餵過」。
            WaterQualityModel.Feed(ref state, profile, 1f);
            state.tannin = Mathf.Clamp01(tannin01);
            state.turbidity = Mathf.Clamp01(turbidity01);
            state.glassDirt = 0f;
            state.carbonHours = 0f;
            state.Clamp();
            return state;
        }

        /// <summary>把成熟的水質與照片的水色套到 WaterQuality，並讓水色立即到位（不漸變）。</summary>
        public static void ApplyWater(WaterQualityState state, WaterQuality quality)
        {
            if (quality == null) return;
            quality.State = state;
            foreach (var appearance in Object.FindObjectsByType<WaterAppearance>()) appearance.Snap();
        }
    }
}

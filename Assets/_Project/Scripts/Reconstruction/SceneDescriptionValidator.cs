using System.Collections.Generic;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Recognition;
using Aquarium.Shop;
using Aquarium.Simulation;
using UnityEngine;

namespace Aquarium.Reconstruction
{
    /// <summary>驗證所需的目錄與參數；Shop 與 Water 可省略（省略時不檢查數量上限與生物負載）。</summary>
    public sealed class SceneValidationContext
    {
        public RecognitionCatalog Catalog;
        public ShopCatalog Shop;
        public WaterQualityProfile Water;
    }

    /// <summary>
    /// 場景描述的內容驗證（AQ-156），三個等級：
    /// 錯誤（不可套用，原場景不變）——未知或種類不符的 catalogId、重複的造景 id、無效的 hostId、物件大於缸體、數值超出範圍、單位不合理；
    /// 警告（可以套用，套用前列出）——飼養密度與混養（沿用 StockingAdvisor）、超過商品上限、物件會被推回缸內、尺寸或色溫會被夾制；
    /// 資訊（僅顯示）——以通用項目替代、未使用的生成模型。
    /// 真實魚缸可能違反遊戲規則卻運作良好，所以遊戲規則類問題只發警告。
    /// </summary>
    public static class SceneDescriptionValidator
    {
        /// <summary>缸體內部尺寸的合理範圍（公尺）；超出時多半是單位錯誤（例如填了公分）。</summary>
        public const float MinTankSizeM = 0.2f;
        public const float MaxTankSizeM = 3f;
        /// <summary>燈具支援的色溫範圍；超出時夾在範圍內並發警告。</summary>
        public const float MinColorTempK = 4000f;
        public const float MaxColorTempK = 10000f;

        /// <summary>讀取 JSON 並驗證內容；格式錯誤時 description 為 null。</summary>
        public static SceneValidationReport ValidateJson(string json, SceneValidationContext context, out AquariumSceneDescription description,
            IReadOnlyList<ISceneUpgradeStep> upgradeSteps = null)
        {
            var report = new SceneValidationReport();
            description = SceneDescriptionJson.Read(json, report, upgradeSteps);
            if (description != null) Validate(description, context, report);
            return report;
        }

        public static void Validate(AquariumSceneDescription scene, SceneValidationContext context, SceneValidationReport report)
        {
            substitutedReported = new HashSet<string>();
            var catalog = context?.Catalog;
            if (catalog == null)
            {
                report.Error(SceneValidationReport.UnknownCatalogId, string.Empty, "沒有辨識目錄，無法驗證 catalogId");
                return;
            }

            if (scene.coordinateSystem != AquariumSceneDescription.NormalizedCoordinateSystem)
                report.Error(SceneValidationReport.InvalidCoordinateSystem, "coordinateSystem",
                    $"只支援 {AquariumSceneDescription.NormalizedCoordinateSystem}，實際是「{scene.coordinateSystem}」");
            if (scene.seed < 0) report.Error(SceneValidationReport.OutOfRange, "seed", "seed 必須 ≥ 0");
            if (scene.simulation.initialState != AquariumSceneDescription.MatureState)
                report.Error(SceneValidationReport.UnsupportedInitialState, "simulation.initialState",
                    $"目前只支援「{AquariumSceneDescription.MatureState}」，實際是「{scene.simulation.initialState}」");

            // 缸體
            var size = scene.tank.innerSizeM;
            var tankOk = true;
            for (var axis = 0; axis < 3; axis++)
                if (!(size[axis] >= MinTankSizeM && size[axis] <= MaxTankSizeM))
                {
                    report.Error(SceneValidationReport.ImplausibleUnit, $"tank.innerSizeM.{"xyz"[axis]}",
                        $"{size[axis]} 公尺不合理（{MinTankSizeM}～{MaxTankSizeM}）；尺寸的單位是公尺");
                    tankOk = false;
                }
            if (tankOk)
            {
                // 支援的缸體範圍（AQ-160，外部尺寸＝內部尺寸加玻璃）。
                var outer = new Vector3(size.x + 0.016f, size.y + 0.008f, size.z + 0.016f);
                var min = Aquarium.Tank.TankDimensions.MinOuterSize;
                var max = Aquarium.Tank.TankDimensions.MaxOuterSize;
                for (var axis = 0; axis < 3; axis++)
                    if (outer[axis] < min[axis] - 1e-4f || outer[axis] > max[axis] + 1e-4f)
                    {
                        report.Error(SceneValidationReport.TankSizeUnsupported, $"tank.innerSizeM.{"xyz"[axis]}",
                            $"{size[axis] * 100f:F0} cm 超出支援的缸體範圍（外部 {min[axis] * 100f:F0}～{max[axis] * 100f:F0} cm）");
                        tankOk = false;
                    }
            }
            Range(report, "tank.waterLevel01", scene.tank.waterLevel01, 0.3f, 1f);

            // 底床
            var substrateEntry = Catalog(report, catalog, "substrate.catalogId", scene.substrate.catalogId, RecognitionKind.Substrate);
            _ = substrateEntry;
            var maxDepth = tankOk ? size.y * 0.5f : 1f;
            Range(report, "substrate.frontDepthM", scene.substrate.frontDepthM, 0f, maxDepth);
            Range(report, "substrate.backDepthM", scene.substrate.backDepthM, 0f, maxDepth);

            // 燈光與水色
            var temp = scene.lighting.colorTempK;
            if (Range(report, "lighting.colorTempK", temp, 1000f, 20000f) && (temp < MinColorTempK || temp > MaxColorTempK))
                report.Warning(SceneValidationReport.LightClamped, "lighting.colorTempK",
                    $"{temp:F0} K 超出燈具範圍，會夾在 {MinColorTempK:F0}～{MaxColorTempK:F0} K");
            Range(report, "lighting.intensity01", scene.lighting.intensity01, 0f, 1f);
            Range(report, "water.tannin01", scene.water.tannin01, 0f, 1f);
            Range(report, "water.turbidity01", scene.water.turbidity01, 0f, 1f);

            // 造景
            var hardscapeIds = new HashSet<int>();
            for (var i = 0; i < scene.hardscape.Count; i++)
            {
                var item = scene.hardscape[i];
                var path = $"hardscape[{i}]";
                if (item.id < 1) report.Error(SceneValidationReport.OutOfRange, path + ".id", "id 必須 ≥ 1");
                else if (!hardscapeIds.Add(item.id)) report.Error(SceneValidationReport.DuplicateId, path + ".id", $"id {item.id} 重複");
                if (!string.IsNullOrEmpty(item.generatedAssetId))
                    report.Info(SceneValidationReport.GeneratedAssetIgnored, path + ".generatedAssetId", "專屬生成模型尚未支援，使用目錄素材");
                Position(report, path + ".position01", item.position01);
                if (!(item.sizeScale > 0f && item.sizeScale <= 10f))
                {
                    report.Error(SceneValidationReport.OutOfRange, path + ".sizeScale", $"{item.sizeScale} 超出範圍（0～10）");
                    continue;
                }
                var entry = Catalog(report, catalog, path + ".catalogId", item.catalogId, RecognitionKind.Hardscape);
                var profile = entry != null && entry.profiles.Length > 0
                    ? entry.profiles[scene.HardscapeVariantIndex(item, entry.profiles.Length)] as HardscapeProfile
                    : null;
                if (profile == null) continue;
                var range = profile.ScaleRange;
                var scale = Mathf.Clamp(item.sizeScale, range.x, range.y);
                if (!Mathf.Approximately(scale, item.sizeScale))
                    report.Warning(SceneValidationReport.SizeScaleClamped, path + ".sizeScale",
                        $"{item.sizeScale:0.##} 超出這種素材的範圍，會夾在 {range.x:0.##}～{range.y:0.##}");
                if (tankOk)
                {
                    var nominal = profile.NominalSizeM * scale;
                    // 水平方向可以旋轉，取寬與深較小的一邊比較最長的水平尺寸。
                    var horizontal = Mathf.Max(nominal.x, nominal.z);
                    if (horizontal > Mathf.Max(size.x, size.z) || Mathf.Min(nominal.x, nominal.z) > Mathf.Min(size.x, size.z) || nominal.y > size.y)
                        report.Error(SceneValidationReport.ObjectLargerThanTank, path,
                            $"放大 {scale:0.##} 倍後約 {nominal.x * 100f:F0}×{nominal.y * 100f:F0}×{nominal.z * 100f:F0} cm，大於缸體 {size.x * 100f:F0}×{size.y * 100f:F0}×{size.z * 100f:F0} cm");
                }
            }

            // 水草
            for (var i = 0; i < scene.plants.Count; i++)
            {
                var item = scene.plants[i];
                var path = $"plants[{i}]";
                Position(report, path + ".position01", item.position01);
                Range(report, path + ".scale", item.scale, 0.1f, 3f);
                if (item.variant < 0) report.Error(SceneValidationReport.OutOfRange, path + ".variant", "variant 必須 ≥ 0");
                var entry = Catalog(report, catalog, path + ".catalogId", item.catalogId, RecognitionKind.Plant);
                var profile = entry != null && entry.profiles.Length > 0 ? entry.profiles[0] as PlantProfile : null;
                if (profile == null) continue;
                if (profile.VariantCount > 0 && item.variant >= profile.VariantCount)
                    report.Warning(SceneValidationReport.VariantWrapped, path + ".variant",
                        $"這種水草只有 {profile.VariantCount} 個變體，會改用 {item.variant % profile.VariantCount}");
                if (item.hostId.HasValue)
                {
                    if (!profile.Epiphyte)
                        report.Error(SceneValidationReport.InvalidHost, path + ".hostId", $"{entry.displayName}不是附生植物，不能指定宿主");
                    else if (!hardscapeIds.Contains(item.hostId.Value))
                        report.Error(SceneValidationReport.InvalidHost, path + ".hostId", $"找不到 id {item.hostId.Value} 的造景物");
                }
                else if (profile.Epiphyte)
                    report.Error(SceneValidationReport.HostRequired, path + ".hostId", $"{entry.displayName}是附生植物，必須指定宿主（hostId）");
            }

            // 魚
            var species = new List<(FishProfile profile, int count, int index)>();
            for (var i = 0; i < scene.fish.Count; i++)
            {
                var group = scene.fish[i];
                var path = $"fish[{i}]";
                Range(report, path + ".count", group.count, 1f, 1000f);
                Position(report, path + ".spawnRegion01.center", group.spawnCenter01);
                for (var axis = 0; axis < 3; axis++)
                    if (!(group.spawnSize01[axis] > 0f && group.spawnSize01[axis] <= 1f))
                        report.Error(SceneValidationReport.OutOfRange, $"{path}.spawnRegion01.size.{"xyz"[axis]}", $"{group.spawnSize01[axis]} 超出範圍（0～1）");
                var entry = Catalog(report, catalog, path + ".catalogId", group.catalogId, RecognitionKind.Fish);
                var profile = entry != null && entry.profiles.Length > 0 ? entry.profiles[0] as FishProfile : null;
                if (profile == null || group.count < 1) continue;
                var merged = false;
                for (var s = 0; s < species.Count; s++)
                    if (species[s].profile == profile)
                    {
                        species[s] = (profile, species[s].count + group.count, species[s].index);
                        merged = true;
                    }
                if (!merged) species.Add((profile, group.count, i));
            }
            Stocking(scene, context, report, species, tankOk);
        }

        /// <summary>沿用商店的入缸建議：每個物種以「缸中其他物種已經在」的狀態評估一次，加上商品的數量上限。</summary>
        private static void Stocking(AquariumSceneDescription scene, SceneValidationContext context, SceneValidationReport report,
            List<(FishProfile profile, int count, int index)> species, bool tankOk)
        {
            if (species.Count == 0) return;
            var liters = tankOk ? scene.tank.innerSizeM.x * scene.tank.innerSizeM.y * scene.tank.innerSizeM.z * 1000f : 0f;
            var water = context.Water;
            var inner = scene.tank.innerSizeM;
            var capacity = water != null && tankOk
                ? water.capacity * Aquarium.Tank.TankDimensions.CapacityScaleFor(new Vector3(inner.x + 0.016f, inner.y + 0.008f, inner.z + 0.016f))
                : 0f;
            float LoadOf(FishProfile p) => water != null && capacity > 0f ? p.BodyLength * p.LoadFactor / water.referenceBodyLength / capacity : 0f;

            var totalLoad = 0f;
            foreach (var s in species) totalLoad += LoadOf(s.profile) * s.count;
            var others = new List<FishProfile>();
            foreach (var s in species) others.Add(s.profile);
            foreach (var s in species)
            {
                var path = $"fish[{s.index}]";
                var advice = StockingAdvisor.Evaluate(new StockingInput
                {
                    Species = s.profile,
                    Owned = 0,
                    Adding = s.count,
                    LoadBefore = totalLoad - LoadOf(s.profile) * s.count,
                    LoadPerFish = LoadOf(s.profile),
                    TankLiters = liters,
                    OtherSpecies = others,
                });
                foreach (var warning in advice.Warnings) report.Warning(SceneValidationReport.Stocking, path, warning);
                if (context.Shop != null && context.Shop.TryGet(s.profile.Recognition.catalogId, out var product) &&
                    product.MaxOwned > 0 && s.count > product.MaxOwned)
                    report.Warning(SceneValidationReport.FishCountLimit, path + ".count",
                        $"{s.count} 條超過遊戲的上限 {product.MaxOwned}，只會放入 {product.MaxOwned} 條");
            }
        }

        /// <summary>替代品只在第一次出現時列出（照片重建的水草一種可能有數百叢）。</summary>
        [System.ThreadStatic] private static HashSet<string> substitutedReported;

        private static RecognitionCatalog.Entry Catalog(SceneValidationReport report, RecognitionCatalog catalog, string path, string id, RecognitionKind kind)
        {
            if (string.IsNullOrEmpty(id) || !catalog.TryGet(id, out var entry))
            {
                report.Error(SceneValidationReport.UnknownCatalogId, path, $"目錄 {catalog.CatalogVersion} 中沒有「{id}」");
                return null;
            }
            if (entry.kind != kind)
            {
                report.Error(SceneValidationReport.WrongKind, path, $"「{id}」是 {entry.kind}，這裡需要 {kind}");
                return null;
            }
            if (!catalog.TryResolve(id, out var concrete, out var substituted))
            {
                report.Error(SceneValidationReport.UnknownCatalogId, path, $"「{id}」的替代素材 {entry.standInId} 不存在");
                return null;
            }
            if (substituted && (substitutedReported == null || substitutedReported.Add(id)))
                report.Info(SceneValidationReport.Substituted, path, $"{entry.displayName}以「{concrete.displayName}」替代：{entry.standInReason}");
            return concrete;
        }

        private static bool Range(SceneValidationReport report, string path, float value, float min, float max)
        {
            if (value >= min && value <= max) return true;
            report.Error(SceneValidationReport.OutOfRange, path, $"{value} 超出範圍（{min}～{max}）");
            return false;
        }

        /// <summary>正規化座標：略為超出缸內會被推回（警告），離譜的值是錯誤。</summary>
        private static void Position(SceneValidationReport report, string path, Vector3 p)
        {
            for (var axis = 0; axis < 3; axis++)
                if (!(p[axis] >= -1f && p[axis] <= 2f))
                {
                    report.Error(SceneValidationReport.OutOfRange, $"{path}.{"xyz"[axis]}", $"{p[axis]} 超出範圍（正規化座標應在 0～1）");
                    return;
                }
            for (var axis = 0; axis < 3; axis++)
                if (p[axis] < 0f || p[axis] > 1f)
                {
                    report.Warning(SceneValidationReport.OutOfBounds, path, $"位置 ({p.x:0.##}, {p.y:0.##}, {p.z:0.##}) 在缸外，會被推回缸內");
                    return;
                }
        }
    }
}

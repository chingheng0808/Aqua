using System;
using System.Collections.Generic;
using Aquarium.Aquascape;
using Aquarium.Plants;
using Aquarium.Recognition;
using UnityEngine;

namespace Aquarium.Reconstruction
{
    /// <summary>
    /// 草稿轉換（AQ-166）：依階段 9 文件的位置推定規則，把確認後的 SceneDraft 確定性地轉成 AquariumSceneDescription，不使用深度模型。
    ///
    /// x、y 取自 box01（造景物用底部中點，水草叢在框內散佈；y 由建構貼合底床）；z 依圖層在範圍內以 seed 取值：
    /// 預設圖層取自目錄（前 0.05–0.30、中 0.30–0.65、中後 0.40–0.80、後 0.65–0.95），AI 的 layerHint 與玩家選的「前／中／後」用三等分
    /// （0.05–0.33、0.33–0.66、0.66–0.95）；附生跟著宿主。造景尺寸 sizeScale = clamp(框寬 × 缸寬 ÷ nominalSizeM.x, 0.5, 2.0)；
    /// 水草叢數依框面積與 PlantProfile 的密度；魚的活動區域取框的 x、y 與缸深的 10%–90%。玩家的 review 覆寫以上推定。
    /// </summary>
    public static class DraftConverter
    {
        public const string Unresolved = "UNRESOLVED_UNKNOWN";
        public const string Ignored = "IGNORED";
        public const string Approximate = "APPROXIMATE";
        public const string HostMissing = "HOST_MISSING";

        public const int MaxClumpsPerItem = 400;
        public const int MaxEpiphyteClumps = 8;

        /// <summary>圖層的 z 範圍（0 = 前，1 = 後）。</summary>
        public static Vector2 DefaultRange(RecognitionLayer layer) => layer switch
        {
            RecognitionLayer.Front => new Vector2(0.05f, 0.30f),
            RecognitionLayer.MidBack => new Vector2(0.40f, 0.80f),
            RecognitionLayer.Back => new Vector2(0.65f, 0.95f),
            _ => new Vector2(0.30f, 0.65f),
        };

        /// <summary>「前／中／後」三等分（玩家手動選擇或 AI 的 layerHint）。</summary>
        public static Vector2 ManualRange(string layer) => layer switch
        {
            "front" => new Vector2(0.05f, 0.33f),
            "back" => new Vector2(0.66f, 0.95f),
            _ => new Vector2(0.33f, 0.66f),
        };

        /// <summary>以 photoId 決定的 seed（同一張照片每次相同）。</summary>
        public static int SeedFor(SceneDraft draft)
        {
            unchecked
            {
                var hash = 2166136261u;
                foreach (var c in draft.photoId ?? string.Empty) hash = (hash ^ c) * 16777619u;
                return (int)(hash & 0x7fffffff);
            }
        }

        /// <summary>轉換並以 SceneDescriptionValidator 驗證；錯誤的路徑指向草稿項目（items[i]）。</summary>
        public static AquariumSceneDescription ConvertAndValidate(SceneDraft draft, SceneValidationContext context, out SceneValidationReport report, int seed = -1)
        {
            report = new SceneValidationReport();
            var scene = Convert(draft, context.Catalog, report, seed);
            if (scene != null && report.CanApply) SceneDescriptionValidator.Validate(scene, context, report);
            return report.CanApply ? scene : null;
        }

        public static AquariumSceneDescription Convert(SceneDraft draft, RecognitionCatalog catalog, SceneValidationReport report, int seed = -1)
        {
            var look = draft.EffectiveLook;
            var scene = new AquariumSceneDescription
            {
                sceneId = "photo-" + draft.photoId,
                seed = seed >= 0 ? seed : SeedFor(draft),
                tank = { innerSizeM = draft.tankInnerSizeM, waterLevel01 = draft.waterLevel01 },
                substrate = { catalogId = draft.EffectiveSubstrate, frontDepthM = draft.frontDepthM, backDepthM = draft.backDepthM },
                lighting = { colorTempK = look.colorTempK, intensity01 = look.intensity01 },
                water = { tannin01 = look.tannin01, turbidity01 = look.turbidity01 },
                simulation = { initialState = AquariumSceneDescription.MatureState },
            };
            var size = draft.tankInnerSizeM;

            // 先決定每個項目確認後的 catalogId，並處理忽略與未處理的 unknown。
            var resolved = new RecognitionCatalog.Entry[draft.items.Count];
            for (var i = 0; i < draft.items.Count; i++)
            {
                var item = draft.items[i];
                var path = $"items[{i}]（{item.draftId}）";
                if (item.Ignored)
                {
                    report.Info(Ignored, path, "已忽略");
                    continue;
                }
                var id = item.EffectiveCatalogId;
                if (string.IsNullOrEmpty(id))
                {
                    report.Error(Unresolved, path, "unknown 的項目必須選擇替代品或忽略");
                    continue;
                }
                if (!catalog.TryGet(id, out var entry) || entry.kind.ToString().ToLowerInvariant() != item.kind)
                {
                    report.Error(SceneValidationReport.UnknownCatalogId, path, $"「{id}」不在目錄中或種類不是 {item.kind}");
                    continue;
                }
                resolved[i] = entry;
                if (item.match == "approximate" && string.IsNullOrEmpty(item.review.catalogId))
                    report.Info(Approximate, path, $"外觀近似，以「{entry.displayName}」呈現");
            }
            if (!report.CanApply) return null;

            // 造景物：依項目順序編 id，附生水草以 draftId 找宿主。
            var hostIds = new Dictionary<string, int>();
            var hostZ = new Dictionary<int, float>();
            for (var i = 0; i < draft.items.Count; i++)
            {
                var item = draft.items[i];
                var entry = resolved[i];
                if (entry == null || item.kind != "hardscape") continue;
                var random = Random(scene.seed, i, 11);
                var hardscape = new AquariumSceneDescription.HardscapeItem { id = scene.hardscape.Count + 1, catalogId = entry.catalogId };
                var z = item.review.z01 ?? Lerp(RangeFor(item, entry), random);
                hardscape.position01 = new Vector3(item.review.x01 ?? item.box01.center.x, 0f, z);
                var yaw = item.review.yawDeg ?? Mathf.Lerp(-35f, 35f, (float)random.NextDouble());
                hardscape.rotationDeg = new Vector3(0f, yaw, 0f);
                hardscape.sizeScale = item.review.sizeScale ?? SizeScaleFor(scene, hardscape, catalog, item.box01.width * size.x);
                scene.hardscape.Add(hardscape);
                hostIds[item.draftId] = hardscape.id;
                hostZ[hardscape.id] = z;
            }

            // 水草：附生的貼在宿主上，其他的在框內散佈。
            for (var i = 0; i < draft.items.Count; i++)
            {
                var item = draft.items[i];
                var entry = resolved[i];
                if (entry == null || item.kind != "plant") continue;
                if (!catalog.TryResolve(entry.catalogId, out var concrete, out _) || !(concrete.profiles[0] is PlantProfile profile)) continue;
                var path = $"items[{i}]（{item.draftId}）";
                var random = Random(scene.seed, i, 23);
                var variants = Mathf.Max(1, profile.VariantCount);
                if (profile.Epiphyte)
                {
                    var host = !string.IsNullOrEmpty(item.attachedTo) && hostIds.TryGetValue(item.attachedTo, out var id) ? id : NearestHost(scene, item.box01.center.x);
                    if (host == 0)
                    {
                        report.Warning(HostMissing, path, $"{entry.displayName}是附生植物，但缸中沒有造景物可以附著，已略過");
                        continue;
                    }
                    if (string.IsNullOrEmpty(item.attachedTo) || !hostIds.ContainsKey(item.attachedTo))
                        report.Info(HostMissing, path, "沒有指定宿主，附著在最近的造景物上");
                    var area = item.box01.width * size.x * item.box01.height * size.y;
                    var count = Mathf.Clamp(Mathf.RoundToInt(area * profile.ClumpsPerSquareMeter), 1, MaxEpiphyteClumps);
                    for (var k = 0; k < count; k++)
                        scene.plants.Add(new AquariumSceneDescription.PlantItem
                        {
                            catalogId = entry.catalogId,
                            variant = random.Next(variants),
                            position01 = new Vector3(Mathf.Lerp(item.box01.xMin, item.box01.xMax, (float)random.NextDouble()),
                                Mathf.Lerp(item.box01.yMin, item.box01.yMax, (float)random.NextDouble()), hostZ[host]),
                            yawDeg = (float)random.NextDouble() * 360f,
                            scale = Mathf.Lerp(0.9f, 1.1f, (float)random.NextDouble()),
                            hostId = host,
                        });
                    continue;
                }

                var range = RangeFor(item, entry);
                if (item.review.z01.HasValue) range = new Vector2(Mathf.Clamp01(item.review.z01.Value - 0.05f), Mathf.Clamp01(item.review.z01.Value + 0.05f));
                var xShift = item.review.x01.HasValue ? item.review.x01.Value - item.box01.center.x : 0f;
                var depth = (range.y - range.x) * size.z * 0.6f;
                var clumps = Mathf.Clamp(Mathf.RoundToInt(item.box01.width * size.x * depth * profile.ClumpsPerSquareMeter), 1, MaxClumpsPerItem);
                for (var k = 0; k < clumps; k++)
                    scene.plants.Add(new AquariumSceneDescription.PlantItem
                    {
                        catalogId = entry.catalogId,
                        variant = random.Next(variants),
                        position01 = new Vector3(Mathf.Clamp01(Mathf.Lerp(item.box01.xMin, item.box01.xMax, (float)random.NextDouble()) + xShift), 0f,
                            Mathf.Lerp(range.x, range.y, (float)random.NextDouble())),
                        yawDeg = (float)random.NextDouble() * 360f,
                        scale = Mathf.Lerp(0.9f, 1.1f, (float)random.NextDouble()),
                    });
            }

            // 魚：活動區域取框的 x、y，z 為缸深的 10%–90%。
            for (var i = 0; i < draft.items.Count; i++)
            {
                var item = draft.items[i];
                var entry = resolved[i];
                if (entry == null || item.kind != "fish") continue;
                scene.fish.Add(new AquariumSceneDescription.FishGroup
                {
                    catalogId = entry.catalogId,
                    count = item.EffectiveCount,
                    spawnCenter01 = new Vector3(item.review.x01 ?? item.box01.center.x, item.box01.center.y, 0.5f),
                    spawnSize01 = new Vector3(Mathf.Max(0.1f, item.box01.width), Mathf.Max(0.1f, item.box01.height), 0.8f),
                });
            }
            return scene;
        }

        /// <summary>z 範圍：玩家選的圖層 &gt; AI 的 layerHint（三等分）&gt; 目錄的預設圖層。</summary>
        public static Vector2 RangeFor(SceneDraft.Item item, RecognitionCatalog.Entry entry)
        {
            if (!string.IsNullOrEmpty(item.review.layer)) return ManualRange(item.review.layer);
            if (!string.IsNullOrEmpty(item.layerHint)) return ManualRange(item.layerHint);
            return DefaultRange(entry.layer);
        }

        /// <summary>
        /// sizeScale = clamp(框寬（公尺）÷ 素材實際寬度, 0.5, 2.0)，再限制在放得進缸內（寬、深 95%、高 90%）；素材變體與建構時相同（seed 與 id）。
        /// 只看框寬時，高而窄的沉木放大兩倍可能比缸還高。
        /// </summary>
        public static float SizeScaleFor(AquariumSceneDescription scene, AquariumSceneDescription.HardscapeItem item, RecognitionCatalog catalog, float boxWidthM)
        {
            if (!catalog.TryResolve(item.catalogId, out var concrete, out _) || concrete.profiles.Length == 0) return 1f;
            var profile = concrete.profiles[scene.HardscapeVariantIndex(item, concrete.profiles.Length)] as HardscapeProfile;
            var nominal = profile != null ? profile.NominalSizeM : Vector3.one * 0.1f;
            var scale = Mathf.Clamp(boxWidthM / Mathf.Max(0.01f, nominal.x), 0.5f, 2f);
            var inner = scene.tank.innerSizeM;
            var fit = Mathf.Min(inner.x * 0.95f / Mathf.Max(0.01f, Mathf.Max(nominal.x, nominal.z)),
                Mathf.Min(inner.z * 0.95f / Mathf.Max(0.01f, Mathf.Min(nominal.x, nominal.z)), inner.y * 0.9f / Mathf.Max(0.01f, nominal.y)));
            return Mathf.Max(0.5f, Mathf.Min(scale, fit));
        }

        private static int NearestHost(AquariumSceneDescription scene, float x01)
        {
            var best = 0;
            var distance = float.MaxValue;
            foreach (var item in scene.hardscape)
                if (Mathf.Abs(item.position01.x - x01) < distance)
                {
                    distance = Mathf.Abs(item.position01.x - x01);
                    best = item.id;
                }
            return best;
        }

        private static float Lerp(Vector2 range, System.Random random) => Mathf.Lerp(range.x, range.y, (float)random.NextDouble());

        private static System.Random Random(int seed, int index, int salt) => new System.Random(unchecked(seed * 486187739 + index * 7919 + salt));
    }
}

using System;
using System.IO;
using System.Linq;
using Aquarium.Aquascape;
using Aquarium.Plants;
using Aquarium.Reconstruction;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Reconstruction
{
    /// <summary>
    /// 草稿轉換的驗證（AQ-166），不更動場景與資產：
    /// ① 文件中的範例草稿（燈科魚、沉木、附生的榕、後景的苦草、被忽略的 unknown）轉換結果與手算一致；② 同一份草稿兩次轉換逐位元相同；
    /// ③ 手動圖層與位置、尺寸、數量的覆寫生效；④ sizeScale 夾在 0.5～2；⑤ 未處理的 unknown 與錯誤的 ID 回報錯誤並指出草稿項目；
    /// ⑥ 轉換結果通過場景描述驗證並可以建構；⑦ 草稿的 JSON 讀寫往返一致。
    /// </summary>
    public static class ValidateDraftConversion
    {
        [MenuItem("Aquarium/Validation/Validate Draft Conversion")]
        public static void Run()
        {
            try
            {
                var context = SceneDescriptionContext.Load();
                var json = File.ReadAllText($"{SceneDescriptionContext.ExamplesFolder}/draft-example.json");
                var draft = SceneDraft.FromJson(json);
                Require(SceneDraft.FromJson(draft.ToJson()).ToJson() == draft.ToJson(), "草稿 JSON 讀寫往返不一致");

                var scene = DraftConverter.ConvertAndValidate(draft, context, out var report);
                Require(scene != null, "範例草稿轉換或驗證失敗：\n" + report);
                var expected = ValidateExample(draft, scene, report, context);
                var again = DraftConverter.ConvertAndValidate(SceneDraft.FromJson(json), context, out _);
                Require(SceneDescriptionJson.Write(again) == SceneDescriptionJson.Write(scene), "同一份草稿兩次轉換的結果不同");
                var build = SceneBuilder.Build(scene, context.Catalog, context.Shop, Vector3.zero);
                Require(build.Layout.hardscape.Count == 1 && build.Fish.Count == 20, "轉換結果無法正確建構");

                var overrides = ValidateOverrides(json, context);
                var errors = ValidateErrors(json, context);
                Debug.Log($"[AQ-166] 草稿轉換驗證通過：{expected}；兩次轉換逐位元相同、結果通過場景描述驗證並可建構；{overrides}；{errors}；草稿 JSON 讀寫往返一致");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message + "\n" + exception.StackTrace);
            }
        }

        private static string ValidateExample(SceneDraft draft, AquariumSceneDescription scene, SceneValidationReport report, SceneValidationContext context)
        {
            Require(scene.tank.innerSizeM == new Vector3(0.9f, 0.45f, 0.45f) && Mathf.Approximately(scene.tank.waterLevel01, 0.92f), "缸體尺寸或水位不對");
            Require(scene.substrate.catalogId == "substrate.aquasoil.dark" && Mathf.Approximately(scene.substrate.backDepthM, 0.08f), "底床不對");
            Require(Mathf.Approximately(scene.lighting.colorTempK, 7000f) && Mathf.Approximately(scene.water.tannin01, 0.1f), "燈光水色不對");
            Require(scene.simulation.initialState == "mature" && scene.sceneId == "photo-local-7f3a2c", "起始狀態或 sceneId 不對");

            // 魚：建議數量 20，活動區域取框的 x、y，z 為缸深 10%–90%。
            var fish = scene.fish.Single();
            Require(fish.catalogId == "fish.neon_tetra" && fish.count == 20, "魚的物種或數量不對");
            Require(Near(fish.spawnCenter01, new Vector3(0.52f, 0.61f, 0.5f)) && Near(fish.spawnSize01, new Vector3(0.68f, 0.38f, 0.8f)), "魚的活動區域不對");

            // 沉木：底部中點 x = 0.48；layerHint mid → z 在 0.33–0.66；sizeScale = clamp(0.36 × 0.9 ÷ 實際寬度, 0.5, 2)。
            var wood = scene.hardscape.Single();
            Require(wood.id == 1 && wood.catalogId == "hardscape.wood.branch.generic" && Mathf.Approximately(wood.position01.x, 0.48f) && wood.position01.y == 0f, "沉木的 id、物種或 x 不對");
            Require(wood.position01.z >= 0.33f && wood.position01.z <= 0.66f, $"沉木的 z {wood.position01.z} 不在中景範圍");
            context.Catalog.TryResolve(wood.catalogId, out var woodEntry, out _);
            var profile = (HardscapeProfile)woodEntry.profiles[scene.HardscapeVariantIndex(wood, woodEntry.profiles.Length)];
            var n = profile.NominalSizeM;
            var fit = Mathf.Min(0.9f * 0.95f / Mathf.Max(n.x, n.z), Mathf.Min(0.45f * 0.95f / Mathf.Min(n.x, n.z), 0.45f * 0.9f / n.y));
            var expectedScale = Mathf.Max(0.5f, Mathf.Min(Mathf.Clamp(0.36f * 0.9f / n.x, 0.5f, 2f), fit));
            Require(Mathf.Abs(wood.sizeScale - expectedScale) < 1e-5f, $"sizeScale {wood.sizeScale} ≠ 手算的 {expectedScale}");

            // 附生的榕：以莫絲替代，附著在 id 1，z 與宿主相同，叢數 = clamp(面積 × 密度, 1, 8)。
            var moss = scene.plants.Where(p => p.hostId.HasValue).ToList();
            context.Catalog.TryResolve("plant.epiphyte.generic", out var mossEntry, out _);
            var mossProfile = (PlantProfile)mossEntry.profiles[0];
            var mossCount = Mathf.Clamp(Mathf.RoundToInt(0.08f * 0.9f * 0.1f * 0.45f * mossProfile.ClumpsPerSquareMeter), 1, DraftConverter.MaxEpiphyteClumps);
            Require(moss.Count == mossCount && moss.All(p => p.hostId == 1 && p.catalogId == "plant.epiphyte.generic" && Mathf.Approximately(p.position01.z, wood.position01.z) &&
                                                         p.position01.x >= 0.44f && p.position01.x <= 0.52f && p.position01.y >= 0.2f && p.position01.y <= 0.3f),
                $"附生水草不對（{moss.Count} 叢，手算 {mossCount}）");

            // 苦草：沒有 layerHint → 目錄的後景（0.65–0.95），叢數 = 框寬 × 深度 × 密度。
            var vallisneria = scene.plants.Where(p => p.catalogId == "plant.vallisneria").ToList();
            context.Catalog.TryResolve("plant.vallisneria", out var vEntry, out _);
            var vCount = Mathf.Clamp(Mathf.RoundToInt(0.2f * 0.9f * (0.95f - 0.65f) * 0.45f * 0.6f * ((PlantProfile)vEntry.profiles[0]).ClumpsPerSquareMeter), 1, DraftConverter.MaxClumpsPerItem);
            Require(vallisneria.Count == vCount && vallisneria.All(p => p.position01.z >= 0.65f && p.position01.z <= 0.95f && p.position01.x >= 0.05f && p.position01.x <= 0.25f && p.hostId == null),
                $"苦草不對（{vallisneria.Count} 叢，手算 {vCount}）");

            // 被忽略的 unknown 不出現；報告列出近似與忽略（資訊）。
            Require(scene.plants.Count == moss.Count + vallisneria.Count, "被忽略的項目不應出現");
            Require(report.Has(DraftConverter.Ignored) && report.Has(DraftConverter.Approximate) && report.Has(SceneValidationReport.Substituted), $"報告缺少資訊：\n{report}");
            return $"範例草稿與手算一致（燈科魚 20 條、沉木 x 0.48／z {wood.position01.z:0.00}／尺寸 ×{wood.sizeScale:0.00}、附生 {moss.Count} 叢在沉木上、後景苦草 {vallisneria.Count} 叢、unknown 已忽略）";
        }

        private static string ValidateOverrides(string json, SceneValidationContext context)
        {
            var draft = SceneDraft.FromJson(json);
            var wood = draft.items.First(i => i.draftId == "h1");
            wood.review.status = SceneDraft.ReviewStatus.Edited;
            wood.review.layer = "front";
            var fish = draft.items.First(i => i.draftId == "f1");
            fish.review.status = SceneDraft.ReviewStatus.Edited;
            fish.review.count = 8;
            fish.review.catalogId = "fish.tetra.small.generic";
            var vallisneria = draft.items.First(i => i.draftId == "p2");
            vallisneria.review.status = SceneDraft.ReviewStatus.Edited;
            vallisneria.review.layer = "mid";
            draft.lookReview = new SceneDraft.Look { colorTempK = 5500f, intensity01 = 0.5f, tannin01 = 0.4f, turbidity01 = 0.1f };
            draft.substrateReview = "substrate.sand.light";
            var scene = DraftConverter.ConvertAndValidate(draft, context, out var report);
            Require(scene != null, "覆寫後轉換失敗：\n" + report);
            Require(scene.hardscape[0].position01.z >= 0.05f && scene.hardscape[0].position01.z <= 0.33f, "手動選「前」沒有生效");
            Require(scene.fish[0].count == 8 && scene.fish[0].catalogId == "fish.tetra.small.generic", "數量或物種的覆寫沒有生效");
            Require(scene.plants.Where(p => p.catalogId == "plant.vallisneria").All(p => p.position01.z >= 0.33f && p.position01.z <= 0.66f), "水草的手動圖層沒有生效");
            Require(Mathf.Approximately(scene.lighting.colorTempK, 5500f) && Mathf.Approximately(scene.water.tannin01, 0.4f) && scene.substrate.catalogId == "substrate.sand.light",
                "燈光水色或底床的覆寫沒有生效");

            // 位置、尺寸、朝向的覆寫；sizeScale 的夾制。
            wood.review.x01 = 0.2f;
            wood.review.z01 = 0.7f;
            wood.review.sizeScale = 1.3f;
            wood.review.yawDeg = 45f;
            scene = DraftConverter.ConvertAndValidate(draft, context, out report);
            var h = scene.hardscape[0];
            Require(Mathf.Approximately(h.position01.x, 0.2f) && Mathf.Approximately(h.position01.z, 0.7f) && Mathf.Approximately(h.sizeScale, 1.3f) && Mathf.Approximately(h.rotationDeg.y, 45f),
                "位置、尺寸或朝向的覆寫沒有生效");
            Require(scene.plants.Where(p => p.hostId == 1).All(p => Mathf.Approximately(p.position01.z, 0.7f)), "附生水草沒有跟著宿主的位置");
            var probe = new AquariumSceneDescription { seed = scene.seed };
            var item = new AquariumSceneDescription.HardscapeItem { id = 1, catalogId = "hardscape.seiryu_stone" };
            Require(DraftConverter.SizeScaleFor(probe, item, context.Catalog, 5f) <= 2f && DraftConverter.SizeScaleFor(probe, item, context.Catalog, 5f) > 1f &&
                    Mathf.Approximately(DraftConverter.SizeScaleFor(probe, item, context.Catalog, 0.001f), 0.5f), "sizeScale 沒有夾在 0.5～2（並放得進缸內）");
            return "手動圖層（前、中）、物種、數量、位置、尺寸、朝向、燈光水色與底床的覆寫都生效，sizeScale 夾在 0.5～2";
        }

        private static string ValidateErrors(string json, SceneValidationContext context)
        {
            var draft = SceneDraft.FromJson(json);
            draft.items.First(i => i.draftId == "u1").review.status = SceneDraft.ReviewStatus.Pending;
            Require(DraftConverter.ConvertAndValidate(draft, context, out var report) == null && report.Has(DraftConverter.Unresolved, "items[4]（u1）"),
                $"未處理的 unknown 應回報錯誤：\n{report}");
            draft = SceneDraft.FromJson(json);
            draft.items.First(i => i.draftId == "f1").review.catalogId = "plant.rotala";
            Require(DraftConverter.ConvertAndValidate(draft, context, out report) == null && report.Has(SceneValidationReport.UnknownCatalogId, "items[0]（f1）"),
                $"種類不符的替代品應回報錯誤：\n{report}");
            // 附生水草沒有宿主時附著在最近的造景物；完全沒有造景物時略過並警告。
            draft = SceneDraft.FromJson(json);
            draft.items.First(i => i.draftId == "p1").attachedTo = null;
            var scene = DraftConverter.ConvertAndValidate(draft, context, out report);
            Require(scene != null && scene.plants.Any(p => p.hostId == 1) && report.Has(DraftConverter.HostMissing), "沒有指定宿主的附生水草應附著在最近的造景物");
            draft.items.First(i => i.draftId == "h1").review.status = SceneDraft.ReviewStatus.Ignored;
            scene = DraftConverter.ConvertAndValidate(draft, context, out report);
            Require(scene != null && scene.plants.All(p => !p.hostId.HasValue) && report.Has(DraftConverter.HostMissing), "沒有造景物時附生水草應略過並警告");
            return "未處理的 unknown 與種類不符的替代品回報錯誤並指出草稿項目，沒有宿主的附生水草附著在最近的造景物或略過";
        }

        private static bool Near(Vector3 a, Vector3 b) => (a - b).magnitude < 1e-5f;

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-166] " + message);
        }
    }
}

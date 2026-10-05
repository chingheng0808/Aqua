using System;
using System.Collections.Generic;
using System.IO;
using Aquarium.Reconstruction;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Reconstruction
{
    /// <summary>
    /// 場景描述的驗證（AQ-156），不更動場景與資產：
    /// ① 完整範例零錯誤零警告，附生通用項目列為「替代」；② 每個非法範例都產生預期的代碼與欄位路徑，且不可套用；
    /// ③ 警告與資訊範例可以套用；④ 讀寫往返逐位元相同；⑤ 升級鏈（以測試用的假 v0）可執行，缺少步驟時回報錯誤。
    /// </summary>
    public static class ValidateSceneDescription
    {
        private readonly struct Expectation
        {
            public readonly string File;
            public readonly string Code;
            public readonly string Path;
            public readonly bool CanApply;

            public Expectation(string file, string code, string path, bool canApply)
            {
                File = file;
                Code = code;
                Path = path;
                CanApply = canApply;
            }
        }

        private static readonly Expectation[] Expectations =
        {
            new Expectation("invalid-unknown-catalog", SceneValidationReport.UnknownCatalogId, "plants[0].catalogId", false),
            new Expectation("invalid-wrong-kind", SceneValidationReport.WrongKind, "fish[0].catalogId", false),
            new Expectation("invalid-duplicate-id", SceneValidationReport.DuplicateId, "hardscape[1].id", false),
            new Expectation("invalid-host", SceneValidationReport.InvalidHost, "plants[16].hostId", false),
            new Expectation("invalid-host-required", SceneValidationReport.HostRequired, "plants[16].hostId", false),
            new Expectation("invalid-too-large", SceneValidationReport.ObjectLargerThanTank, "hardscape[0]", false),
            new Expectation("invalid-missing-field", SceneValidationReport.MissingField, "lighting", false),
            new Expectation("invalid-wrong-type", SceneValidationReport.WrongType, "fish[0].count", false),
            new Expectation("invalid-units", SceneValidationReport.ImplausibleUnit, "tank.innerSizeM.x", false),
            new Expectation("invalid-version", SceneValidationReport.UnsupportedVersion, "schemaVersion", false),
            new Expectation("invalid-out-of-range", SceneValidationReport.OutOfRange, "tank.waterLevel01", false),
            new Expectation("invalid-coordinate-system", SceneValidationReport.InvalidCoordinateSystem, "coordinateSystem", false),
            new Expectation("invalid-initial-state", SceneValidationReport.UnsupportedInitialState, "simulation.initialState", false),
            new Expectation("invalid-parse", SceneValidationReport.ParseError, "", false),
            new Expectation("warning-stocking", SceneValidationReport.FishCountLimit, "fish[0].count", true),
            new Expectation("warning-stocking", SceneValidationReport.Stocking, "fish[0]", true),
            new Expectation("warning-out-of-bounds", SceneValidationReport.OutOfBounds, "hardscape[1].position01", true),
            new Expectation("warning-clamped", SceneValidationReport.SizeScaleClamped, "hardscape[2].sizeScale", true),
            new Expectation("warning-clamped", SceneValidationReport.LightClamped, "lighting.colorTempK", true),
            new Expectation("info-extras", SceneValidationReport.UnknownField, "notes", true),
            new Expectation("info-extras", SceneValidationReport.GeneratedAssetIgnored, "hardscape[0].generatedAssetId", true),
        };

        /// <summary>測試用的假 v0：缸體尺寸叫 sizeM，v1 改名為 innerSizeM。</summary>
        private sealed class FakeV0Step : ISceneUpgradeStep
        {
            public int FromVersion => 0;

            public void Apply(JsonNode root)
            {
                var tank = root["tank"];
                var size = tank["sizeM"];
                tank.Remove("sizeM");
                tank.Set("innerSizeM", size);
            }
        }

        [MenuItem("Aquarium/Validation/Validate Scene Description")]
        public static void Run()
        {
            try
            {
                var context = SceneDescriptionContext.Load();
                Require(context.Catalog != null && context.Shop != null && context.Water != null, "找不到辨識目錄、商店目錄或水質參數，請先執行 Build Content");
                var complete = ValidateComplete(context);
                var cases = ValidateCases(context, out var sample);
                var roundTrip = ValidateRoundTrip(context);
                var upgrade = ValidateUpgrade(context);
                Debug.Log($"[AQ-156] 場景描述驗證通過：{complete}；{cases}；{roundTrip}；{upgrade}\n報告範例（invalid-host）：\n{sample}");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
        }

        private static string Read(string name) => File.ReadAllText($"{SceneDescriptionContext.ExamplesFolder}/{name}.json");

        private static string ValidateComplete(SceneValidationContext context)
        {
            var report = SceneDescriptionValidator.ValidateJson(Read("example-complete"), context, out var scene);
            Require(scene != null && report.ErrorCount == 0 && report.WarningCount == 0, $"完整範例應該零錯誤零警告：\n{report}");
            Require(report.Has(SceneValidationReport.Substituted, "plants[18].catalogId"), "附生通用項目沒有列為「替代」");
            Require(scene.fish.Count == 2 && scene.hardscape.Count == 3 && scene.plants.Count == 19 && scene.plants[16].hostId == 1 &&
                    scene.plants[0].hostId == null && Mathf.Approximately(scene.substrate.backDepthM, 0.08f), "完整範例的內容讀取不正確");
            return $"完整範例零錯誤零警告（魚 {scene.fish.Count} 群、造景 {scene.hardscape.Count}、水草 {scene.plants.Count}，資訊 {report.InfoCount} 則）";
        }

        private static string ValidateCases(SceneValidationContext context, out string sample)
        {
            sample = string.Empty;
            var files = new HashSet<string>();
            foreach (var expectation in Expectations)
            {
                files.Add(expectation.File);
                var report = SceneDescriptionValidator.ValidateJson(Read(expectation.File), context, out _);
                Require(report.Has(expectation.Code, expectation.Path),
                    $"{expectation.File}：應有 {expectation.Code} @ {expectation.Path}，實際：\n{report}");
                Require(report.CanApply == expectation.CanApply,
                    $"{expectation.File}：{(expectation.CanApply ? "應可套用" : "不應可套用")}，實際：\n{report}");
                if (!expectation.CanApply)
                    Require(report.ErrorCount == 1, $"{expectation.File}：應該只有一個錯誤（範例只改一處），實際：\n{report}");
                if (expectation.File == "invalid-host") sample = report.ToString();
            }
            // 格式錯誤的訊息要指出行號。
            var parse = SceneDescriptionValidator.ValidateJson(Read("invalid-parse"), context, out _);
            Require(parse.Issues[0].Message.Contains("第 4 行"), $"格式錯誤的訊息沒有正確的行號：{parse.Issues[0].Message}");
            return $"{files.Count} 個錯誤、警告與資訊範例都產生預期的代碼與欄位路徑";
        }

        private static string ValidateRoundTrip(SceneValidationContext context)
        {
            var report = new SceneValidationReport();
            var scene = SceneDescriptionJson.Read(Read("example-complete"), report);
            var first = SceneDescriptionJson.Write(scene);
            var again = SceneDescriptionJson.Read(first, new SceneValidationReport());
            var second = SceneDescriptionJson.Write(again);
            Require(first == second, "讀寫往返後內容不同");
            // 系統語系不影響數字格式。
            var culture = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Require(SceneDescriptionJson.Write(scene) == first, "數字格式受系統語系影響");
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = culture;
            }
            // seed 決定的亂數與變體選擇是確定性的。
            var a = scene.CreateRandom(7).Next();
            var b = scene.CreateRandom(7).Next();
            Require(a == b && scene.HardscapeVariantIndex(scene.hardscape[0], 3) == again.HardscapeVariantIndex(again.hardscape[0], 3), "seed 的亂數不是確定性的");
            var empty = new AquariumSceneDescription();
            var emptyJson = SceneDescriptionJson.Write(empty);
            Require(emptyJson.Contains("\"fish\": []") && SceneDescriptionJson.Write(SceneDescriptionJson.Read(emptyJson, new SceneValidationReport())) == emptyJson,
                "空的清單寫出或往返不正確");
            return $"讀寫往返逐位元相同（{first.Length} 字元，不受系統語系影響）";
        }

        private static string ValidateUpgrade(SceneValidationContext context)
        {
            // 以 v1 範例改寫出假的 v0：版本 0、缸體尺寸叫 sizeM。
            var v0 = SceneDescriptionJson.Write(SceneDescriptionJson.Read(Read("example-complete"), new SceneValidationReport()))
                .Replace("\"schemaVersion\": 1", "\"schemaVersion\": 0").Replace("\"innerSizeM\"", "\"sizeM\"");

            var withoutStep = new SceneValidationReport();
            Require(SceneDescriptionJson.Read(v0, withoutStep) == null && withoutStep.Has(SceneValidationReport.UnsupportedVersion, "schemaVersion"),
                "沒有升級步驟時應回報 UNSUPPORTED_VERSION");
            var upgraded = new SceneValidationReport();
            var scene = SceneDescriptionJson.Read(v0, upgraded, new ISceneUpgradeStep[] { new FakeV0Step() });
            Require(scene != null && upgraded.Has(SceneValidationReport.Upgraded) && upgraded.ErrorCount == 0, $"升級失敗：\n{upgraded}");
            var expected = SceneDescriptionJson.Write(SceneDescriptionJson.Read(Read("example-complete"), new SceneValidationReport()));
            Require(SceneDescriptionJson.Write(scene) == expected, "升級後的內容與 v1 範例不同");
            SceneDescriptionValidator.Validate(scene, context, upgraded);
            Require(upgraded.CanApply, $"升級後驗證失敗：\n{upgraded}");
            return "升級鏈（假 v0 → v1）結果與 v1 範例相同，缺少步驟時回報錯誤";
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-156] " + message);
        }
    }
}

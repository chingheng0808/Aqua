using System.Collections.Generic;
using System.Text;

namespace Aquarium.Reconstruction
{
    /// <summary>驗證等級（AQ-156）：錯誤不可套用；警告可以套用但套用前列出；資訊僅顯示。</summary>
    public enum SceneIssueSeverity
    {
        Info,
        Warning,
        Error,
    }

    /// <summary>一則驗證訊息：代碼固定（測試與介面依此判斷），路徑例如 hardscape[1].hostId。</summary>
    public readonly struct SceneIssue
    {
        public readonly SceneIssueSeverity Severity;
        public readonly string Code;
        public readonly string Path;
        public readonly string Message;

        public SceneIssue(SceneIssueSeverity severity, string code, string path, string message)
        {
            Severity = severity;
            Code = code;
            Path = path ?? string.Empty;
            Message = message;
        }

        public override string ToString()
        {
            var level = Severity == SceneIssueSeverity.Error ? "錯誤" : Severity == SceneIssueSeverity.Warning ? "警告" : "資訊";
            return string.IsNullOrEmpty(Path) ? $"[{level}] {Code}：{Message}" : $"[{level}] {Code} @ {Path}：{Message}";
        }
    }

    /// <summary>場景描述的驗證報告（AQ-156）。</summary>
    public sealed class SceneValidationReport
    {
        // 錯誤代碼（不可套用）
        public const string ParseError = "PARSE_ERROR";
        public const string MissingField = "MISSING_FIELD";
        public const string WrongType = "WRONG_TYPE";
        public const string UnsupportedVersion = "UNSUPPORTED_VERSION";
        public const string OutOfRange = "OUT_OF_RANGE";
        public const string ImplausibleUnit = "IMPLAUSIBLE_UNIT";
        public const string TankSizeUnsupported = "TANK_SIZE_UNSUPPORTED";
        public const string UnknownCatalogId = "UNKNOWN_CATALOG_ID";
        public const string WrongKind = "WRONG_KIND";
        public const string DuplicateId = "DUPLICATE_ID";
        public const string InvalidHost = "INVALID_HOST";
        public const string HostRequired = "HOST_REQUIRED";
        public const string ObjectLargerThanTank = "OBJECT_LARGER_THAN_TANK";
        public const string InvalidCoordinateSystem = "INVALID_COORDINATE_SYSTEM";
        public const string UnsupportedInitialState = "UNSUPPORTED_INITIAL_STATE";
        // 警告代碼（可以套用）
        public const string Stocking = "STOCKING";
        public const string FishCountLimit = "FISH_COUNT_LIMIT";
        public const string OutOfBounds = "OUT_OF_BOUNDS";
        public const string SizeScaleClamped = "SIZE_SCALE_CLAMPED";
        public const string LightClamped = "LIGHT_CLAMPED";
        public const string VariantWrapped = "VARIANT_WRAPPED";
        // 資訊代碼
        public const string Substituted = "SUBSTITUTED";
        public const string UnknownField = "UNKNOWN_FIELD";
        public const string Upgraded = "UPGRADED";
        public const string GeneratedAssetIgnored = "GENERATED_ASSET_IGNORED";

        private readonly List<SceneIssue> issues = new List<SceneIssue>();

        public IReadOnlyList<SceneIssue> Issues => issues;
        public int ErrorCount { get; private set; }
        public int WarningCount { get; private set; }
        public int InfoCount { get; private set; }
        /// <summary>沒有錯誤才可以套用。</summary>
        public bool CanApply => ErrorCount == 0;

        public void Error(string code, string path, string message) => Add(new SceneIssue(SceneIssueSeverity.Error, code, path, message));
        public void Warning(string code, string path, string message) => Add(new SceneIssue(SceneIssueSeverity.Warning, code, path, message));
        public void Info(string code, string path, string message) => Add(new SceneIssue(SceneIssueSeverity.Info, code, path, message));

        public void Add(SceneIssue issue)
        {
            issues.Add(issue);
            if (issue.Severity == SceneIssueSeverity.Error) ErrorCount++;
            else if (issue.Severity == SceneIssueSeverity.Warning) WarningCount++;
            else InfoCount++;
        }

        public bool Has(string code, string path = null)
        {
            foreach (var issue in issues)
                if (issue.Code == code && (path == null || issue.Path == path)) return true;
            return false;
        }

        public override string ToString()
        {
            var text = new StringBuilder($"錯誤 {ErrorCount}、警告 {WarningCount}、資訊 {InfoCount}");
            // 依等級排列：錯誤在前。
            for (var level = SceneIssueSeverity.Error; level >= SceneIssueSeverity.Info; level--)
                foreach (var issue in issues)
                    if (issue.Severity == level) text.Append('\n').Append(issue);
            return text.ToString();
        }
    }
}

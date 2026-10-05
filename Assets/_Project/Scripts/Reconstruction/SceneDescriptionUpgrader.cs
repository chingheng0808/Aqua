using System.Collections.Generic;

namespace Aquarium.Reconstruction
{
    /// <summary>一個版本的升級步驟：把 FromVersion 的 JSON 樹原地改成 FromVersion + 1 的格式。</summary>
    public interface ISceneUpgradeStep
    {
        int FromVersion { get; }
        void Apply(JsonNode root);
    }

    /// <summary>
    /// 場景描述的版本升級器（AQ-156）：依 schemaVersion 逐版套用升級步驟，直到 <see cref="AquariumSceneDescription.CurrentSchemaVersion"/>。
    /// 在 JSON 樹上升級（而不是在型別化的資料上），舊版的欄位改名或搬移都不需要保留舊的 C# 型別。
    /// 目前只有 v1，沒有升級步驟；之後改格式時在 <see cref="Steps"/> 加一步並提高 CurrentSchemaVersion。
    /// </summary>
    public static class SceneDescriptionUpgrader
    {
        public static readonly IReadOnlyList<ISceneUpgradeStep> Steps = new ISceneUpgradeStep[0];

        /// <summary>升級到目前版本；缺少某一步時回報錯誤並回傳 false。</summary>
        public static bool Upgrade(JsonNode root, int fromVersion, IReadOnlyList<ISceneUpgradeStep> steps, SceneValidationReport report)
        {
            steps ??= Steps;
            for (var version = fromVersion; version < AquariumSceneDescription.CurrentSchemaVersion; version++)
            {
                ISceneUpgradeStep step = null;
                foreach (var candidate in steps)
                    if (candidate.FromVersion == version) step = candidate;
                if (step == null)
                {
                    report.Error(SceneValidationReport.UnsupportedVersion, "schemaVersion", $"沒有從 v{version} 升級到 v{version + 1} 的方法");
                    return false;
                }
                step.Apply(root);
                root.Set("schemaVersion", JsonNode.From(version + 1));
            }
            report.Info(SceneValidationReport.Upgraded, "schemaVersion", $"已從 v{fromVersion} 升級到 v{AquariumSceneDescription.CurrentSchemaVersion}");
            return true;
        }
    }
}

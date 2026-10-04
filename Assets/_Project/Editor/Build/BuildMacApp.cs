using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aquarium.Rendering;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Aquarium.Editor.Build
{
    /// <summary>
    /// macOS 建置（AQ-141）：選單 Aquarium/Build/Build macOS App 把 AquariumGame 建置成 Builds/macOS/&lt;產品名稱&gt;.app。
    ///
    /// 場景清單直接傳給 BuildPipeline，不修改 EditorBuildSettings；產品名稱、公司名稱、bundle ID 與架構沿用 PlayerSettings 與 Build Profile，
    /// 這裡不修改。建置前檢查場景存在、沒有編譯錯誤，以及水中光學 Renderer Feature 的 shader 都有引用
    /// （執行期以 Shader.Find 備援的 shader 若沒有被引用，會在建置時被剝除）。
    /// 建置時 URP 會改寫 Assets/SourceFiles/Settings 下的設定資產（shader 預篩選旗標等由建置重新計算的資料），建置後還原成建置前的內容。
    /// </summary>
    public static class BuildMacApp
    {
        public const string ScenePath = "Assets/_Project/Scenes/AquariumGame.unity";
        public const string OutputFolder = "Builds/macOS";
        /// <summary>URP 設定資產的資料夾：建置時 URP 會寫入 shader 預篩選旗標、全域設定清單與預設 Volume 的元件預設值，建置後還原。</summary>
        public const string RenderSettingsFolder = "Assets/SourceFiles/Settings";

        public static string OutputPath => Path.Combine(OutputFolder, PlayerSettings.productName + ".app");

        [MenuItem("Aquarium/Build/Build macOS App")]
        public static void BuildFromMenu() => Build();

        [MenuItem("Aquarium/Build/Build macOS App", true)]
        private static bool CanBuild() => !EditorApplication.isPlayingOrWillChangePlaymode;

        /// <summary>建置；回傳是否成功（驗證與命令列也可直接呼叫）。</summary>
        public static bool Build()
        {
            var problems = Preflight();
            if (problems.Count > 0)
            {
                Debug.LogError("[AQ-141] 建置前檢查沒有通過，未建置：\n" + string.Join("\n", problems));
                return false;
            }
            AssetDatabase.SaveAssets();
            var snapshot = Snapshot(RenderSettingsFolder);
            Directory.CreateDirectory(OutputFolder);
            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = OutputPath,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            var restored = Restore(snapshot);
            if (restored > 0) Debug.Log($"[AQ-141] 已還原建置時被 URP 寫入的 {restored} 個設定資產（{RenderSettingsFolder}），不產生 git diff。");
            var summary = report.summary;
            if (summary.result != BuildResult.Succeeded)
            {
                var messages = report.steps.SelectMany(step => step.messages)
                    .Where(m => m.type == LogType.Error || m.type == LogType.Exception)
                    .Select(m => "  " + m.content).Take(20);
                Debug.LogError($"[AQ-141] 建置失敗（{summary.result}）：錯誤 {summary.totalErrors}、警告 {summary.totalWarnings}\n" + string.Join("\n", messages));
                return false;
            }
            var largest = report.packedAssets.SelectMany(p => p.contents)
                .GroupBy(c => c.sourceAssetPath)
                .Select(g => (path: g.Key, size: g.Aggregate(0UL, (sum, c) => sum + c.packedSize)))
                .OrderByDescending(x => x.size).Take(5)
                .Select(x => $"  {x.size / 1048576.0:F1} MB　{(string.IsNullOrEmpty(x.path) ? "（內建資源）" : x.path)}");
            Debug.Log($"[AQ-141] 建置成功：{Path.GetFullPath(OutputPath)}\n" +
                      $"大小 {DirectorySize(OutputPath) / 1048576.0:F0} MB、耗時 {summary.totalTime.TotalSeconds:F0} 秒、警告 {summary.totalWarnings}；" +
                      $"產品名稱「{PlayerSettings.productName}」、公司「{PlayerSettings.companyName}」、版本 {PlayerSettings.bundleVersion}\n" +
                      "最大的資產：\n" + string.Join("\n", largest));
            return true;
        }

        /// <summary>建置前檢查；回傳問題清單（空清單代表可以建置）。</summary>
        public static List<string> Preflight()
        {
            var problems = new List<string>();
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
                problems.Add($"找不到場景 {ScenePath}，請先執行 Aquarium/Setup/Build Game Scene");
            if (EditorUtility.scriptCompilationFailed)
                problems.Add("有編譯錯誤");
            var features = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:UniversalRendererData"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.StartsWith("Assets/")) continue;
                var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                if (renderer == null) continue;
                foreach (var feature in renderer.rendererFeatures)
                {
                    if (feature is not UnderwaterAbsorptionFeature) continue;
                    features++;
                    var serialized = new SerializedObject(feature);
                    foreach (var field in new[] { "shader", "volumetricShader", "causticsBakeShader" })
                    {
                        var property = serialized.FindProperty(field);
                        if (property != null && property.objectReferenceValue == null)
                            problems.Add($"{path} 的水中光學 Renderer Feature 沒有引用 {field}（建置時會被剝除），請執行 Aquarium/Setup/Configure URP");
                    }
                }
            }
            if (features == 0) problems.Add("找不到水中光學 Renderer Feature，請執行 Aquarium/Setup/Configure URP");
            // 景深在執行期才加進 Volume（AQ-143）：剝除未使用的後製會把景深 shader 移除。
            if (UnityEngine.Rendering.GraphicsSettings.TryGetRenderPipelineSettings<URPShaderStrippingSetting>(out var stripping) &&
                stripping.stripUnusedPostProcessingVariants)
                problems.Add("URP 的「剝除未使用的後製」開著，建置版會失去景深，請執行 Aquarium/Setup/Configure URP");
            return problems;
        }

        /// <summary>記下資料夾中所有 .asset 的內容。</summary>
        private static Dictionary<string, byte[]> Snapshot(string folder)
        {
            var files = new Dictionary<string, byte[]>();
            if (!Directory.Exists(folder)) return files;
            foreach (var file in Directory.GetFiles(folder, "*.asset", SearchOption.AllDirectories))
                files[file.Replace('\\', '/')] = File.ReadAllBytes(file);
            return files;
        }

        /// <summary>把內容有變的檔案寫回並重新匯入；回傳還原的檔案數。</summary>
        private static int Restore(Dictionary<string, byte[]> snapshot)
        {
            AssetDatabase.SaveAssets();
            var restored = 0;
            foreach (var pair in snapshot)
            {
                if (File.Exists(pair.Key) && File.ReadAllBytes(pair.Key).AsSpan().SequenceEqual(pair.Value)) continue;
                File.WriteAllBytes(pair.Key, pair.Value);
                AssetDatabase.ImportAsset(pair.Key, ImportAssetOptions.ForceUpdate);
                restored++;
            }
            return restored;
        }

        private static long DirectorySize(string path)
        {
            if (!Directory.Exists(path)) return 0;
            return new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
    }
}

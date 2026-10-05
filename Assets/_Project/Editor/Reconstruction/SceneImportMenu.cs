using System.IO;
using Aquarium.Reconstruction;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Reconstruction
{
    /// <summary>
    /// 照片重建的匯入選單（AQ-159）：Play 中選擇場景描述 JSON，依序驗證、列出報告、預覽摘要、確認後套用；
    /// 「Restore Before Import」以最近的還原點回到套用前的魚缸。
    /// </summary>
    public static class SceneImportMenu
    {
        private const string ImportPath = "Aquarium/Recognition/Import Scene Description...";
        private const string RestorePath = "Aquarium/Recognition/Restore Before Import";

        [MenuItem(ImportPath)]
        private static void Import()
        {
            var save = Object.FindFirstObjectByType<GameSave>();
            if (save == null)
            {
                EditorUtility.DisplayDialog("匯入場景描述", "場景中沒有 GameSave；請在 AquariumGame 的 Play 中執行。", "確定");
                return;
            }
            var path = EditorUtility.OpenFilePanel("選擇場景描述", Path.GetFullPath(SceneDescriptionContext.ExamplesFolder), "json");
            if (string.IsNullOrEmpty(path)) return;

            var report = SceneImporter.Validate(File.ReadAllText(path), SceneImporter.ContextFor(save), out var description);
            Debug.Log($"[AQ-159] 驗證 {Path.GetFileName(path)}：\n{report}");
            if (!report.CanApply)
            {
                EditorUtility.DisplayDialog("無法套用", $"{Path.GetFileName(path)} 有 {report.ErrorCount} 個錯誤，目前的魚缸不變。\n\n{Truncate(report.ToString())}", "確定");
                return;
            }
            var preview = SceneImporter.BuildPreview(description, save, report);
            if (!EditorUtility.DisplayDialog("套用場景描述",
                    $"將取代目前魚缸的內容（可以用「Restore Before Import」還原）：\n\n{Truncate(preview.Summary())}", "套用", "取消"))
                return;
            if (SceneImporter.Apply(preview, save, out var restore, out var error))
                Debug.Log($"[AQ-159] 已套用 {Path.GetFileName(path)}：{preview.Summary()}\n還原點：{restore.FilePath}");
            else
                Debug.LogError($"[AQ-159] {error}");
        }

        [MenuItem(RestorePath)]
        private static void RestoreLatest()
        {
            var save = Object.FindFirstObjectByType<GameSave>();
            var restore = save != null ? SceneImporter.LatestRestorePoint(save) : null;
            if (restore == null)
            {
                EditorUtility.DisplayDialog("還原", "沒有找到還原點。", "確定");
                return;
            }
            if (!EditorUtility.DisplayDialog("還原", $"回到 {restore.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss} 匯入前的魚缸？", "還原", "取消")) return;
            SceneImporter.Restore(restore, save);
            Debug.Log($"[AQ-159] 已還原到匯入前：{restore.FilePath}");
        }

        [MenuItem(ImportPath, true)]
        [MenuItem(RestorePath, true)]
        private static bool CanRun() => EditorApplication.isPlaying;

        private static string Truncate(string text) => text.Length > 1500 ? text.Substring(0, 1500) + "\n…（完整內容見 Console）" : text;
    }
}

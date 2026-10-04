using System.IO;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor
{
    /// <summary>遊戲存檔的選單（AQ-116、AQ-138）。</summary>
    public static class GameSaveMenu
    {
        /// <summary>刪除目前使用中的存檔槽的存檔（槽本身保留，下次 Play 從起始狀態開始）。</summary>
        [MenuItem("Aquarium/Game/Clear Saved Game")]
        private static void Clear()
        {
            var index = SaveSlots.LoadIndex();
            var info = index.Find(index.active);
            var path = GameSave.PathFor(index.active);
            var deleted = GameSave.Delete(index.active);
            if (info != null)
            {
                info.savedAt = string.Empty;
                info.money = info.fish = info.plants = 0;
                info.gameHours = 0.0;
                info.corrupt = false;
                SaveSlots.WriteIndex(index);
            }
            Debug.Log(deleted
                ? $"[AQ-138] 已刪除目前存檔槽「{info?.name}」的存檔，下次 Play 回到起始狀態：{path}"
                : $"[AQ-138] 目前存檔槽「{info?.name}」沒有存檔：{path}");
        }

        /// <summary>刪除所有存檔槽、索引與損壞備份；下次 Play 只有一個空的預設槽。</summary>
        [MenuItem("Aquarium/Game/Clear All Saved Games")]
        private static void ClearAll()
        {
            if (!EditorUtility.DisplayDialog("刪除所有存檔", $"刪除 {SaveSlots.Root} 下所有的存檔槽與索引？這個動作無法復原。", "全部刪除", "取消")) return;
            var count = 0;
            if (Directory.Exists(SaveSlots.Root))
                foreach (var file in Directory.GetFiles(SaveSlots.Root))
                {
                    if (!file.EndsWith(".json") && !file.EndsWith(".tmp")) continue;
                    File.Delete(file);
                    count++;
                }
            Debug.Log($"[AQ-138] 已刪除 {count} 個存檔檔案（含索引），下次 Play 只有一個空的預設槽：{SaveSlots.Root}");
        }

        // Play 中刪除會在停止時又被自動存檔寫回，所以只允許在編輯模式執行。
        [MenuItem("Aquarium/Game/Clear Saved Game", true)]
        [MenuItem("Aquarium/Game/Clear All Saved Games", true)]
        private static bool CanClear() => !EditorApplication.isPlayingOrWillChangePlaymode;
    }
}

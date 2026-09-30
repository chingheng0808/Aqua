using Aquarium.Shop;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor
{
    /// <summary>遊戲存檔的選單（AQ-116）。</summary>
    public static class GameSaveMenu
    {
        [MenuItem("Aquarium/Game/Clear Saved Game")]
        private static void Clear()
        {
            var path = GameSave.PathFor(GameSave.DefaultSlot);
            Debug.Log(GameSave.Delete()
                ? $"[AQ-116] 已刪除遊戲存檔，下次 Play 回到起始狀態：{path}"
                : $"[AQ-116] 沒有遊戲存檔：{path}");
        }

        // Play 中刪除會在停止時又被自動存檔寫回，所以只允許在編輯模式執行。
        [MenuItem("Aquarium/Game/Clear Saved Game", true)]
        private static bool CanClear() => !EditorApplication.isPlayingOrWillChangePlaymode;
    }
}

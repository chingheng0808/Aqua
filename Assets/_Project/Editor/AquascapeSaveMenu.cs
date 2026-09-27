using Aquarium.Aquascape;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor
{
    /// <summary>造景存檔的選單（AQ-72）。</summary>
    public static class AquascapeSaveMenu
    {
        [MenuItem("Aquarium/Aquascape/Clear Saved Layout")]
        public static void ClearSavedLayout()
        {
            if (EditorApplication.isPlaying)
            {
                // Play 中刪除後，停止時仍會把未寫入的變更寫回；請先停止 Play。
                Debug.LogWarning("[AQ-72] 請先停止 Play 再清除造景存檔。");
                return;
            }
            var path = AquascapeSave.PathFor(AquascapeSave.DefaultSlot);
            Debug.Log(AquascapeSave.Delete()
                ? $"[AQ-72] 已刪除造景存檔，下次 Play 回到示範造景：{path}"
                : $"[AQ-72] 沒有造景存檔：{path}");
        }
    }
}

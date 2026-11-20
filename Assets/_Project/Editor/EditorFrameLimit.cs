using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor
{
    /// <summary>
    /// 限制 Editor Play 模式的幀率，降低開發時主機發熱。
    ///
    /// 專案的 vSyncCount 為 0，沒有上限時 Play 會全速運算。
    /// 設定存在 EditorPrefs（只存在這台電腦），不寫入 ProjectSettings；只在 Editor 生效，不影響正式建置。
    /// </summary>
    [InitializeOnLoad]
    public static class EditorFrameLimit
    {
        private const string PrefKey = "Aquarium.EditorFrameLimit";
        private const int DefaultLimit = 30;

        /// <summary>targetFrameRate 的「不限制」值。</summary>
        private const int Unlimited = -1;

        private const string MenuRoot = "Aquarium/Dev/Frame Limit/";
        private const string Menu30 = MenuRoot + "30 fps";
        private const string Menu60 = MenuRoot + "60 fps";
        private const string MenuUnlimited = MenuRoot + "不限制";

        /// <summary>目前的上限；-1 為不限制。</summary>
        public static int Limit
        {
            get => EditorPrefs.GetInt(PrefKey, DefaultLimit);
            private set
            {
                EditorPrefs.SetInt(PrefKey, value);
                if (EditorApplication.isPlaying) Apply();
            }
        }

        static EditorFrameLimit()
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;

            // 進入 Play 時若有 domain reload，事件在重新載入前就發生過了，這裡補套一次。
            if (EditorApplication.isPlaying) Apply();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            switch (state)
            {
                case PlayModeStateChange.EnteredPlayMode:
                    Apply();
                    break;
                case PlayModeStateChange.ExitingPlayMode:
                    Application.targetFrameRate = Unlimited;
                    break;
            }
        }

        private static void Apply()
        {
            Application.targetFrameRate = Limit;
        }

        [MenuItem(Menu30, false, 0)] private static void Set30() => Limit = 30;
        [MenuItem(Menu60, false, 1)] private static void Set60() => Limit = 60;
        [MenuItem(MenuUnlimited, false, 2)] private static void SetUnlimited() => Limit = Unlimited;

        // 勾選狀態在 domain reload 後會重設，所以在 validate 時更新。
        [MenuItem(Menu30, true)] private static bool Validate30() => UpdateChecks();
        [MenuItem(Menu60, true)] private static bool Validate60() => UpdateChecks();
        [MenuItem(MenuUnlimited, true)] private static bool ValidateUnlimited() => UpdateChecks();

        private static bool UpdateChecks()
        {
            var limit = Limit;
            Menu.SetChecked(Menu30, limit == 30);
            Menu.SetChecked(Menu60, limit == 60);
            Menu.SetChecked(MenuUnlimited, limit <= 0);
            return true;
        }
    }
}

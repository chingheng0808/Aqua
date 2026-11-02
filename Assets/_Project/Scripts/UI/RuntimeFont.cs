using System;
using System.Collections.Generic;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace Aquarium.UI
{
    /// <summary>
    /// 執行期 UI 的繁體中文字型：以系統字型建立動態 FontAsset，不把字型檔複製進專案（AQ-66）。
    /// 造景模式與商店共用同一個 FontAsset。
    /// </summary>
    public static class RuntimeFont
    {
        public static readonly string[] DefaultFamilies = { "PingFang TC", "Heiti TC", "Noto Sans CJK TC", "Microsoft JhengHei", "Arial Unicode MS" };

        private static FontAsset cjkFont;
        private static bool noAvailableFont;
        private static readonly string[] PreferredStyles = { "Regular", "Medium", "Normal", "Book", "Light" };

        /// <summary>依序嘗試 families，套用第一個找得到的字型到 root；都找不到時沿用面板預設字型。</summary>
        public static void Apply(VisualElement root, string[] families = null)
        {
            if (root == null) return;
            if (cjkFont == null && !noAvailableFont)
            {
                FontEngine.InitializeFontEngine();
                var available = new HashSet<string>(FontEngine.GetSystemFontNames() ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
                var candidates = new List<string>(families ?? DefaultFamilies);
                if (families != null) candidates.AddRange(DefaultFamilies);
                var attempted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var family in candidates)
                {
                    if (string.IsNullOrEmpty(family) || !attempted.Add(family)) continue;
                    // Heiti TC 只有 Light／Medium；不存在的 Regular 會產生警告並錯過可用字型。
                    string style = null;
                    foreach (var preferred in PreferredStyles)
                    {
                        if (!available.Contains(family + " - " + preferred)) continue;
                        style = preferred;
                        break;
                    }
                    if (style == null) continue;
                    cjkFont = FontAsset.CreateFontAsset(family, style);
                    if (cjkFont != null) break;
                }
                noAvailableFont = cjkFont == null;
            }
            if (cjkFont != null) root.style.unityFontDefinition = FontDefinition.FromSDFFont(cjkFont);
        }
    }
}

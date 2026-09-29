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

        /// <summary>依序嘗試 families，套用第一個找得到的字型到 root；都找不到時沿用面板預設字型。</summary>
        public static void Apply(VisualElement root, string[] families = null)
        {
            if (root == null) return;
            if (cjkFont == null)
            {
                foreach (var family in families ?? DefaultFamilies)
                {
                    cjkFont = FontAsset.CreateFontAsset(family, "Regular");
                    if (cjkFont != null) break;
                }
            }
            if (cjkFont != null) root.style.unityFontDefinition = FontDefinition.FromSDFFont(cjkFont);
        }
    }
}

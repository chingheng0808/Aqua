using UnityEngine;

namespace Aquarium.Lighting
{
    /// <summary>
    /// 色溫換算（AQ-81）：黑體軌跡的色度以 Kim et al. 的三次近似（1667～25000 K）計算，各分段在邊界連續；
    /// 再經 XYZ 轉成 sRGB。Unity 的 Mathf.CorrelatedColorTemperatureToRGB 是分段擬合，約 6600 K 處不連續，
    /// 日夜週期連續改色溫時會看到跳色，所以不用它。
    /// </summary>
    public static class ColorTemperature
    {
        /// <summary>黑體軌跡的色度 x。</summary>
        public static float PlanckianX(float kelvin)
        {
            var t = Mathf.Clamp(kelvin, 1667f, 25000f);
            var t2 = t * t;
            var t3 = t2 * t;
            return t <= 4000f
                ? -0.2661239e9f / t3 - 0.2343589e6f / t2 + 0.8776956e3f / t + 0.179910f
                : -3.0258469e9f / t3 + 2.1070379e6f / t2 + 0.2226347e3f / t + 0.240390f;
        }

        /// <summary>黑體軌跡的色度 y。</summary>
        public static float PlanckianY(float kelvin)
        {
            var t = Mathf.Clamp(kelvin, 1667f, 25000f);
            var x = PlanckianX(t);
            var x2 = x * x;
            var x3 = x2 * x;
            if (t <= 2222f) return -1.1063814f * x3 - 1.34811020f * x2 + 2.18555832f * x - 0.20219683f;
            if (t <= 4000f) return -0.9549476f * x3 - 1.37418593f * x2 + 2.09137015f * x - 0.16748867f;
            return 3.0817580f * x3 - 5.87338670f * x2 + 3.75112997f * x - 0.37001483f;
        }

        /// <summary>色溫的顏色（sRGB 編碼，可直接給 Light.color），最亮的通道為 1。</summary>
        public static Color ToColor(float kelvin)
        {
            var x = PlanckianX(kelvin);
            var y = Mathf.Max(PlanckianY(kelvin), 1e-4f);
            var X = x / y;
            var Z = (1f - x - y) / y;
            // XYZ（Y = 1）→ 線性 sRGB（D65）。
            var r = Mathf.Max(0f, 3.2406f * X - 1.5372f - 0.4986f * Z);
            var g = Mathf.Max(0f, -0.9689f * X + 1.8758f + 0.0415f * Z);
            var b = Mathf.Max(0f, 0.0557f * X - 0.2040f + 1.0570f * Z);
            var max = Mathf.Max(r, Mathf.Max(g, b));
            if (max <= 1e-6f) return Color.white;
            return new Color(Mathf.LinearToGammaSpace(r / max), Mathf.LinearToGammaSpace(g / max), Mathf.LinearToGammaSpace(b / max), 1f);
        }
    }
}

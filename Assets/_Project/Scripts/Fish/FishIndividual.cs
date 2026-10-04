using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 一條魚的個體差異（AQ-146）：依物種的 <see cref="FishVariation"/> 與魚的種子抽出的常態分布值。
    /// 純運算、決定性：同一個種子永遠得到同一組值，所以不需要存檔（魚的種子已經在存檔裡）。
    /// 每個特徵用自己的雜湊亂數，以 Box–Muller 轉成標準常態，再截斷在 ±clampSigmas。
    /// </summary>
    public readonly struct FishIndividual
    {
        /// <summary>特徵的數量（驗證逐一檢查分布用）。</summary>
        public const int FeatureCount = 8;

        /// <summary>體長倍率（1 = 物種平均）。</summary>
        public readonly float Size;
        /// <summary>個性造成的速度倍率（不含體長）。</summary>
        public readonly float Speed;
        /// <summary>色相偏移（度）。</summary>
        public readonly float Hue;
        public readonly float Saturation;
        public readonly float Value;
        /// <summary>花紋色帶中心高度的偏移（身體高度單位）。</summary>
        public readonly float PatternShift;
        public readonly float PatternWidth;
        /// <summary>魚鰭長度倍率。</summary>
        public readonly float Fin;
        /// <summary>斑點排列的種子偏移（0 = 與物種相同）。</summary>
        public readonly uint SpotSeed;

        public static FishIndividual Neutral => new FishIndividual(1f, 1f, 0f, 1f, 1f, 0f, 1f, 1f, 0u);

        private FishIndividual(float size, float speed, float hue, float saturation, float value, float patternShift, float patternWidth, float fin, uint spotSeed)
        {
            Size = size;
            Speed = speed;
            Hue = hue;
            Saturation = saturation;
            Value = value;
            PatternShift = patternShift;
            PatternWidth = patternWidth;
            Fin = fin;
            SpotSeed = spotSeed;
        }

        /// <summary>依物種的差異設定與種子抽樣。</summary>
        public static FishIndividual Sample(in FishVariation variation, int seed)
        {
            var clamp = Mathf.Max(0.5f, variation.clampSigmas);
            float Z(int feature) => Mathf.Clamp(StandardNormal(seed, feature), -clamp, clamp);
            return new FishIndividual(
                Mathf.Max(0.3f, 1f + variation.size * Z(0)),
                Mathf.Max(0.3f, 1f + variation.speed * Z(1)),
                variation.hue * Z(2),
                Mathf.Max(0f, 1f + variation.saturation * Z(3)),
                Mathf.Max(0f, 1f + variation.value * Z(4)),
                variation.patternShift * Z(5),
                Mathf.Max(0.1f, 1f + variation.patternWidth * Z(6)),
                Mathf.Max(0.2f, 1f + variation.fin * Z(7)),
                variation.individualSpots ? FishSkin.HashU((uint)seed * 0x27d4eb2fu + 0x165667b1u) % 65521u + 1u : 0u);
        }

        /// <summary>
        /// 第 feature 個特徵的標準常態值（未截斷）：兩個雜湊均勻亂數經 Box–Muller 轉換。
        /// 不同特徵用不同的雜湊鍵，彼此獨立。
        /// </summary>
        public static float StandardNormal(int seed, int feature)
        {
            unchecked
            {
                var key = FishSkin.HashU((uint)seed ^ FishSkin.HashU((uint)feature * 0x9E3779B1u + 0x85EBCA77u));
                var u1 = ((FishSkin.HashU(key) >> 8) + 0.5f) * (1f / 16777216f);
                var u2 = ((FishSkin.HashU(key + 0x632BE5ABu) >> 8) + 0.5f) * (1f / 16777216f);
                return Mathf.Sqrt(-2f * Mathf.Log(u1)) * Mathf.Cos(2f * Mathf.PI * u2);
            }
        }

        /// <summary>截斷後的第 feature 個特徵（標準化的 z 值），驗證檢查分布用。</summary>
        public float Feature(int feature, in FishVariation variation) => feature switch
        {
            0 => Normalize(Size - 1f, variation.size),
            1 => Normalize(Speed - 1f, variation.speed),
            2 => Normalize(Hue, variation.hue),
            3 => Normalize(Saturation - 1f, variation.saturation),
            4 => Normalize(Value - 1f, variation.value),
            5 => Normalize(PatternShift, variation.patternShift),
            6 => Normalize(PatternWidth - 1f, variation.patternWidth),
            _ => Normalize(Fin - 1f, variation.fin),
        };

        private static float Normalize(float deviation, float sigma) => sigma > 1e-6f ? deviation / sigma : 0f;

        /// <summary>shader 的 _Individual：(色相弧度, 飽和度倍率, 明度倍率, 花紋位移)。</summary>
        public Vector4 ShaderColor => new Vector4(Hue * Mathf.Deg2Rad, Saturation, Value, PatternShift);

        /// <summary>shader 的 _Individual2：(花紋寬度倍率, 魚鰭延伸量, 體長倍率, 斑點種子偏移)。</summary>
        public Vector4 ShaderShape => new Vector4(PatternWidth, Fin - 1f, Size, SpotSeed);
    }
}

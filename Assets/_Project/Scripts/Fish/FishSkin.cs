using Unity.Mathematics;

namespace Aquarium.Fish
{
    /// <summary>
    /// 魚皮公式的 C# 版本（AQ-90），與 Shaders/FishSkin.hlsl 逐行對應，供驗證比對與之後的 CPU 查詢使用。
    /// 修改其中一邊時，另一邊要一起改；Validate Fish Skin 會以 compute shader 比對兩者。
    /// </summary>
    public static class FishSkin
    {
        /// <summary>虹彩細胞的鳥嘌呤晶體（n ≈ 1.83）相對細胞質（n ≈ 1.33）的折射率。</summary>
        public const float FilmRelativeIndex = 1.376f;

        /// <summary>雙光束薄膜干涉的 RGB 反射色（R 650、G 532、B 450 nm），0～1。</summary>
        public static float3 ThinFilm(float cosTheta, float thicknessNm)
        {
            var c = math.saturate(cosTheta);
            var sinT2 = (1f - c * c) / (FilmRelativeIndex * FilmRelativeIndex);
            var cosT = math.sqrt(math.saturate(1f - sinT2));
            var path = 2f * FilmRelativeIndex * thicknessNm * cosT;
            var wavelength = new float3(650f, 532f, 450f);
            return 0.5f - 0.5f * math.cos(2f * math.PI * path / wavelength);
        }

        /// <summary>身體座標：x = along（0 尾 ～ 1 頭），y = 高度（體長 15% 為 1），z = 體長（公尺）。</summary>
        public static float3 BodyCoords(float3 positionOS, float headZ, float tailZ)
        {
            var bodyLength = math.max(headZ - tailZ, 1e-4f);
            return new float3(math.saturate((positionOS.z - tailZ) / bodyLength), positionOS.y / (0.15f * bodyLength), bodyLength);
        }

        /// <summary>程序化帶狀遮罩：band = (帶中心高度, 帶寬, 頭端起點 along, 尾端終點 along)。</summary>
        public static float IridescenceBand(float3 body, float4 band)
        {
            var vertical = 1f - math.smoothstep(band.y * 0.5f, band.y * 0.5f + 0.15f, math.abs(body.y - band.x));
            var head = 1f - math.smoothstep(band.z - 0.05f, band.z + 0.02f, body.x);
            var tail = math.smoothstep(band.w - 0.02f, band.w + 0.08f, body.x);
            return vertical * head * tail;
        }

        /// <summary>膜厚：沿身體在範圍內漸變，隨高度略為起伏。</summary>
        public static float FilmThickness(float3 body, float2 range)
        {
            var t = math.saturate(body.x * 0.8f + 0.1f + 0.08f * math.sin(body.y * 3.1f + body.x * 7.3f));
            return math.lerp(range.x, range.y, t);
        }

        /// <summary>鱗片邊緣的高斯環對 (z, y) 的斜率（以一片鱗片為單位，無因次，最大約 0.6）。</summary>
        public static float2 ScaleSlope(float3 positionOS, float bodyLength, float scaleSize)
        {
            var size = math.max(scaleSize * bodyLength, 1e-5f);
            var p = new float2(positionOS.z, positionOS.y) / size;
            var row = math.floor(p.y);
            p.x += 0.5f * math.fmod(math.abs(row), 2f);
            var d = math.frac(p) - new float2(0.5f, 0.5f);
            var dist = math.length(d);
            var r = dist / 0.45f;
            var x = r - 0.85f;
            var f = math.exp(-x * x / 0.02f);
            var dfdr = f * (-2f * x / 0.02f);
            return dist > 1e-5f ? d / dist * dfdr * 0.1f : float2.zero;
        }
    }
}

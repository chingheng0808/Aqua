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

        /// <summary>花紋色帶遮罩（AQ-95）：band = (帶中心高度, 帶寬, 頭端 along, 尾端 along)，softness 為邊緣柔和寬度（高度單位）。</summary>
        public static float PatternBand(float3 body, float4 band, float softness)
        {
            var s = math.max(softness, 1e-3f);
            var vertical = 1f - math.smoothstep(band.y * 0.5f, band.y * 0.5f + s, math.abs(body.y - band.x));
            var along = s * 0.15f;
            var head = 1f - math.smoothstep(band.z - along, band.z + along, body.x);
            var tail = math.smoothstep(band.w - along, band.w + along, body.x);
            return vertical * head * tail;
        }

        /// <summary>整數雜湊（lowbias32），與 HLSL 的 FishHashU 逐位元相同。</summary>
        public static uint HashU(uint x)
        {
            unchecked
            {
                x ^= x >> 16;
                x *= 0x7feb352du;
                x ^= x >> 15;
                x *= 0x846ca68bu;
                x ^= x >> 16;
                return x;
            }
        }

        public static float Hash01(int2 cell, uint seed)
        {
            unchecked
            {
                var h = HashU((uint)cell.x * 0x9E3779B1u ^ HashU((uint)cell.y + seed));
                return (h >> 8) * (1f / 16777216f);
            }
        }

        /// <summary>斑點遮罩（AQ-95）：spot = (格距／體長, 出現比例, 半徑／格距, 種子)，回傳 0～1。</summary>
        public static float SpotMask(float3 positionOS, float bodyLength, float4 spot)
        {
            var size = math.max(spot.x * bodyLength, 1e-5f);
            var p = new float2(positionOS.z, positionOS.y) / size;
            var cell = (int2)math.floor(p);
            var seed = (uint)spot.w;
            var mask = 0f;
            for (var y = -1; y <= 1; y++)
            for (var x = -1; x <= 1; x++)
            {
                var c = cell + new int2(x, y);
                var jitter = new float2(Hash01(c, seed), Hash01(c, seed + 101u));
                var present = Hash01(c, seed + 211u) < spot.y ? 1f : 0f;
                var radius = spot.z * math.lerp(0.7f, 1.15f, Hash01(c, seed + 307u));
                var d = math.length(p - ((float2)c + 0.2f + 0.6f * jitter));
                mask = math.max(mask, present * (1f - math.smoothstep(radius * 0.7f, radius, d)));
            }
            return mask;
        }

        /// <summary>健康（AQ-113）：0.9 以上為 0，越虛弱越接近 1。與 FishSkin.hlsl 的 FishHealthFade 相同。</summary>
        public static float HealthFade(float health) => 1f - math.smoothstep(0.1f, 0.9f, health);

        /// <summary>虛弱的魚體色：飽和度下降、偏向灰白。與 FishSkin.hlsl 的 FishSickAlbedo 相同。</summary>
        public static float3 SickAlbedo(float3 albedo, float fade)
        {
            var luminance = math.dot(albedo, new float3(0.2126f, 0.7152f, 0.0722f));
            var pale = new float3(luminance * 0.85f + 0.1f);
            return math.lerp(albedo, pale, fade * 0.75f);
        }

        /// <summary>個體體色差異（AQ-146）：YIQ 空間旋轉色相、縮放飽和度與明度。與 FishSkin.hlsl 的 FishIndividualAlbedo 相同。</summary>
        public static float3 IndividualAlbedo(float3 albedo, float4 individual)
        {
            var y = math.dot(albedo, new float3(0.299f, 0.587f, 0.114f));
            var i = math.dot(albedo, new float3(0.596f, -0.274f, -0.322f));
            var q = math.dot(albedo, new float3(0.211f, -0.523f, 0.312f));
            var c = math.cos(individual.x);
            var s = math.sin(individual.x);
            var i2 = (i * c - q * s) * individual.y;
            var q2 = (i * s + q * c) * individual.y;
            y *= individual.z;
            return math.max(new float3(y + 0.956f * i2 + 0.621f * q2, y - 0.272f * i2 - 0.647f * q2, y - 1.106f * i2 + 1.703f * q2), 0f);
        }

        /// <summary>花紋色帶的個體差異（AQ-146）：中心高度位移、寬度縮放。</summary>
        public static float4 IndividualBand(float4 band, float shift, float widthScale) =>
            new float4(band.x + shift, band.y * widthScale, band.z, band.w);

        /// <summary>魚鰭長度的個體差異（AQ-146）：鰭根不動、往鰭尖延伸；rootZ 之後的尾鰭再沿長軸延伸。</summary>
        public static float3 FinStretch(float3 positionOS, float fin, float stretch, float rootZ)
        {
            var k = 1f + stretch * math.saturate((fin - 0.5f) * 2f);
            var p = new float3(positionOS.xy * k, positionOS.z);
            if (p.z < rootZ) p.z = rootZ + (p.z - rootZ) * k;
            return p;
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

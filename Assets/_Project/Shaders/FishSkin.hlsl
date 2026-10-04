#ifndef AQUARIUM_FISH_SKIN_INCLUDED
#define AQUARIUM_FISH_SKIN_INCLUDED

// 魚皮的程序化效果（AQ-90）：鱗片法線與虹彩（簡化薄膜干涉）。
// 公式與 C# 的 Aquarium.Fish.FishSkin 逐行對應，Validate Fish Skin 以 compute shader 比對兩者。
// 只用原生 HLSL，可同時給一般 shader 與 compute shader include。
//
// 座標：一律用魚的靜止姿態物件座標（+Z 頭、+Y 背），不依賴網格 UV，匯入的外部模型也能用。
// along = 0 尾 ～ 1 頭；身體高度以體長的 15% 當作 ±1（燈科魚、孔雀魚的體高約為體長的 25～30%）。

#define FISH_SKIN_PI 3.14159265

// 虹彩細胞的鳥嘌呤晶體（n ≈ 1.83）夾在細胞質（n ≈ 1.33）中：相對折射率。
#define FISH_FILM_RELATIVE_INDEX 1.376

// ---------------------------------------------------------------
// 薄膜干涉：雙光束近似。光程差 2·n·d·cosθt，反射率 R(λ) = ½(1 − cos(2π·光程差/λ))，
// 以 R 650、G 532、B 450 nm 三個波長取樣。cosTheta 為觀看方向與法線的夾角餘弦。
// 回傳 0～1 的 RGB 反射色。
// ---------------------------------------------------------------
float3 FishThinFilm(float cosTheta, float thicknessNm)
{
    float sinT2 = (1.0 - saturate(cosTheta) * saturate(cosTheta)) / (FISH_FILM_RELATIVE_INDEX * FISH_FILM_RELATIVE_INDEX);
    float cosT = sqrt(saturate(1.0 - sinT2));
    float path = 2.0 * FISH_FILM_RELATIVE_INDEX * thicknessNm * cosT;
    float3 wavelength = float3(650.0, 532.0, 450.0);
    return 0.5 - 0.5 * cos(2.0 * FISH_SKIN_PI * path / wavelength);
}

// 身體座標：x = along（0 尾 ～ 1 頭），y = 高度（以體長 15% 為 1），z = 體長（公尺）。
float3 FishBodyCoords(float3 positionOS, float headZ, float tailZ)
{
    float bodyLength = max(headZ - tailZ, 1e-4);
    return float3(saturate((positionOS.z - tailZ) / bodyLength), positionOS.y / (0.15 * bodyLength), bodyLength);
}

// 程序化帶狀遮罩：band = (帶中心高度, 帶寬, 頭端起點 along, 尾端終點 along)，邊緣柔和。
float FishIridescenceBand(float3 body, float4 band)
{
    float vertical = 1.0 - smoothstep(band.y * 0.5, band.y * 0.5 + 0.15, abs(body.y - band.x));
    float head = 1.0 - smoothstep(band.z - 0.05, band.z + 0.02, body.x);
    float tail = smoothstep(band.w - 0.02, band.w + 0.08, body.x);
    return vertical * head * tail;
}

// 膜厚：沿身體從尾到頭在範圍內漸變，並隨高度略為起伏，帶子不會是單一色。
float FishFilmThickness(float3 body, float2 range)
{
    float t = saturate(body.x * 0.8 + 0.1 + 0.08 * sin(body.y * 3.1 + body.x * 7.3));
    return lerp(range.x, range.y, t);
}

// ---------------------------------------------------------------
// 鱗片：以沿身體（z）與高度（y）排成交錯排列的鱗片，每片的邊緣是一圈隆起（高斯環），
// 光線打在鱗片邊緣形成網紋，而不是每片中央一個亮點。環是對稱的，斜率在一個週期內的平均為零。
// 回傳高度場對 (z, y) 的斜率（以一片鱗片為單位的無因次值，最大約 0.6），乘上強度後擾動法線。
// scaleSize 為體長的比例、bodyLength 為體長（公尺）。
// ---------------------------------------------------------------
float2 FishScaleSlope(float3 positionOS, float bodyLength, float scaleSize)
{
    float size = max(scaleSize * bodyLength, 1e-5);
    float2 p = float2(positionOS.z, positionOS.y) / size;
    // 相鄰兩列錯開半片。
    float row = floor(p.y);
    p.x += 0.5 * fmod(abs(row), 2.0);
    float2 d = frac(p) - float2(0.5, 0.5);
    float dist = length(d);
    // 以半徑 0.45 片正規化；環的位置在 0.85、寬度 σ² = 0.02，整圈都落在格子內。
    float r = dist / 0.45;
    float x = r - 0.85;
    float f = exp(-x * x / 0.02);
    float dfdr = f * (-2.0 * x / 0.02);
    return dist > 1e-5 ? (d / dist) * dfdr * 0.1 : float2(0.0, 0.0);
}

// ---------------------------------------------------------------
// 花紋（AQ-95）：非虹彩的色帶與斑點，在虹彩之前套用到底色上。
// ---------------------------------------------------------------

// 花紋色帶遮罩：band = (帶中心高度, 帶寬, 頭端 along, 尾端 along)，softness 為邊緣柔和的寬度（高度單位）。
// 沿身體方向的柔和寬度換算成 along：高度 1 = 體長 15%，所以乘 0.15。
float FishPatternBand(float3 body, float4 band, float softness)
{
    float s = max(softness, 1e-3);
    float vertical = 1.0 - smoothstep(band.y * 0.5, band.y * 0.5 + s, abs(body.y - band.x));
    float along = s * 0.15;
    float head = 1.0 - smoothstep(band.z - along, band.z + along, body.x);
    float tail = smoothstep(band.w - along, band.w + along, body.x);
    return vertical * head * tail;
}

// 整數雜湊（lowbias32）：GPU 與 C# 結果逐位元相同；sin 型雜湊在大參數時兩邊精度不同。
uint FishHashU(uint x)
{
    x ^= x >> 16;
    x *= 0x7feb352du;
    x ^= x >> 15;
    x *= 0x846ca68bu;
    x ^= x >> 16;
    return x;
}

float FishHash01(int2 cell, uint seed)
{
    uint h = FishHashU((uint)cell.x * 0x9E3779B1u ^ FishHashU((uint)cell.y + seed));
    return (h >> 8) * (1.0 / 16777216.0);
}

// 斑點遮罩：以身體側面 (z, y) 的格點排列，每格至多一顆，位置、有無與大小由雜湊決定。
// spot = (格距／體長, 出現比例 0～1, 半徑／格距, 種子)。回傳 0～1，邊緣柔和。
float FishSpotMask(float3 positionOS, float bodyLength, float4 spot)
{
    float size = max(spot.x * bodyLength, 1e-5);
    float2 p = float2(positionOS.z, positionOS.y) / size;
    int2 cell = (int2)floor(p);
    uint seed = (uint)spot.w;
    float mask = 0.0;
    for (int y = -1; y <= 1; y++)
    for (int x = -1; x <= 1; x++)
    {
        int2 c = cell + int2(x, y);
        float2 jitter = float2(FishHash01(c, seed), FishHash01(c, seed + 101u));
        float present = FishHash01(c, seed + 211u) < spot.y ? 1.0 : 0.0;
        float radius = spot.z * lerp(0.7, 1.15, FishHash01(c, seed + 307u));
        float d = length(p - (float2(c) + 0.2 + 0.6 * jitter));
        mask = max(mask, present * (1.0 - smoothstep(radius * 0.7, radius, d)));
    }
    return mask;
}

// 程序化眼睛（AQ-91）：eyePosition = (沿身體 0 尾～1 頭, 高度 -1 腹～1 背)，radius 為體長的比例。
// 回傳 (r, dz, dy)：r = 到眼睛中心的距離 / 半徑（> 1 在眼睛外），dz、dy 為以半徑正規化的偏移（眼球凸面的法線用）。
// 健康（AQ-113）：0.9 以上不變，越虛弱越明顯（0～1）。
float FishHealthFade(float health)
{
    return 1.0 - smoothstep(0.1, 0.9, health);
}

// 虛弱的魚體色變淡：飽和度下降、偏向灰白（花紋與底色一起褪色）。
float3 FishSickAlbedo(float3 albedo, float fade)
{
    float luminance = dot(albedo, float3(0.2126, 0.7152, 0.0722));
    float3 pale = luminance * 0.85 + 0.1;
    return lerp(albedo, pale, fade * 0.75);
}

// ---------------------------------------------------------------
// 個體差異（AQ-146）：每條魚由 FishIndividual 以常態分布抽出，透過 MaterialPropertyBlock 寫入。
// ---------------------------------------------------------------

// 體色差異：在 YIQ 空間旋轉色相、縮放飽和度（IQ 長度）與明度（Y）。
// individual = (色相弧度, 飽和度倍率, 明度倍率, 花紋位移)。
float3 FishIndividualAlbedo(float3 albedo, float4 individual)
{
    float y = dot(albedo, float3(0.299, 0.587, 0.114));
    float i = dot(albedo, float3(0.596, -0.274, -0.322));
    float q = dot(albedo, float3(0.211, -0.523, 0.312));
    float c = cos(individual.x);
    float s = sin(individual.x);
    float i2 = (i * c - q * s) * individual.y;
    float q2 = (i * s + q * c) * individual.y;
    y *= individual.z;
    return max(float3(y + 0.956 * i2 + 0.621 * q2, y - 0.272 * i2 - 0.647 * q2, y - 1.106 * i2 + 1.703 * q2), 0.0);
}

// 花紋色帶的個體差異：中心高度位移、寬度縮放。band = (中心高度, 帶寬, 頭端, 尾端)。
float4 FishIndividualBand(float4 band, float shift, float widthScale)
{
    return float4(band.x + shift, band.y * widthScale, band.z, band.w);
}

// 魚鰭長度的個體差異：鰭根（遮罩 0.5）不動，往鰭尖（遮罩 1）逐漸延伸 stretch 的比例。
// 背鰭、臀鰭、胸鰭沿高度與左右延伸；身體後端（rootZ）之後的尾鰭再沿長軸延伸。
float3 FishFinStretch(float3 positionOS, float fin, float stretch, float rootZ)
{
    float k = 1.0 + stretch * saturate((fin - 0.5) * 2.0);
    float3 p = float3(positionOS.xy * k, positionOS.z);
    if (p.z < rootZ) p.z = rootZ + (p.z - rootZ) * k;
    return p;
}

float3 FishEyeCoords(float3 positionOS, float headZ, float tailZ, float2 eyePosition, float radius)
{
    float bodyLength = max(headZ - tailZ, 1e-4);
    float2 center = float2(tailZ + eyePosition.x * bodyLength, eyePosition.y * 0.15 * bodyLength);
    float r = max(radius * bodyLength, 1e-5);
    float2 d = (float2(positionOS.z, positionOS.y) - center) / r;
    return float3(length(d), d);
}

#endif

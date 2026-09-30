// 玻璃內側的藻斑與藻膜（AQ-112）。由 TankGlass 引用；數值以全域變數傳入，沒有設定時為 0（完全乾淨）。
#ifndef AQUARIUM_GLASS_ALGAE_INCLUDED
#define AQUARIUM_GLASS_ALGAE_INCLUDED

float _AquaGlassDirt;      // 玻璃髒污 0～1（WaterQuality.glassDirt）
float3 _AquaGlassLight;    // 照在玻璃內側的燈光（線性），跟著日夜週期

// 整數雜湊：以格子座標產生穩定的亂數，不會每幀跳動，也不用 sin。
uint AquaHash(uint2 v)
{
    v = v * 1664525u + 1013904223u;
    v.x += v.y * 1664525u;
    v.y += v.x * 1664525u;
    v ^= v >> 16u;
    v.x += v.y * 1664525u;
    v.y += v.x * 1664525u;
    v ^= v >> 16u;
    return v.x ^ v.y;
}

float AquaHash01(int2 cell, uint salt)
{
    return (AquaHash(asuint(cell) + uint2(salt, salt * 7u)) & 0xFFFFFFu) / 16777215.0;
}

// 平滑的數值雜訊（0～1），用來讓藻斑成群、藻膜不均勻。
float AquaValueNoise(float2 p, uint salt)
{
    int2 i = (int2)floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = AquaHash01(i, salt);
    float b = AquaHash01(i + int2(1, 0), salt);
    float c = AquaHash01(i + int2(0, 1), salt);
    float d = AquaHash01(i + int2(1, 1), salt);
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

// 藻斑：約 7 mm 的格子，每格一個候選斑點；格子的亂數低於覆蓋率時出現，
// 半徑隨「覆蓋率超過亂數多少」連續長大，所以髒污增加時斑點是慢慢長出來、不會突然冒出。
// p：玻璃平面上的位置（公尺）；bias：位置造成的易長程度（底部、角落較高）。回傳不透明度與顏色變化。
float AquaAlgaeSpots(float2 p, float coverage, out float shade)
{
    const float cellSize = 0.007;
    float2 q = p / cellSize;
    int2 baseCell = (int2)floor(q);
    float opacity = 0.0;
    shade = 0.5;
    [unroll] for (int y = -1; y <= 1; y++)
    [unroll] for (int x = -1; x <= 1; x++)
    {
        int2 cell = baseCell + int2(x, y);
        float r = AquaHash01(cell, 17u);
        float grow = saturate((coverage - r) / 0.25);
        if (grow <= 0.0) continue;
        float2 center = float2(cell) + 0.15 + 0.7 * float2(AquaHash01(cell, 29u), AquaHash01(cell, 41u));
        float radius = (0.12 + 0.3 * AquaHash01(cell, 53u)) * sqrt(grow);
        // 邊緣加一點雜訊，斑點不會是正圓。
        float2 delta = q - center;
        float wobble = 1.0 + 0.25 * (AquaValueNoise(q * 3.0 + float2(cell) * 1.7, 67u) - 0.5);
        float d = length(delta) * wobble;
        // 每個斑點的濃淡不同：新長的較淡、老的較深。
        float spot = (1.0 - smoothstep(radius * 0.5, radius, d)) * lerp(0.45, 0.95, AquaHash01(cell, 89u));
        if (spot > opacity)
        {
            opacity = spot;
            shade = AquaHash01(cell, 79u);
        }
    }
    return opacity;
}

// 位置造成的易長程度：靠近底部（底砂線）與玻璃邊角較容易長，再以低頻雜訊讓藻斑成群。
float AquaAlgaeBias(float2 p, float heightAboveBottom, float edgeDistance)
{
    float bottom = 1.0 - saturate(heightAboveBottom / 0.25);
    float corner = 1.0 - smoothstep(0.0, 0.1, edgeDistance);
    float colony = smoothstep(0.25, 0.75, AquaValueNoise(p / 0.06, 101u));
    return saturate(0.15 + 0.85 * bottom + 0.6 * corner) * (0.3 + 1.2 * colony);
}

// 在透射的畫面上疊加藻斑與藻膜。p：玻璃平面上的位置（公尺）。blurred：模糊過的透射畫面（藻膜的霧面）。
half3 AquaApplyGlassAlgae(half3 transmitted, half3 blurred, float2 p, float heightAboveBottom, float edgeDistance)
{
    float dirt = saturate(_AquaGlassDirt);
    float bias = AquaAlgaeBias(p, heightAboveBottom, edgeDistance);

    // 藻膜：整片的綠灰色霧面，底部較厚；讓後面的景物變模糊、變淡。
    float bottom = 1.0 - saturate(heightAboveBottom / 0.3);
    float filmNoise = AquaValueNoise(p / 0.035, 131u);
    float film = saturate(dirt * (0.3 + 0.5 * bottom) * (0.6 + 0.8 * filmNoise));
    half3 filmColor = half3(0.32, 0.4, 0.26) * _AquaGlassLight;
    half3 color = lerp(transmitted, blurred, saturate(film * 1.6));
    color = lerp(color, filmColor, film * 0.45);

    // 藻斑：深淺不一的綠色斑點。
    float coverage = saturate(dirt * dirt * 2.2 * bias);
    float shade;
    float spots = AquaAlgaeSpots(p, coverage, shade);
    half3 spotAlbedo = lerp(half3(0.08, 0.18, 0.04), half3(0.18, 0.28, 0.08), shade);
    return lerp(color, spotAlbedo * _AquaGlassLight, spots);
}

#endif

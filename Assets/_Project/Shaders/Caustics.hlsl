#ifndef AQUARIUM_CAUSTICS_INCLUDED
#define AQUARIUM_CAUSTICS_INCLUDED

// 程序化水中焦散（AQ-28）。不依賴貼圖。
//
// 圖案：動態 Voronoi 的 F2−F1（細胞邊界）形成網狀亮紋，兩層以不同方向、不同尺度捲動後取 min，
// 只留下兩層重疊處，網紋因此不規則、會持續變形。RGB 各自沿同一方向略微錯開取樣，邊緣帶出色散。
//
// 投影：從水面沿光線方向往下投影 —— 用光線方向把這個點推回水面高度，再取該處的 XZ。
// 每盞燈得到不同的投影位置，也隨燈位產生正確的視差。
//
// 套用方式：調變每盞燈的顏色（見 UnderwaterLighting.hlsl），而不是另外加亮。
// 因此焦散自然乘上了該燈的陰影與距離衰減：陰影裡沒有焦散，燈照不到的地方也沒有。
// 場景的水族燈是 Spot Light（沒有 directional 主光源），每盞往下照的燈都各自產生焦散。

#include "WaterOptics.hlsl"

// 由 UnderwaterAbsorptionFeature 在不透明物件之前設定。
float4 _AquaCausticsParams0; // x 強度, y 圖案尺度（公尺／細胞）, z 流動速度, w 色散偏移（公尺）
float4 _AquaCausticsParams1; // x 水深衰減（1/公尺）, y 亮紋銳利度, z 亮紋寬度, w 未使用

float2 AquaCausticsHash2(float2 p)
{
    p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
    return frac(sin(p) * 43758.5453);
}

// 單層動態 Voronoi 的網紋亮度（0～1），細胞邊界最亮。
// period > 0 時細胞雜湊以 period 格為週期重複，圖案可以無縫平鋪（烘焙焦散貼圖用，AQ-73）。
float AquaCausticsLayer(float2 p, float time, float width, float sharpness, float period)
{
    float2 cell = floor(p);
    float2 f = frac(p);
    float f1 = 8.0;
    float f2 = 8.0;
    // Metal 會分析停用週期分支中的除法，分母仍須保持非零。
    float safePeriod = period > 0.0 ? period : 1.0;
    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            float2 g = float2(x, y);
            float2 id = cell + g;
            if (period > 0.0) id -= period * floor(id / safePeriod);
            float2 h = AquaCausticsHash2(id);
            // 每個特徵點以各自的頻率與相位繞圈，細胞形狀才會持續扭動而非整片平移。
            float2 o = 0.5 + 0.45 * sin(time * (0.6 + 0.8 * h.yx) + 6.2831853 * h);
            float2 r = g + o - f;
            float d = dot(r, r);
            if (d < f1)
            {
                f2 = f1;
                f1 = d;
            }
            else if (d < f2)
            {
                f2 = d;
            }
        }
    }
    float edge = sqrt(f2) - sqrt(f1);
    return pow(saturate(1.0 - edge / width), sharpness);
}

// 兩層取 min。p 以「細胞」為單位。
float AquaCausticsPattern(float2 p, float time, float width, float sharpness)
{
    // 第二層旋轉約 37° 並放大 1.31 倍，兩層網格不會對齊。
    const float2x2 rotation = float2x2(0.7986, -0.6018, 0.6018, 0.7986);
    float a = AquaCausticsLayer(p + float2(0.31, 0.17) * time, time, width, sharpness, 0.0);
    float b = AquaCausticsLayer(mul(rotation, p) * 1.31 + float2(-0.23, 0.29) * time, time * 1.13, width, sharpness, 0.0);
    return min(a, b);
}

// 焦散貼圖（AQ-73）：WaterGlobalsPass 每幀把兩層「只含細胞扭動、不含捲動」的圖案烘焙成可平鋪的 RG 貼圖
// （R = 第一層、G = 第二層，AQUA_CAUSTICS_TILE 格一個週期），捲動與第二層的旋轉縮放在取樣時套用，
// 結果與 AquaCausticsPattern 相同，但每次只要兩次貼圖取樣，不必逐像素算 18 格 Voronoi。
#define AQUA_CAUSTICS_TILE 8.0
TEXTURE2D(_AquaCausticsTexture);
SAMPLER(sampler_AquaCausticsTexture);

float AquaCausticsPatternBaked(float2 p, float time)
{
    const float2x2 rotation = float2x2(0.7986, -0.6018, 0.6018, 0.7986);
    float2 uvA = (p + float2(0.31, 0.17) * time) / AQUA_CAUSTICS_TILE;
    float2 uvB = (mul(rotation, p) * 1.31 + float2(-0.23, 0.29) * time) / AQUA_CAUSTICS_TILE;
    float a = SAMPLE_TEXTURE2D_LOD(_AquaCausticsTexture, sampler_AquaCausticsTexture, uvA, 0).r;
    float b = SAMPLE_TEXTURE2D_LOD(_AquaCausticsTexture, sampler_AquaCausticsTexture, uvB, 0).g;
    return min(a, b);
}

TEXTURE2D(_AquaVolumeCausticsTexture);
SAMPLER(sampler_AquaVolumeCausticsTexture);
// 體積光獨立256 RG貼圖，半速與半銳利度；不改底砂512 RG。
float AquaVolumetricPatternBaked(float2 p, float time)
{
    const float2x2 rotation = float2x2(0.7986, -0.6018, 0.6018, 0.7986);
    float2 uvA = (p + float2(0.31, 0.17) * time) / AQUA_CAUSTICS_TILE;
    float2 uvB = (mul(rotation, p) * 1.31 + float2(-0.23, 0.29) * time) / AQUA_CAUSTICS_TILE;
    return min(SAMPLE_TEXTURE2D_LOD(_AquaVolumeCausticsTexture, sampler_AquaVolumeCausticsTexture, uvA, 0).r,
        SAMPLE_TEXTURE2D_LOD(_AquaVolumeCausticsTexture, sampler_AquaVolumeCausticsTexture, uvB, 0).g);
}

// 焦散的投影（AQ-73 拆出，供水草共用一次計算）：把 positionWS 沿燈的方向推回水面，
// 回傳圖案座標 p（以細胞為單位）、水深與不含表面法線的權重。水體外、燈從下方來或權重過小時回傳 false。
bool AquaCausticsSetup(half3 lightDirectionWS, float3 positionWS, out float2 p, out float depth, out float baseWeight)
{
    p = 0.0;
    depth = 0.0;
    baseWeight = 0.0;
    float intensity = _AquaCausticsParams0.x;
    if (intensity <= 0.0)
        return false;

    // 只在水體內（含底面、容許一點誤差：底砂上緣剛好等於水體底面）。
    const float epsilon = 0.01;
    bool3 inside = positionWS >= _AquaWaterBoundsMin - epsilon && positionWS <= _AquaWaterBoundsMax + epsilon;
    if (!all(inside))
        return false;

    depth = max(_AquaWaterBoundsMax.y - positionWS.y, 0.0);
    // 光從上方射入水面才有焦散。
    baseWeight = intensity * saturate(lightDirectionWS.y) * exp(-depth * _AquaCausticsParams1.x);
    if (baseWeight <= 1e-4)
        return false;

    // 沿光線方向推回水面。lightDirectionWS 由表面指向燈，y 已保證 > 0。
    float2 surfaceXZ = positionWS.xz + lightDirectionWS.xz / max(lightDirectionWS.y, 0.2) * depth;
    p = surfaceXZ / max(_AquaCausticsParams0.y, 1e-4);
    return true;
}

// 焦散圖案換算成的光線乘數（尚未套用權重）。平均約為 1：亮紋 > 1、細胞內部 < 1。
// dispersion 為 false 時三色共用一次圖案（水草用，計算量為三分之一，少了邊緣的色散）。
half3 AquaCausticsModulation(float2 p, float depth, bool dispersion)
{
    float time = _Time.y * _AquaCausticsParams0.z;

    float3 pattern;
    if (dispersion)
    {
        // 色散：R、B 往相反方向錯開，偏移隨水深增加（色散在光程上累積）。
        float2 offset = float2(0.7071, 0.7071) * (_AquaCausticsParams0.w * (0.5 + depth * 4.0) / max(_AquaCausticsParams0.y, 1e-4));
        pattern.r = AquaCausticsPatternBaked(p + offset, time);
        pattern.g = AquaCausticsPatternBaked(p, time);
        pattern.b = AquaCausticsPatternBaked(p - offset, time);
    }
    else
    {
        pattern = AquaCausticsPatternBaked(p, time).xxx;
    }

    // 0.35 底光 + 亮紋；係數讓整體平均接近 1（實測後校正）。
    return 0.35 + pattern * 2.6;
}

// 某盞燈照到 positionWS 時的焦散調變（RGB 乘數）。水體外、燈從下方來、表面朝下時為 1。
// 表面越朝上越明顯（側面會被垂直投影拉成長條）。
half3 AquaCausticsLightScale(half3 lightDirectionWS, float3 positionWS, half3 normalWS)
{
    float2 p;
    float depth;
    float baseWeight;
    if (!AquaCausticsSetup(lightDirectionWS, positionWS, p, depth, baseWeight))
        return 1.0;
    float weight = baseWeight * saturate(normalWS.y);
    if (weight <= 1e-4)
        return 1.0;
    return lerp(1.0, AquaCausticsModulation(p, depth, true), saturate(weight));
}

#endif

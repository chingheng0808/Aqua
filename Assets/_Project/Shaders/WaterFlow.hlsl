#ifndef AQUARIUM_WATER_FLOW_INCLUDED
#define AQUARIUM_WATER_FLOW_INCLUDED

// 水流場取樣（AQ-56）：WaterFlowField 每次烘焙後上傳的兩張 3D 貼圖（前一次／這一次）與範圍。
// 公式與 C# 的 FlowGridSampler 相同：網格節點落在範圍的角落與等分點上，空間三線性、時間線性內插，
// 範圍外回傳零。只用原生 HLSL，可同時給一般 shader 與 compute shader include。

Texture3D<float4> _AquaFlowPrevious;
Texture3D<float4> _AquaFlowCurrent;
// 名稱含 linear 與 clamp，Unity 會建立對應的內嵌取樣器。
SamplerState aqua_linear_clamp_sampler;

float4 _AquaFlowMin;  // xyz = 範圍最小角（世界座標），w = 1 表示有流場
float4 _AquaFlowMax;  // xyz = 範圍最大角，w = 時間內插比例（0 = 前一次、1 = 這一次）
float4 _AquaFlowGrid; // xyz = 網格節點數

// 世界座標 → 世界流速（m/s）。可在 vertex shader 使用（取樣第 0 層）。
float3 SampleWaterFlow(float3 positionWS)
{
    float3 size = max(_AquaFlowMax.xyz - _AquaFlowMin.xyz, 1e-5);
    float3 normalized = (positionWS - _AquaFlowMin.xyz) / size;
    // 節點 i 在 i / (N - 1)；對應到貼圖 texel 中心 (i + 0.5) / N。
    float3 grid = max(_AquaFlowGrid.xyz, 2.0);
    float3 uvw = (saturate(normalized) * (grid - 1.0) + 0.5) / grid;
    float3 previous = _AquaFlowPrevious.SampleLevel(aqua_linear_clamp_sampler, uvw, 0).xyz;
    float3 current = _AquaFlowCurrent.SampleLevel(aqua_linear_clamp_sampler, uvw, 0).xyz;
    // 沒有流場或在範圍外時為零；以條件選擇取代提早 return，貼圖一律取樣，不產生分歧。
    bool inside = _AquaFlowMin.w >= 0.5 && all(normalized >= 0.0) && all(normalized <= 1.0);
    return inside ? lerp(previous, current, _AquaFlowMax.w) : 0.0;
}

#endif

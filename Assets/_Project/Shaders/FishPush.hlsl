#ifndef AQUARIUM_FISH_PUSH_INCLUDED
#define AQUARIUM_FISH_PUSH_INCLUDED

// 魚推開水草的擾動場（AQ-74）：PlantFishPush 每幀以 FishPush.compute 更新的 3D 貼圖，
// 每格 xyz = 推開方向 × 強度（0～約 1.3），被推開後依恢復時間指數衰減。範圍外、或場景沒有擾動場時為零。
// 只用原生 HLSL，可給一般 shader include。

Texture3D<float4> _AquaFishPush;
SamplerState aqua_fishpush_linear_clamp_sampler;

float4 _AquaFishPushMin;  // xyz = 範圍最小角（世界座標），w = 最大彎曲角（弧度），0 = 關閉
float4 _AquaFishPushSize; // xyz = 範圍大小（公尺）

// 世界座標 → 推開向量。貼圖格中心就在 (i + 0.5) / N，直接以正規化座標取樣。
float3 SampleFishPush(float3 positionWS)
{
    float3 uvw = (positionWS - _AquaFishPushMin.xyz) / max(_AquaFishPushSize.xyz, 1e-5);
    float3 push = _AquaFishPush.SampleLevel(aqua_fishpush_linear_clamp_sampler, uvw, 0).xyz;
    bool inside = _AquaFishPushMin.w > 0.0 && all(uvw >= 0.0) && all(uvw <= 1.0);
    return inside ? push : 0.0;
}

#endif

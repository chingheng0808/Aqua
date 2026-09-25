#ifndef AQUARIUM_WATER_OPTICS_INCLUDED
#define AQUARIUM_WATER_OPTICS_INCLUDED

// 水中光學的共用函式與全域參數（AQ-27）。
// 全域參數由 UnderwaterAbsorptionFeature 每幀設定；之後的水面、玻璃、焦散 shader 可以直接 include 取用。

float3 _AquaWaterBoundsMin;     // 水體 AABB（世界座標，公尺）
float3 _AquaWaterBoundsMax;
float3 _AquaWaterAbsorption;    // 已乘上濃度的 RGB 吸收係數（1/公尺）
float3 _AquaWaterScatterColor;  // 散射色（線性）

// 射線與 AABB 的 slab 求交。回傳 (tEnter, tExit)；沒有交點時 tEnter > tExit。
// rayDirection 分量為 0 時 1/0 = ±inf，IEEE 規則下 slab 仍正確。
float2 AquaRayBoxIntersect(float3 rayOrigin, float3 rayDirection, float3 boxMin, float3 boxMax)
{
    float3 inverseDirection = 1.0 / rayDirection;
    float3 t0 = (boxMin - rayOrigin) * inverseDirection;
    float3 t1 = (boxMax - rayOrigin) * inverseDirection;
    float3 tNear = min(t0, t1);
    float3 tFar = max(t0, t1);
    return float2(max(max(tNear.x, tNear.y), tNear.z), min(min(tFar.x, tFar.y), tFar.z));
}

// 從 rayOrigin 沿 rayDirection 走到 sceneDistance 為止，在水體內經過的長度（公尺）。
// 攝影機在水中時從 0 起算；被不透明物件擋住時只算到表面。
float AquaWaterPathLength(float3 rayOrigin, float3 rayDirection, float sceneDistance)
{
    float2 t = AquaRayBoxIntersect(rayOrigin, rayDirection, _AquaWaterBoundsMin, _AquaWaterBoundsMax);
    float enter = max(t.x, 0.0);
    float exit = min(t.y, sceneDistance);
    return max(exit - enter, 0.0);
}

// Beer-Lambert：每個通道的穿透率。
float3 AquaWaterTransmittance(float pathLength)
{
    return exp(-_AquaWaterAbsorption * pathLength);
}

// 套用吸收與散射：穿透的原色加上散射色補足被吸收的部分。
float3 AquaApplyWater(float3 color, float pathLength)
{
    float3 transmittance = AquaWaterTransmittance(pathLength);
    return lerp(_AquaWaterScatterColor, color, transmittance);
}

#endif

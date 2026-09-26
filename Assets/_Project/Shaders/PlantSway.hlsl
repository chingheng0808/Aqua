#ifndef AQUARIUM_PLANT_SWAY_INCLUDED
#define AQUARIUM_PLANT_SWAY_INCLUDED

// 水草隨水流擺動（AQ-62）。公式與 C# 的 Aquarium.Plants.PlantSway 相同，Validate Plant Sway 會比對兩者。
//
// 每個頂點以根部為中心旋轉：旋轉軸 = cross(上, 傾倒方向)，角度隨相對高度的 1.3 次方增加。
// 頂點到根部的距離不變，整株沿弧線彎下，不會被拉長。
// 傾倒方向與角度來自水流的水平分量；再疊加順流的前後搖擺與側向小擺動（擾動），相位每株不同。

float4 _SwayParams; // x = 最大彎曲（弧度，已乘上 1 - 剛性），y = 擾動比例，z = 參考流速（m/s），w = 保留

float3 PlantRotate(float3 v, float3 axis, float angle)
{
    float s, c;
    sincos(angle, s, c);
    return v * c + cross(axis, v) * s + axis * dot(axis, v) * (1.0 - c);
}

// 傾倒向量：方向 = 往哪裡倒（水平），長度 = 葉尖的彎曲角（弧度）。
float3 PlantSwayTilt(float3 flow, float phase, float height01, float time, float4 swayParams)
{
    float2 horizontal = flow.xz;
    float speed = length(horizontal);
    float strength = saturate(speed / max(swayParams.z, 1e-3));
    float2 direction = speed > 1e-5 ? horizontal / speed : float2(1.0, 0.0);
    float flutter = swayParams.y * (0.15 + strength);
    float wave = sin(time * (1.3 + strength * 2.0) + phase * 6.2831853 + height01 * 2.5);
    float sideWave = sin(time * 1.7 + phase * 12.566371 + height01 * 3.1);
    float along = swayParams.x * (strength + flutter * 0.35 * wave);
    float side = swayParams.x * flutter * 0.2 * sideWave;
    return float3(direction.x, 0.0, direction.y) * along + float3(-direction.y, 0.0, direction.x) * side;
}

// 對世界座標的頂點位置與法線套用擺動。rootWS = 這株的根部，height01 = 頂點的相對高度（uv1.x）。
void PlantApplySway(float3 rootWS, float height01, float phase, float time, float3 flow, float4 swayParams,
    inout float3 positionWS, inout float3 normalWS)
{
    float3 tilt = PlantSwayTilt(flow, phase, height01, time, swayParams);
    float magnitude = length(tilt);
    if (magnitude < 1e-6) return;
    float3 axis = cross(float3(0.0, 1.0, 0.0), tilt / magnitude);
    float angle = magnitude * pow(saturate(height01), 1.3);
    positionWS = rootWS + PlantRotate(positionWS - rootWS, axis, angle);
    normalWS = PlantRotate(normalWS, axis, angle);
}

#endif

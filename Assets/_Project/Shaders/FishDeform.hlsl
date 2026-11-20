#ifndef AQUARIUM_FISH_DEFORM_INCLUDED
#define AQUARIUM_FISH_DEFORM_INCLUDED

// 魚體擺動的頂點位移。
//
// 這份檔案被 ForwardLit、ShadowCaster、DepthOnly 三個 pass 共用。
// 三者必須套用完全相同的位移，否則影子會是一條沒有彎曲的直魚。

#ifndef TWO_PI
#define TWO_PI 6.28318530718
#endif

/// <summary>
/// 側向位移量。t = 0 在頭、t = 1 在尾端。
/// </summary>
float FishLateralOffset(
    float t, float phase, float amplitude,
    float waveLength, float tailStart, float rigidFront)
{
    // 振幅包絡：頭部幾乎不動，往尾部以平方遞增，到 tailStart 之後維持定值。
    //
    // 尾鰭沿長軸只有少數幾個頂點，包絡若在該區間仍在變化，
    // 尾鰭會被拉扯變形而不是整片自然擺動 —— 所以這裡刻意讓它飽和。
    // 游泳風格（AQ-149）：rigidFront 之前的前段完全不擺動（圓盤形的魚只有尾柄與尾鰭擺動）；0 時與原本相同。
    float e = saturate((t - rigidFront) / max(tailStart - rigidFront, 1e-4));
    e = e * e;

    float wave = sin(t * TWO_PI / max(waveLength, 1e-4) - phase);

    return amplitude * e * wave;
}

// 繞魚身中段彎成圓弧，中心線維持原本的弧長，截面和法線一起轉。
// 正偏航時魚吻朝右、尾部朝反方向，兩端都落在圓弧內側。
void ApplyFishTurnArc(inout float3 p, inout float3 n, inout float4 tangent,
    float bend, float tailBendDelta, float headZ, float tailZ, float rigidFront)
{
    float span = max(headZ - tailZ, 1e-5);
    float pivotZ = lerp(headZ, tailZ, 0.42);
    float z = p.z - pivotZ;
    // 兩段圓弧在支點共享同一條切線。剛性前段較長的魚保留較挺的前半身。
    float localBend = z < 0.0 ? bend + tailBendDelta : bend * (1.0 - rigidFront);
    float curve = clamp(24.0 * localBend / span, -1.35, 1.35);
    float halfAngle = 0.5 * curve * z / span;
    float s, c;
    sincos(halfAngle, s, c);
    float sinc = abs(halfAngle) > 1e-4 ? s * sign(halfAngle) / max(abs(halfAngle), 1e-4) : 1.0;
    float sinYaw = 2.0 * s * c;
    float cosYaw = 1.0 - 2.0 * s * s;
    p = float3(z * sinc * s + p.x * cosYaw, p.y, pivotZ + z * sinc * c - p.x * sinYaw);
    n = float3(n.x * cosYaw + n.z * sinYaw, n.y, n.z * cosYaw - n.x * sinYaw);
    tangent.xyz = float3(tangent.x * cosYaw + tangent.z * sinYaw, tangent.y,
        tangent.z * cosYaw - tangent.x * sinYaw);
}

/// <summary>
/// 對頂點套用擺動位移，並同步旋轉法線與切線。
///
/// 法線若不跟著轉，身體彎了但打光不變，魚看起來會像一張貼紙。
/// 這裡用有限差分取得位移函數對 z 的斜率，再繞 Y 軸旋轉相同角度。
/// </summary>
void ApplyFishDeform(
    inout float3 positionOS, inout float3 normalOS, inout float4 tangentOS,
    float phase, float amplitude,
    float waveLength, float headZ, float tailZ, float tailStart, float rigidFront)
{
    float span = max(headZ - tailZ, 1e-5);

    float t = saturate((headZ - positionOS.z) / span);

    // 有限差分：取身體長度 2% 作為步長
    float stepZ = span * 0.02;
    float tNext = saturate((headZ - (positionOS.z + stepZ)) / span);

    float offset = FishLateralOffset(t, phase, amplitude, waveLength, tailStart, rigidFront);
    float offsetNext = FishLateralOffset(tNext, phase, amplitude, waveLength, tailStart, rigidFront);

    positionOS.x += offset;

    // 變形後沿 z 的切線為 (slope, 0, 1)，等同繞 Y 軸旋轉 atan(slope)
    float slope = (offsetNext - offset) / stepZ;
    float invLen = rsqrt(1.0 + slope * slope);
    float cosT = invLen;
    float sinT = slope * invLen;

    normalOS = float3(
        normalOS.x * cosT + normalOS.z * sinT,
        normalOS.y,
        -normalOS.x * sinT + normalOS.z * cosT);

    tangentOS.xyz = float3(
        tangentOS.x * cosT + tangentOS.z * sinT,
        tangentOS.y,
        -tangentOS.x * sinT + tangentOS.z * cosT);
}

// 身體姿態只轉動渲染幾何，導航的前進方向維持原值。
// 共用入口同步旋轉位置、法線及切線，陰影／深度也跟隨姿態。
float3 RotateCurrentPose(float3 v, float2 pose)
{
    float sx, cx, sz, cz;
    sincos(pose.x, sx, cx);
    sincos(pose.y, sz, cz);
    v = float3(v.x, cx * v.y - sx * v.z, sx * v.y + cx * v.z);
    return float3(cz * v.x - sz * v.y, sz * v.x + cz * v.y, v.z);
}

void ApplyFishCurrentPose(inout float3 positionOS, inout float3 normalOS,
    inout float4 tangentOS, float2 pose)
{
    positionOS = RotateCurrentPose(positionOS, pose);
    normalOS = RotateCurrentPose(normalOS, pose);
    tangentOS.xyz = RotateCurrentPose(tangentOS.xyz, pose);
}

#endif // AQUARIUM_FISH_DEFORM_INCLUDED

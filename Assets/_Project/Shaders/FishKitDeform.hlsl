#ifndef AQUARIUM_FISH_KIT_DEFORM_INCLUDED
#define AQUARIUM_FISH_KIT_DEFORM_INCLUDED
// 改寫自 CC0 fish-kit.js 的 SWIM_HEAD / SWIM_BODY。
// 原座標 (頭 +X、背 +Y、側向 Z) 轉為本專案 (頭 +Z、背 +Y、側向 X)。
// UV3=(part,weight,finH,id)、UV4=(pivot.xyz,flutterRoot)、UV5=(trailing,rayAngle)。
float KitHash(float n) { return frac(sin(n * 12.9898 + 4.1414) * 43758.5453); }
float3 KitRotate(float3 v, float3 axis, float angle)
{
    float s, c; sincos(angle, s, c);
    return v * c + cross(axis, v) * s + axis * dot(axis, v) * (1.0 - c);
}
void KitRotateFrame(inout float3 p, inout float3 n, inout float4 tangent,
    float3 pivot, float3 axis, float angle)
{
    p = pivot + KitRotate(p - pivot, axis, angle);
    n = KitRotate(n, axis, angle);
    tangent.xyz = KitRotate(tangent.xyz, axis, angle);
}
float2 KitEyeJump(float id, float period, float clock)
{
    float k = clock / period + KitHash(id + 1.0) * 7.0;
    float seg = floor(k);
    float2 a = float2(KitHash(seg * 1.7 + id), KitHash(seg * 2.3 + id + 11.0));
    float2 b = float2(KitHash(seg * 1.7 - 1.7 + id), KitHash(seg * 2.3 - 2.3 + id + 11.0));
    return lerp(b, a, smoothstep(0.0, 0.08 / period, frac(k))) - 0.5;
}
float KitBodyOffset(float t, float phase, float amplitude, float wavelength, float3 env)
{
    // fishH 的二次包絡：頭部保留小幅擺動，不再將前 28% 完全鎖死。
    float envelope = (env.x + env.y * t + env.z * t * t) / max(env.x + env.y + env.z, 1e-5);
    return amplitude * envelope * sin(TWO_PI * t / max(wavelength, 0.01) - phase);
}
void ApplyFishKitDeform(inout float3 p, inout float3 n, inout float4 tangent,
    float4 rig, float4 pivotData, float2 flutter,
    float phase, float amplitude, float wavelength, float head, float tail,
    float4 motion, float4 env, float4 finPose, float4 style, float steeringGain)
{
    float length = max(head - tail, 1e-5);
    float part = floor(rig.x + 0.5), fw = saturate(rig.y), finH = rig.z;
    float clock = motion.x, cycles = motion.y, slow = saturate(motion.z), steer = motion.w;
    float3 pivot = pivotData.xyz;
    float seed = KitHash(head * 1700.0 + pivot.x * 79.0);
    if (part == 4.0)
    {
        // 胸鰭繞根部開合，前緣較硬、後緣延遲；左右使用不同的慢速節奏。
        float side = -sign(pivot.x);
        float angle = finPose.x + finPose.y *
            (0.5 - 0.5 * cos(TWO_PI * cycles - fw * 0.9));
        angle += style.w * sin(TWO_PI * clock * lerp(0.2, 0.5, KitHash(side * 3.1 + seed)) + side * 2.1);
        KitRotateFrame(p, n, tangent, pivot, normalize(float3(0, 1, 0.2)), side * fw * max(angle, 0.0));
    }
    else if (part == 6.0)
    {
        // 原 kit 的獨立眼球視線；幅度縮小，適合四公分魚的近拍。
        float side = -sign(pivot.x), id = seed * 7.13 + (side > 0.0 ? 0.0 : 3.7);
        float2 gaze = KitEyeJump(id, 0.35 + 0.85 * KitHash(id), clock);
        gaze += 0.3 * KitEyeJump(id + 5.3, 0.2 + 0.3 * KitHash(id + 2.0), clock);
        KitRotateFrame(p, n, tangent, pivot, float3(0, 0, 1), -side * gaze.y * 0.18 * style.z);
        KitRotateFrame(p, n, tangent, pivot, float3(0, 1, 0), (side * gaze.x * 0.35 + steer * 0.05) * style.z);
    }
    // finH 保存每根鰭條到魚身輪廓的距離，根部不動；背、臀、腹鰭分別傾斜與收展。
    if (abs(finH) > 1e-8 && part != 4.0 && rig.w >= 0.0)
    {
        float id = rig.w;
        float hz = lerp(0.35, 0.8, KitHash(id * 5.0 + seed * 11.0));
        float mph = TWO_PI * (hz * clock + KitHash(id * 3.0 + seed * 5.0));
        float side = finH > 0.0 ? 1.0 : -1.0;
        float tilt = side * (finPose.z * (sin(mph) + 0.5 * sin(2.3 * mph + 1.1)) + steer * steeringGain);
        float fold = clamp(finPose.w + style.w * sin(clock * TWO_PI * 0.32 + id * 7.0), 0.0, 1.2);
        float3 base = p - float3(0, finH, 0);
        p = base + float3(-finH * cos(fold) * sin(tilt), finH * cos(fold) * cos(tilt), -abs(finH) * sin(fold));
        n = KitRotate(n, float3(1, 0, 0), -side * fold);
        tangent.xyz = KitRotate(tangent.xyz, float3(1, 0, 0), -side * fold);
        n = KitRotate(n, float3(0, 0, 1), tilt);
        tangent.xyz = KitRotate(tangent.xyz, float3(0, 0, 1), tilt);
    }
    float root = saturate(pivotData.w);
    if (root > 0.0 && part > 0.0 && part != 6.0)
    {
        // 原 kit 的細波與非同步旗狀 flutter，尾鰭不套旗狀擺動。
        // 細波 1.6 Hz 沿鰭往後傳：原本 2.5 Hz 配上較大的幅度會像在抖，放慢後才像鰭膜在水中緩緩起伏。
        float along = (head - p.z) / length;
        float arg = TWO_PI * (1.6 * clock - along * 2.5 - p.y / length * 1.5);
        float fa = length * style.x * pow(root, 1.5) * (part == 4.0 ? 0.1 : 1.0);
        float offset = fa * (sin(arg) + 0.35 * sin(1.7 * arg + 1.3));
        if (rig.w >= 0.0)
        {
            float hz = lerp(1.1, 2.3, KitHash(rig.w * 13.0 + seed * 31.0));
            float ph = TWO_PI * (hz * clock + KitHash(rig.w * 7.0 + seed * 17.0 + 3.0) - flutter.x * 0.8 - root * 0.3);
            float weight = root * (0.35 + 0.65 * flutter.x);
            offset += length * style.y * weight * weight * (part == 4.0 ? 0.6 : 1.0) *
                (sin(ph) + 0.45 * sin(1.73 * ph + 2.1 + TWO_PI * 0.37 * clock));
        }
        if (part == 4.0) p += n * offset;
        else p.x -= offset;
        float slope = fa * (cos(arg) + 0.595 * cos(1.7 * arg + 1.3)) * TWO_PI * 2.5 / length;
        n = normalize(float3(n.x, n.y, n.z + slope * n.x));
        tangent.xyz = normalize(float3(tangent.x - slope * tangent.z, tangent.y, tangent.z));
    }
    // 鰭的跟隨（次級運動）：鰭膜被水拖著，越靠鰭緣越晚跟上身體的擺動、也擺得越開，
    // 甩尾時鰭緣慢半拍地追上去；尾鰭上下葉比中央再晚一點，擺動時微微凹成杯形。
    // 鰭根權重為 0，與魚身的位移完全相同，接縫不會裂開。胸鰭由自己的划動控制，不套用。
    // env.w 是魚種的跟隨強度（0 = 關閉，與原本相同）；延遲以擺尾相位計，快游時延遲的時間自然變短。
    float trail = (part > 0.5 && part < 5.5 && part != 4.0) ? max(env.w, 0.0) * root : 0.0;
    float cup = part == 3.0 ? abs(p.y - pivot.y) / length : 0.0;
    float trailPhase = phase - trail * (1.1 + 1.5 * cup);
    float trailAmplitude = amplitude * (1.0 + 0.45 * trail * root);
    float t = saturate((head - p.z) / length), stepZ = length * 0.002;
    float next = saturate((head - p.z - stepZ) / length);
    float offset = KitBodyOffset(t, trailPhase, trailAmplitude, wavelength, env.xyz);
    float slope = (KitBodyOffset(next, trailPhase, trailAmplitude, wavelength, env.xyz) - offset) / stepZ;
    p.x += offset;
    float angle = atan(slope);
    n = KitRotate(n, float3(0, 1, 0), angle);
    tangent.xyz = KitRotate(tangent.xyz, float3(0, 1, 0), angle);
}
#endif

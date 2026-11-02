#include <metal_stdlib>
using namespace metal;

struct Vertex { float4 position, normal, uv, color; };
struct Instance { float4x4 transform; float4 tint, atlas, animation; };
struct Uniforms { float4x4 vp; float4 time; float4 tankMin, tankMax, waterRect, contentRect, effects; };
struct Raster { float4 position [[position]]; float2 uv; float3 normal; float4 color; float4 style; };

vertex Raster geometry(uint vid [[vertex_id]], uint iid [[instance_id]],
                       const device Vertex *vertices [[buffer(0)]],
                       const device Instance *instances [[buffer(1)]], constant Uniforms &u [[buffer(2)]],
                       constant float4 *taps [[buffer(3)]]) {
    Vertex v = vertices[vid];
    Instance i = instances[iid];
    float3 p = v.position.xyz;
    float3 n = v.normal.xyz;
    float t = u.time.x;
    if (i.animation.x == 1) {
        float span = max(i.animation.z - i.animation.w, .0001);
        float tail = saturate((i.animation.z - p.z) / span);
        float envelope = pow(saturate(tail / .72), 2.0);
        float phase = tail * 6.283185 - t * 7.0 - i.animation.y;
        p.x += sin(phase) * span * .065 * envelope;
        n = normalize(n + float3(0, 0, -cos(phase) * envelope * .2));
    } else if (i.animation.x == 2) {
        float angle = i.animation.z * pow(saturate(v.position.w), 1.3) *
            (.24 + .12 * sin(t * 1.5 + i.animation.y));
        float s = sin(angle), c = cos(angle);
        p.xy = float2(p.x * c + p.y * s, -p.x * s + p.y * c);
        n.xy = float2(n.x * c + n.y * s, -n.x * s + n.y * c);
    }
    float4 world = i.transform * float4(p, 1);
    if (i.animation.x == 1) {
        // 以四分之一秒節點的平滑插值取代逐幀導航／碰撞，位移限制在缸內。
        float tick = floor(t * 4) * .25;
        float f = smoothstep(0.0, 1.0, fract(t * 4));
        float3 a = float3(sin(tick * .45 + i.animation.y), sin(tick * .7 + i.animation.y), cos(tick * .35 + i.animation.y));
        float3 b = float3(sin((tick+.25) * .45 + i.animation.y), sin((tick+.25) * .7 + i.animation.y), cos((tick+.25) * .35 + i.animation.y));
        float3 center = i.transform[3].xyz;
        float3 margin = min(max(center - u.tankMin.xyz, 0.0), max(u.tankMax.xyz - center, 0.0));
        float3 drift = mix(a, b, f) * min(margin * .65, float3(.10, .025, .035));
        world.xyz += drift;
        center += drift;
        if (u.time.y > 0 && u.time.z > 0) {
            float4 projected = u.vp * float4(center, 1);
            float safeW = max(projected.w, .00001);
            float2 uv = float2(projected.x / safeW * .5 + .5, .5 - projected.y / safeW * .5);
            uv = u.contentRect.xy + uv * u.contentRect.zw;
            float3 right = normalize(float3(u.vp[0].x, u.vp[1].x, u.vp[2].x));
            float3 up = normalize(float3(u.vp[0].y, u.vp[1].y, u.vp[2].y));
            float3 retreat = 0;
            for (uint index = 0; index < 8; index++) {
                float age = t - taps[index].z;
                if (projected.w <= .00001) continue;
                if (age < 0 || age >= 2 || taps[index].w <= 0) continue;
                float2 delta = (uv - taps[index].xy) * float2(u.time.w, 1);
                float distance = length(delta);
                if (distance >= .17) continue;
                float2 direction = distance > .001 ? delta / distance : float2(1, .1);
                float strength = (1 - distance / .17) * sin(age * 1.5707963) * taps[index].w;
                retreat += (right * direction.x - up * direction.y) * strength * .065;
            }
            if (dot(retreat, retreat) > 0) {
                float3 safe = clamp(center + retreat, u.tankMin.xyz + .012, u.tankMax.xyz - .012);
                world.xyz += safe - center;
            }
        }
    }
    Raster out;
    out.position = u.vp * world;
    out.position.z = (out.position.z + out.position.w) * .5;
    out.normal = normalize((i.transform * float4(n, 0)).xyz);
    out.uv = i.atlas.xy + fract(v.uv.xy) * i.atlas.zw;
    out.uv.y = 1 - out.uv.y;
    out.color = float4(v.color.rgb * i.tint.rgb, 1);
    out.style = float4(i.animation.x, v.uv.xy, v.uv.z);
    return out;
}

struct TextureArguments { texture2d<float> atlas [[id(0)]]; };
fragment float4 surface(Raster in [[stage_in]], constant TextureArguments &textures [[buffer(0)]]) {
    constexpr sampler linearSampler(filter::linear, address::clamp_to_edge);
    float4 tex = textures.atlas.sample(linearSampler, in.uv);
    float light = .40 + .60 * max(dot(normalize(in.normal), normalize(float3(-.3, .9, -.4))), 0.0);
    float3 color = in.color.rgb * tex.rgb;
    if (in.style.x == 1) {
        // 對應燈科魚的廉價虹彩色帶；原材質 shader 不會被帶入原生程序。
        float stripe = exp(-pow((in.style.z - .53) * 17, 2.0));
        color = mix(color, float3(.04, .8, 1), stripe * .65);
    }
    return float4(pow(max(color * light, 0.0), float3(.7)), 1);
}

struct Quad { float4 position [[position]]; float2 uv; };
vertex Quad fullscreenVertex(uint vid [[vertex_id]]) {
    float2 p = float2((vid << 1) & 2, vid & 2);
    return { float4(p * 2 - 1, 0, 1), float2(p.x, 1-p.y) };
}
struct Background { float4 color [[color(0)]]; float depth [[depth(any)]]; };
fragment Background background(Quad in [[stage_in]], texture2d<float> color [[texture(0)]], depth2d<float> depth [[texture(1)]], constant Uniforms &u [[buffer(2)]]) {
    constexpr sampler s(filter::linear, address::clamp_to_edge);
    constexpr sampler d(filter::nearest, address::clamp_to_edge);
    if (u.effects.x <= 0) return { color.sample(s,in.uv), depth.sample(d,in.uv) };
    float2 uv = in.uv;
    float mask = smoothstep(u.waterRect.x, u.waterRect.x+.015, uv.x) * (1-smoothstep(u.waterRect.z-.015,u.waterRect.z,uv.x)) *
        smoothstep(u.waterRect.y, u.waterRect.y+.015, uv.y) * (1-smoothstep(u.waterRect.w-.015,u.waterRect.w,uv.y));
    float wave = sin(uv.y * 80 + u.time.x * .8) * sin(uv.x * 35 - u.time.x * .35);
    uv.x += wave * mask * .00035;
    float4 result = color.sample(s, uv);
    result.rgb *= 1 + wave * mask * .012;
    return { result, depth.sample(d, in.uv) };
}

struct Particle { float4 position [[position]]; float2 uv; float alpha; };
vertex Particle bubbles(uint vid [[vertex_id]], uint iid [[instance_id]], constant Uniforms &u [[buffer(2)]]) {
    float2 corners[6] = { {-1,-1},{1,-1},{-1,1},{1,-1},{1,1},{-1,1} };
    float seed = float(iid) * 17.731;
    float3 p = mix(u.tankMin.xyz, u.tankMax.xyz,
        float3(fract(sin(seed)*43758.5), fract(float(iid)*.618 + u.time.x * .045), fract(sin(seed+3)*1337.7)));
    float2 corner = corners[vid];
    float4 clip = u.vp * float4(p, 1);
    clip.z = (clip.z + clip.w) * .5;
    clip.xy += corner * float2(.0018, .0032) * clip.w;
    return {clip, corner, .22};
}
fragment float4 bubbleColor(Particle in [[stage_in]]) {
    float radius = length(in.uv);
    if (radius > 1) discard_fragment();
    float a = smoothstep(.55, .85, radius) * (1-smoothstep(.85, 1.0, radius)) * in.alpha;
    return float4(.65, .9, 1, a);
}

struct TapRaster { float4 position [[position]]; float2 uv; float age; float strength; };
vertex TapRaster tapRipple(uint vid [[vertex_id]], uint iid [[instance_id]],
                           constant Uniforms &u [[buffer(2)]], constant float4 *taps [[buffer(3)]]) {
    float2 corners[6] = { {-1,-1},{1,-1},{-1,1},{1,-1},{1,1},{-1,1} };
    float4 tap = taps[iid];
    float age = u.time.x - tap.z;
    if (age < 0 || age >= 2 || tap.w <= 0) return { float4(3,3,0,1), 0, 3, 0 };
    float extent = .035 + age * .06;
    float2 corner = corners[vid];
    float2 center = tap.xy * float2(2,-2) + float2(-1,1);
    float2 position = center + corner * float2(extent / u.time.w, extent) * 2;
    return {float4(position, 0, 1), corner, age, tap.w};
}
fragment float4 tapColor(TapRaster in [[stage_in]]) {
    float r = length(in.uv);
    float wave = (1-smoothstep(.014,.035,abs(r-.82))) * .6 +
                 (1-smoothstep(.014,.035,abs(r-.55))) * .3 +
                 (1-smoothstep(.012,.03,abs(r-.28))) * .15;
    // 每次敲擊只畫三個氣泡，與漣漪共用同一個池化 quad。
    for (uint index = 0; index < 3; index++) {
        float2 center = float2((float(index)-1)*.16, .1 + in.age*.2 + float(index)*.08);
        float distance = abs(length(in.uv-center)-.027);
        wave += (1-smoothstep(.004,.012,distance)) * .35;
    }
    return float4(.65,.9,1, saturate(wave) * .5 * max(0.0, 1-in.age*.5) * in.strength);
}

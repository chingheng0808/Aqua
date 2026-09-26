#ifndef AQUARIUM_PLANT_LIGHTING_INCLUDED
#define AQUARIUM_PLANT_LIGHTING_INCLUDED

// 水草葉片的透光（AQ-61）。使用前需先 include Lighting.hlsl 與 UnderwaterLighting.hlsl。
//
// 反射部分沿用 AquaFragmentPBR；這裡另外累加「從葉背射入、穿過葉片」的光：
// 光越是從葉背照進來、視線越是逆著光，透過來的越多；葉片越薄、不在葉脈上，透得越多。
// 透過來的光帶著葉綠素的顏色（偏黃綠），也帶著水面的焦散。

// 程序化葉脈：0 = 羽狀脈（中肋＋斜向側脈，紅蝴蝶）、1 = 平行脈（苦草）、2 = 無（牛毛氈的針狀葉）。
half PlantVeinMask(float2 leafUV, float style)
{
    float across = abs(leafUV.x - 0.5) * 2.0; // 0 = 中肋、1 = 葉緣
    if (style < 0.5)
    {
        half midrib = 1.0 - smoothstep(0.03, 0.09, across);
        // 側脈由中肋斜向葉尖伸出，靠近葉緣時淡出。
        float lateral = frac((leafUV.y - across * 0.35) * 7.0);
        half lateralLine = (1.0 - smoothstep(0.0, 0.09, min(lateral, 1.0 - lateral))) * (1.0 - smoothstep(0.55, 0.95, across));
        return max(midrib, lateralLine * 0.65) * step(0.02, leafUV.y);
    }
    if (style < 1.5)
    {
        float lines = frac(leafUV.x * 6.0);
        half parallel = 1.0 - smoothstep(0.0, 0.12, min(lines, 1.0 - lines));
        half midrib = 1.0 - smoothstep(0.04, 0.1, across);
        return max(midrib, parallel * 0.5);
    }
    return 0;
}

half3 PlantTransmittedLight(Light light, float3 normalWS, float3 viewDirectionWS, float3 positionWS, half power)
{
    half back = saturate(dot(-normalWS, light.direction));
    half forward = pow(saturate(dot(viewDirectionWS, -light.direction)), power);
    half3 color = light.color * (light.distanceAttenuation * light.shadowAttenuation);
    color *= AquaCausticsLightScale(light.direction, positionWS, -normalWS);
    return color * back * (0.25 + forward);
}

// 所有燈（主光與 Forward+ 的額外燈）穿過葉片的光，尚未乘上透射色與厚度。
half3 PlantTransmission(InputData inputData, half power)
{
    half4 shadowMask = CalculateShadowMask(inputData);
    half3 sum = 0;

    Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, shadowMask);
    sum += PlantTransmittedLight(mainLight, inputData.normalWS, inputData.viewDirectionWS, inputData.positionWS, power);

    #if defined(_ADDITIONAL_LIGHTS)
    uint pixelLightCount = GetAdditionalLightsCount();

    #if USE_CLUSTER_LIGHT_LOOP
    [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
    {
        CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
        Light light = GetAdditionalLight(lightIndex, inputData.positionWS, shadowMask);
        sum += PlantTransmittedLight(light, inputData.normalWS, inputData.viewDirectionWS, inputData.positionWS, power);
    }
    #endif

    LIGHT_LOOP_BEGIN(pixelLightCount)
        Light light = GetAdditionalLight(lightIndex, inputData.positionWS, shadowMask);
        sum += PlantTransmittedLight(light, inputData.normalWS, inputData.viewDirectionWS, inputData.positionWS, power);
    LIGHT_LOOP_END
    #endif

    return sum;
}

#endif

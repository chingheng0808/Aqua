#ifndef AQUARIUM_PLANT_LIGHTING_INCLUDED
#define AQUARIUM_PLANT_LIGHTING_INCLUDED

// 水草葉片的透光（AQ-61）。使用前需先 include Lighting.hlsl 與 UnderwaterLighting.hlsl。
//
// 反射部分與 AquaFragmentPBR 相同；這裡在同一個燈光迴圈裡另外累加「從葉背射入、穿過葉片」的光：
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

// 一盞燈對葉片的反射與透射（AQ-73）：兩者共用同一次陰影取樣與焦散圖案，
// 焦散只依燈的方向與位置而定，正面（反射）與背面（透射）只差在法線決定的權重。
void PlantAccumulateLight(Light light, InputData inputData, BRDFData brdfData, BRDFData brdfDataClearCoat,
                          half power, bool specularHighlightsOff, inout half3 reflected, inout half3 transmitted)
{
    half3 front = 1.0;
    half3 back = 1.0;
    float2 p;
    float depth;
    float baseWeight;
    if (AquaCausticsSetup(light.direction, inputData.positionWS, p, depth, baseWeight))
    {
        float frontWeight = baseWeight * saturate(inputData.normalWS.y);
        float backWeight = baseWeight * saturate(-inputData.normalWS.y);
        if (max(frontWeight, backWeight) > 1e-4)
        {
            // 葉片上看不出色散，三色共用一次圖案。
            half3 modulation = AquaCausticsModulation(p, depth, false);
            front = lerp(1.0, modulation, saturate(frontWeight));
            back = lerp(1.0, modulation, saturate(backWeight));
        }
    }

    Light litFront = light;
    litFront.color *= front;
    reflected += LightingPhysicallyBased(brdfData, brdfDataClearCoat, litFront, inputData.normalWS, inputData.viewDirectionWS,
                                         0.0, specularHighlightsOff);

    // 透射：光越是從葉背照進來、視線越是逆著光，透過來的越多。
    half backLit = saturate(dot(-inputData.normalWS, light.direction));
    half forward = pow(saturate(dot(inputData.viewDirectionWS, -light.direction)), power);
    transmitted += light.color * (light.distanceAttenuation * light.shadowAttenuation) * back * backLit * (0.25 + forward);
}

// 水草的光照：與 AquaFragmentPBR（UnderwaterLighting.hlsl）相同的 PBR，
// 但逐燈同時累加透射（尚未乘上透射色與厚度），每盞燈只取樣一次陰影、算一次焦散。
half4 PlantFragmentLighting(InputData inputData, SurfaceData surfaceData, half power, out half3 transmitted)
{
    transmitted = 0;
    #if defined(_SPECULARHIGHLIGHTS_OFF)
    bool specularHighlightsOff = true;
    #else
    bool specularHighlightsOff = false;
    #endif
    BRDFData brdfData;
    InitializeBRDFData(surfaceData, brdfData);
    BRDFData brdfDataClearCoat = CreateClearCoatBRDFData(surfaceData, brdfData);
    half4 shadowMask = CalculateShadowMask(inputData);
    AmbientOcclusionFactor aoFactor = CreateAmbientOcclusionFactor(inputData, surfaceData);
    uint meshRenderingLayers = GetMeshRenderingLayer();

    Light mainLight = GetMainLight(inputData, shadowMask, aoFactor);
    MixRealtimeAndBakedGI(mainLight, inputData.normalWS, inputData.bakedGI);

    LightingData lightingData = CreateLightingData(inputData, surfaceData);
    lightingData.giColor = GlobalIllumination(brdfData, brdfDataClearCoat, surfaceData.clearCoatMask,
                                              inputData.bakedGI, aoFactor.indirectAmbientOcclusion, inputData.positionWS,
                                              inputData.normalWS, inputData.viewDirectionWS, inputData.normalizedScreenSpaceUV);
#ifdef _LIGHT_LAYERS
    if (IsMatchingLightLayer(mainLight.layerMask, meshRenderingLayers))
#endif
    {
        PlantAccumulateLight(mainLight, inputData, brdfData, brdfDataClearCoat, power, specularHighlightsOff,
                             lightingData.mainLightColor, transmitted);
    }

    #if defined(_ADDITIONAL_LIGHTS)
    uint pixelLightCount = GetAdditionalLightsCount();

    #if USE_CLUSTER_LIGHT_LOOP
    [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
    {
        CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
        Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor);
#ifdef _LIGHT_LAYERS
        if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers))
#endif
        {
            PlantAccumulateLight(light, inputData, brdfData, brdfDataClearCoat, power, specularHighlightsOff,
                                 lightingData.additionalLightsColor, transmitted);
        }
    }
    #endif

    LIGHT_LOOP_BEGIN(pixelLightCount)
        Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor);
#ifdef _LIGHT_LAYERS
        if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers))
#endif
        {
            PlantAccumulateLight(light, inputData, brdfData, brdfDataClearCoat, power, specularHighlightsOff,
                                 lightingData.additionalLightsColor, transmitted);
        }
    LIGHT_LOOP_END
    #endif

    #if defined(_ADDITIONAL_LIGHTS_VERTEX)
    lightingData.vertexLightingColor += inputData.vertexLighting * brdfData.diffuse;
    #endif

#if REAL_IS_HALF
    return min(CalculateFinalColor(lightingData, surfaceData.alpha), HALF_MAX);
#else
    return CalculateFinalColor(lightingData, surfaceData.alpha);
#endif
}

#endif

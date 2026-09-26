Shader "Aquarium/Water Particles"
{
    Properties
    {
        [Toggle(_BUBBLE)] _Bubble("氣泡模式", Float) = 0
        _LightGain("受光增益", Range(0, 4)) = 1
        _SoftDistance("交界淡出距離", Float) = 0.003
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-20" }
        Pass
        {
            Name "WaterParticles"
            Tags { "LightMode"="AquaWaterParticles" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma shader_feature_local _BUBBLE
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "WaterOptics.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _LightGain;
                float _SoftDistance;
                float _Bubble;
            CBUFFER_END
            struct Attributes { float3 positionOS:POSITION; float2 uv:TEXCOORD0; float2 size:TEXCOORD1; half4 color:COLOR; };
            struct Varyings { float4 positionCS:SV_POSITION; float3 positionWS:TEXCOORD0; float2 uv:TEXCOORD1; half4 color:COLOR; float ring:TEXCOORD2; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 center = TransformObjectToWorld(v.positionOS);
                float3 right = UNITY_MATRIX_I_V._m00_m10_m20;
                float3 up = UNITY_MATRIX_I_V._m01_m11_m21;
                if (v.size.y > 0.5) { right = float3(1,0,0); up = float3(0,0,1); }
                o.positionWS = center + ((v.uv.x - 0.5) * right + (v.uv.y - 0.5) * up) * v.size.x;
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = v.uv; o.color = v.color; o.ring = v.size.y;
                return o;
            }
            half3 ScatterLight(Light light, float3 viewDir)
            {
                // 輕微前向散射；不用環境光底值，暗處的微粒不會自行發光。
                float phase = 0.35 + 0.65 * pow(saturate(dot(-light.direction, viewDir)), 3);
                return light.color * light.distanceAttenuation * light.shadowAttenuation * phase;
            }
            half4 Frag(Varyings i):SV_Target
            {
                float2 p = i.uv * 2 - 1;
                float r = length(p);
                clip(1 - r);
                float2 screenUV = GetNormalizedScreenSpaceUV(i.positionCS);
                float sceneEye = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float eye = -TransformWorldToView(i.positionWS).z;
                float soft = saturate((sceneEye - eye) / max(_SoftDistance, 0.0001));
                float3 viewDir = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 lightColor = ScatterLight(GetMainLight(TransformWorldToShadowCoord(i.positionWS)), viewDir);
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalizedScreenSpaceUV = screenUV;
                #if defined(_ADDITIONAL_LIGHTS)
                #if USE_CLUSTER_LIGHT_LOOP
                [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                {
                    CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                    lightColor += ScatterLight(GetAdditionalLight(lightIndex, i.positionWS, half4(1,1,1,1)), viewDir);
                }
                #endif
                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    lightColor += ScatterLight(GetAdditionalLight(lightIndex, i.positionWS, half4(1,1,1,1)), viewDir);
                LIGHT_LOOP_END
                #endif
                float path = AquaWaterPathLength(_WorldSpaceCameraPos, -viewDir, distance(i.positionWS, _WorldSpaceCameraPos));
                half3 tint = i.color.rgb * AquaWaterTransmittance(path);
                // 氣泡與微粒都沒有固定底亮度：可見度完全由實際燈光決定，關燈後不會自行發光。
                float brightness = dot(lightColor, half3(0.2126, 0.7152, 0.0722)) * _LightGain;
                #if defined(_BUBBLE)
                    float rim = exp(-pow((r - 0.8) * 14, 2));
                    float glint = exp(-dot(p - float2(-0.3, 0.38), p - float2(-0.3, 0.38)) * 65);
                    float shape = i.ring > 0.5 ? rim : rim * 0.55 + glint * 0.95;
                    return half4(tint * min(lightColor * _LightGain, 1.5), i.color.a * shape * saturate(brightness) * soft);
                #else
                    float shape = pow(saturate(1 - r * r), 2);
                    return half4(tint * saturate(lightColor * _LightGain), i.color.a * shape * saturate(brightness) * soft);
                #endif
            }
            ENDHLSL
        }
    }
}

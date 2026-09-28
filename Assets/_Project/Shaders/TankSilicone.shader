// 魚缸轉角矽利康接縫（AQ-85）：半透明灰色膠條，亮度完全由燈光與環境光決定，日夜週期關燈後不會自行發亮。
Shader "Aquarium/TankSilicone"
{
    Properties
    {
        _BaseColor("Silicone Color", Color) = (0.22, 0.25, 0.24, 0.45)
        _Smoothness("Smoothness", Range(0, 1)) = 0.6
        _SpecularStrength("Specular Strength", Range(0, 1)) = 0.3
    }

    SubShader
    {
        // 排在玻璃（Transparent-20）之後，疊在玻璃的折射結果上。
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-10" "RenderType" = "Transparent" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "WaterOptics.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Smoothness;
                half _SpecularStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            // 半透明膠條會透光：用 wrap diffuse 讓背光面不至於全黑，再加一點濕亮的高光。
            half3 ShadeLight(Light light, half3 normalWS, half3 viewDir, half specPower)
            {
                half3 radiance = light.color * light.distanceAttenuation * light.shadowAttenuation;
                half wrap = saturate((dot(normalWS, light.direction) + 0.5h) / 1.5h);
                half3 halfDir = SafeNormalize(light.direction + viewDir);
                half spec = pow(saturate(dot(normalWS, halfDir)), specPower) * _SpecularStrength;
                return radiance * (wrap * _BaseColor.rgb + spec);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half3 normalWS = normalize(input.normalWS);
                half3 viewDir = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half specPower = exp2(10.0h * _Smoothness + 1.0h);

                half3 color = SampleSH(normalWS) * _BaseColor.rgb;
                color += ShadeLight(GetMainLight(), normalWS, viewDir, specPower);

                #if defined(_ADDITIONAL_LIGHTS)
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                #if USE_CLUSTER_LIGHT_LOOP
                [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                {
                    CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                    color += ShadeLight(GetAdditionalLight(lightIndex, input.positionWS, half4(1, 1, 1, 1)), normalWS, viewDir, specPower);
                }
                #endif
                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    color += ShadeLight(GetAdditionalLight(lightIndex, input.positionWS, half4(1, 1, 1, 1)), normalWS, viewDir, specPower);
                LIGHT_LOOP_END
                #endif

                // 從缸內（水下攝影機）看時補上水中吸收。
                float distanceToCamera = distance(_WorldSpaceCameraPos, input.positionWS);
                float waterPath = AquaWaterPathLength(_WorldSpaceCameraPos, -viewDir, distanceToCamera);
                color = AquaApplyWater(color, waterPath);

                return half4(color, _BaseColor.a);
            }
            ENDHLSL
        }
    }
}

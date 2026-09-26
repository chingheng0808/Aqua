// 水草泥底砂（AQ-55）：深棕黑的圓顆粒，程序化產生，不使用貼圖。
//
// 顆粒以世界座標的 Voronoi 格點產生：每格一顆半球，法線取自球面、縫隙加上遮蔽、每顆有自己的色差。
// 三平面投影讓坡面與前玻璃看到的斷面都有顆粒；一個像素涵蓋超過一顆時淡出成平均值，避免遠處閃爍。
// 光照沿用 AquaFragmentPBR，焦散與其他水下物件一致；水中吸收由全螢幕 pass 處理。
Shader "Aquarium/Substrate"
{
    Properties
    {
        [MainColor] _BaseColor("Base Color", Color) = (0.1, 0.075, 0.055, 1)
        _ColorVariation("Color Variation", Range(0, 1)) = 0.45
        _WarmGrains("Warm Grain Tint", Color) = (0.24, 0.16, 0.1, 1)
        _GrainSize("Grain Spacing (m)", Range(0.0015, 0.01)) = 0.0032
        _GrainRoundness("Grain Radius (cell)", Range(0.3, 0.8)) = 0.5
        _GrainNormalStrength("Grain Normal Strength", Range(0, 2)) = 1
        _GrainOcclusion("Crevice Occlusion", Range(0, 1)) = 0.7
        _Smoothness("Smoothness", Range(0, 1)) = 0.08
        _Metallic("Metallic", Range(0, 1)) = 0
        _AmbientBoost("Ambient Boost", Range(0, 4)) = 1.6
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half _ColorVariation;
            half4 _WarmGrains;
            float _GrainSize;
            half _GrainRoundness;
            half _GrainNormalStrength;
            half _GrainOcclusion;
            half _Smoothness;
            half _Metallic;
            half _AmbientBoost;
        CBUFFER_END
        ENDHLSL

        // ------------------------------------------------------------------
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex SubstrateVertex
            #pragma fragment SubstrateFragment

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _LIGHT_LAYERS
            #pragma multi_compile_fragment _ DEBUG_DISPLAY
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "UnderwaterLighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float  fogFactor  : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings SubstrateVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                VertexPositionInputs positionInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = positionInputs.positionCS;
                output.positionWS = positionInputs.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.fogFactor = ComputeFogFactor(positionInputs.positionCS.z);
                return output;
            }

            float2 GrainHash(float2 p)
            {
                p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
                return frac(sin(p) * 43758.5453);
            }

            // 一個投影面上的顆粒：回傳切平面內的法線傾斜（xy）、遮蔽（z）與這顆的隨機值（w）。
            float4 GrainLayer(float2 uv)
            {
                float2 cell = floor(uv);
                float2 local = uv - cell;
                float f1 = 8.0;
                float f2 = 8.0;
                float2 toCenter = 0;
                float2 nearestId = 0;
                [unroll] for (int y = -1; y <= 1; y++)
                [unroll] for (int x = -1; x <= 1; x++)
                {
                    float2 offset = float2(x, y);
                    float2 jitter = GrainHash(cell + offset);
                    float2 delta = offset + 0.12 + jitter * 0.76 - local;
                    float d = dot(delta, delta);
                    if (d < f1)
                    {
                        f2 = f1;
                        f1 = d;
                        toCenter = delta;
                        nearestId = cell + offset;
                    }
                    else if (d < f2)
                    {
                        f2 = d;
                    }
                }
                f1 = sqrt(f1);
                f2 = sqrt(f2);
                float seed = GrainHash(nearestId + 17.0).x;
                // 每顆大小略有不同。顆粒是圓的：半徑小於格距，顆粒之間露出暗色縫隙，
                // 法線取半球面 (-delta, h) / r，越靠邊緣越傾斜。
                float radius = _GrainRoundness * lerp(0.78, 1.12, seed);
                float edge = saturate(f1 / radius);
                float2 tilt = -toCenter / max(radius, 1e-3) * min(edge, 0.92) / max(edge, 1e-3);
                // 顆粒外緣到縫隙逐漸變暗；相鄰顆粒擠在一起的地方再加深一點。
                float crevice = (1.0 - smoothstep(0.55, 1.05, edge)) * lerp(0.6, 1.0, smoothstep(0.0, 0.2, f2 - f1));
                return float4(tilt, crevice, seed);
            }

            half4 SubstrateFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                float3 normalWS = normalize(input.normalWS);
                float3 p = input.positionWS / _GrainSize;
                // 一個像素涵蓋的顆粒數；超過約半顆就開始淡出細節。
                float footprint = length(fwidth(p));
                float detail = saturate(1.6 - footprint * 1.4);

                float3 weights = pow(abs(normalWS), 4.0);
                weights /= dot(weights, 1.0);

                float3 perturb = 0;
                float occlusion = 0;
                float seed = 0;
                if (detail > 0.0)
                {
                    // 權重很小的投影面略過，平坦處只算一次。
                    if (weights.y > 0.02)
                    {
                        float4 g = GrainLayer(p.xz);
                        perturb += weights.y * float3(g.x, 0, g.y);
                        occlusion += weights.y * g.z;
                        seed += weights.y * g.w;
                    }
                    if (weights.x > 0.02)
                    {
                        float4 g = GrainLayer(p.zy + 31.7);
                        perturb += weights.x * float3(0, g.y, g.x);
                        occlusion += weights.x * g.z;
                        seed += weights.x * g.w;
                    }
                    if (weights.z > 0.02)
                    {
                        float4 g = GrainLayer(p.xy + 57.3);
                        perturb += weights.z * float3(g.x, g.y, 0);
                        occlusion += weights.z * g.z;
                        seed += weights.z * g.w;
                    }
                    float coverage = weights.x * step(0.02, weights.x) + weights.y * step(0.02, weights.y) + weights.z * step(0.02, weights.z);
                    occlusion /= max(coverage, 1e-3);
                    seed /= max(coverage, 1e-3);
                }

                // 平均值：遠處或細節淡出時使用，與近處顆粒的整體亮度一致。
                const float meanOcclusion = 0.6;
                const float meanSeed = 0.5;
                occlusion = lerp(meanOcclusion, occlusion, detail);
                seed = lerp(meanSeed, seed, detail);

                // 每顆的色差：深淺加上少量偏紅棕的顆粒。
                half3 albedo = _BaseColor.rgb * lerp(1.0 - _ColorVariation, 1.0 + _ColorVariation, seed);
                half warm = smoothstep(0.93, 0.98, frac(seed * 7.13)) * detail;
                albedo = lerp(albedo, _WarmGrains.rgb, warm * 0.45);

                float3 shadingNormal = normalize(normalWS + perturb * (_GrainNormalStrength * detail));
                half ao = lerp(1.0, occlusion, _GrainOcclusion);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo * ao;
                surfaceData.metallic = _Metallic;
                // 縫隙裡的高光也被遮住。
                surfaceData.smoothness = _Smoothness * ao;
                surfaceData.occlusion = ao;
                surfaceData.alpha = 1.0h;

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = shadingNormal;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.fogCoord = input.fogFactor;
                // 前玻璃看到的斷面只受環境光照亮；水族缸內的散射光比房間 SH 亮，這裡放大補償。
                inputData.bakedGI = SampleSH(shadingNormal) * _AmbientBoost;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                half4 color = AquaFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                return color;
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowVertex
            #pragma fragment ShadowFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 ShadowVertex(Attributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return positionCS;
            }

            half4 ShadowFragment() : SV_Target { return 0; }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthVertex
            #pragma fragment DepthFragment
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 DepthVertex(Attributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                return TransformObjectToHClip(input.positionOS.xyz);
            }

            half4 DepthFragment() : SV_Target { return 0; }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
            };

            Varyings DepthNormalsVertex(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 DepthNormalsFragment(Varyings input) : SV_Target
            {
                return half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            }
            ENDHLSL
        }
    }

    FallBack "Aquarium/UnderwaterLit"
}

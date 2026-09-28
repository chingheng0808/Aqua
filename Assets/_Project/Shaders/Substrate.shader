// 水草泥底砂（AQ-55）：深棕黑的圓顆粒，程序化產生，不使用貼圖。
//
// 顆粒以世界座標的 Voronoi 格點產生：每格一顆半球，法線取自球面、縫隙加上遮蔽、每顆有自己的色差。
// 三平面投影讓坡面與前玻璃看到的斷面都有顆粒；一個像素涵蓋超過一顆時淡出成平均值，避免遠處閃爍。
// 光照沿用 AquaFragmentPBR，焦散與其他水下物件一致；水中吸收由全螢幕 pass 處理。
//
// 貼著玻璃的斷面（AQ-86）：燈光從頂面的顆粒縫隙往下透，貼著玻璃的顆粒被照亮，越深越暗；
// 底部是一層較細、偏淺棕的底床，交界帶有起伏。斷面由網格 UV2 標記（x = 該處頂面高度）。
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

        [Header(Cross Section AQ86)]
        _SectionLight("Section Light (頂面燈光透到斷面的比例)", Range(0, 2)) = 0.9
        _SectionPenetration("Section Penetration (透光深度, m)", Range(0.002, 0.05)) = 0.012
        _SectionFloor("Section Floor Light (深處保留的比例)", Range(0, 1)) = 0.2
        _UnderlayerColor("Underlayer Color (底床)", Color) = (0.26, 0.19, 0.13, 1)
        _UnderlayerHeight("Underlayer Height (m)", Range(0, 0.05)) = 0.01
        _UnderlayerGrainScale("Underlayer Grain Scale (相對顆粒間距)", Range(0.2, 1)) = 0.45
        _BrightGrains("Bright Grain Amount (斷面較亮顆粒比例)", Range(0, 0.3)) = 0.06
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
            half _SectionLight;
            float _SectionPenetration;
            half _SectionFloor;
            half4 _UnderlayerColor;
            float _UnderlayerHeight;
            half _UnderlayerGrainScale;
            half _BrightGrains;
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
                float2 section    : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float  fogFactor  : TEXCOORD2;
                // 斷面（AQ-86）：x 在頂面以下的深度, y 離缸底的高度（公尺）, z 1 = 斷面、0 = 頂面
                float3 section    : TEXCOORD3;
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
                output.section = float3(max(0.0, input.section.x - input.positionOS.y), input.positionOS.y, input.section.y);
                return output;
            }

            // 斷面的照度（AQ-86）：燈光照到正上方頂面的量（含陰影，水草下較暗），隨深度指數衰減。
            // 傳入的 InputData 是頂面那一點；方向只看朝上的分量，斜射的燈照到頂面較少。
            half3 SectionLightFromLight(Light light)
            {
                return light.color * light.distanceAttenuation * light.shadowAttenuation * saturate(light.direction.y);
            }

            // 參數必須叫 inputData：Forward+ 的 LIGHT_LOOP_BEGIN 巨集直接引用這個名稱。
            half3 SectionIrradiance(InputData inputData)
            {
                half3 sum = 0;
                half4 shadowMask = half4(1, 1, 1, 1);
                AmbientOcclusionFactor aoFactor = (AmbientOcclusionFactor)0;
                aoFactor.directAmbientOcclusion = 1;
                aoFactor.indirectAmbientOcclusion = 1;
                sum += SectionLightFromLight(GetMainLight(inputData, shadowMask, aoFactor));
                #if defined(_ADDITIONAL_LIGHTS)
                uint pixelLightCount = GetAdditionalLightsCount();
                #if USE_CLUSTER_LIGHT_LOOP
                [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                {
                    CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                    sum += SectionLightFromLight(GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor));
                }
                #endif
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    sum += SectionLightFromLight(GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor));
                LIGHT_LOOP_END
                #endif
                return sum;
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
                // 斷面（AQ-86）：底部的底床顆粒較細；交界沿斷面有低頻起伏，不是一條直線。
                bool isSection = input.section.z > 0.5;
                float underlayerTop = _UnderlayerHeight
                    + 0.0025 * sin(input.positionWS.x * 41.0 + input.positionWS.z * 37.0)
                    + 0.0015 * sin(input.positionWS.x * 113.0 + 1.7);
                half underlayer = isSection ? 1.0h - smoothstep(underlayerTop - 0.0012, underlayerTop + 0.0012, input.section.y) : 0.0h;
                float grainSize = _GrainSize * lerp(1.0, _UnderlayerGrainScale, underlayer > 0.5h ? 1.0 : 0.0);
                float3 p = input.positionWS / grainSize;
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
                if (isSection)
                {
                    // 斷面上少量較亮的顆粒（燒結土的淺色顆粒、混入的細砂），底床整層偏淺棕。
                    half bright = step(1.0h - _BrightGrains, frac(seed * 3.71)) * detail;
                    albedo = lerp(albedo, _WarmGrains.rgb * 1.6h, bright * 0.6h);
                    albedo = lerp(albedo, _UnderlayerColor.rgb * lerp(0.75h, 1.25h, seed), underlayer);
                }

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
                if (isSection && _SectionLight > 0.0h)
                {
                    // 頂面那一點：沿世界上方移回頂面，陰影與燈光衰減都在那裡取。
                    InputData topData = inputData;
                    topData.positionWS = input.positionWS + float3(0.0, input.section.x, 0.0);
                    topData.normalWS = float3(0.0, 1.0, 0.0);
                    topData.shadowCoord = TransformWorldToShadowCoord(topData.positionWS);
                    half falloff = lerp(_SectionFloor, 1.0h, exp(-input.section.x / max(_SectionPenetration, 1e-4)));
                    // 貼著玻璃的面是顆粒朝外的那一半；縫隙照不到，所以乘上顆粒遮蔽。
                    color.rgb += surfaceData.albedo * SectionIrradiance(topData) * (_SectionLight * falloff);
                }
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

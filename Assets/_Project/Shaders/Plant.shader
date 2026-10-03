// 水草（AQ-59）：由 PlantField 以 Graphics.RenderMeshPrimitives 分批繪製，instance 資料見 PlantInstancing.hlsl。
// 底色取自網格頂點色，乘上每株在 TintA～TintB 之間的色調；雙面繪製，背面翻轉法線。
// 光照沿用 AquaFragmentPBR（焦散），再加上穿過葉片的透射光與程序化葉脈（AQ-61，見 PlantLighting.hlsl）；
// 草皮不投影，改以高度 AO 讓根部變暗。所有 pass 都依 3D 流場擺動（AQ-62，見 PlantSway.hlsl），陰影與深度跟著動。
Shader "Aquarium/Plant"
{
    Properties
    {
        [MainColor] _BaseColor("Base Color", Color) = (1, 1, 1, 1)
        _Smoothness("Smoothness", Range(0, 1)) = 0.2

        [Header(Transmission)]
        _TransmissionColor("Transmission Color", Color) = (0.9, 1, 0.75, 1)
        _TransmissionStrength("Transmission Strength", Range(0, 4)) = 1.0
        _TransmissionPower("Back-light Focus", Range(1, 16)) = 4
        _ThicknessInfluence("Thickness Influence", Range(0, 1)) = 0.7

        [Header(Veins)]
        _VeinStrength("Vein Strength", Range(0, 1)) = 0.6
        _VeinTint("Vein Tint (reflected)", Color) = (1.15, 1.2, 1.05, 1)

        [Header(Occlusion)]
        _HeightAO("Height AO (root darkening)", Range(0, 1)) = 0.35
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }

        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "PlantInstancing.hlsl"
        #include "WaterFlow.hlsl"
        #include "PlantSway.hlsl"
        #include "FishPush.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half _Smoothness;
            half4 _TransmissionColor;
            half _TransmissionStrength;
            half _TransmissionPower;
            half _ThicknessInfluence;
            half _VeinStrength;
            half4 _VeinTint;
            half _HeightAO;
        CBUFFER_END

        // 每批由 MaterialPropertyBlock 設定（物種的色調範圍、草皮的淡出距離）。
        half4 _TintA;
        half4 _TintB;
        half _PlantPale; // 光照或養分不足時的褪色程度（AQ-131）
        float4 _FadeRange; // x = 開始淡出的距離、y = 完全消失的距離；y <= 0 表示不淡出
        float4 _PlantStyle; // x = 葉脈樣式（0 羽狀、1 平行、2 無），y = 高度 AO 倍率（草皮較強）

        // 距離淡出：往根部收合，遠處的草皮縮成一點，不需要透明排序。
        float3 PlantFadePosition(PlantInstance instance, float3 positionOS)
        {
            if (_FadeRange.y <= 0.0) return positionOS;
            float distanceToCamera = distance(PlantRootWS(instance), _WorldSpaceCameraPos);
            float fade = saturate((_FadeRange.y - distanceToCamera) / max(_FadeRange.y - _FadeRange.x, 1e-3));
            return positionOS * fade;
        }

        // 以頂點的靜止位置取樣水流，再以根部為中心彎曲；葉尖與根部的流速可以不同。
        // 魚推開葉片（AQ-74）：同樣以靜止位置取樣擾動場，水平推力轉成繞根部的額外彎曲；
        // 根部附近不動，約兩成高度以上完全跟著推力，推開後隨擾動場衰減自然回彈。
        void PlantSwayWS(PlantInstance instance, float height01, inout float3 positionWS, inout float3 normalWS)
        {
            float3 rootWS = PlantRootWS(instance);
            float3 flow = SampleWaterFlow(positionWS);
            float3 push = SampleFishPush(positionWS);
            PlantApplySway(rootWS, height01, instance.data.y, _Time.y, flow, _SwayParams, positionWS, normalWS);
            float pushLength = length(push.xz);
            if (pushLength > 1e-4)
            {
                float3 axis = cross(float3(0.0, 1.0, 0.0), float3(push.x, 0.0, push.z) / pushLength);
                float angle = _AquaFishPushMin.w * saturate(pushLength) * smoothstep(0.0, 0.2, saturate(height01));
                positionWS = rootWS + PlantRotate(positionWS - rootWS, axis, angle);
                normalWS = PlantRotate(normalWS, axis, angle);
            }
        }
        ENDHLSL

        // ------------------------------------------------------------------
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex PlantVertex
            #pragma fragment PlantFragment

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _LIGHT_LAYERS
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "UnderwaterLighting.hlsl"
            #include "PlantLighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
                float2 uv0        : TEXCOORD0;
                float4 uv1        : TEXCOORD1;
                uint instanceID   : SV_InstanceID;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                half4  color      : TEXCOORD2;
                float2 uv0        : TEXCOORD3;
                float4 uv1        : TEXCOORD4;
                float  fogFactor  : TEXCOORD5;
            };

            Varyings PlantVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                PlantInstance instance = LoadPlantInstance(input.instanceID);
                float3 positionOS = PlantFadePosition(instance, input.positionOS.xyz);
                output.positionWS = PlantObjectToWorld(instance, positionOS);
                output.normalWS = PlantObjectToWorldDirection(instance, input.normalOS);
                PlantSwayWS(instance, input.uv1.x, output.positionWS, output.normalWS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                half3 tint = lerp(_TintA.rgb, _TintB.rgb, instance.data.x);
                half3 baseColor = input.color.rgb * tint * _BaseColor.rgb;
                // 褪色（AQ-131）：往偏黃的灰色靠，飽和度下降，像缺光缺肥的水草。
                half3 faded = dot(baseColor, half3(0.299, 0.587, 0.114)) * half3(1.12, 1.04, 0.62);
                output.color = half4(lerp(baseColor, faded, saturate(_PlantPale) * 0.6), input.color.a);
                output.uv0 = input.uv0;
                output.uv1 = input.uv1;
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 PlantFragment(Varyings input, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                float3 normalWS = normalize(input.normalWS);
                normalWS = isFrontFace ? normalWS : -normalWS;

                // 葉脈只在葉片上（uv1.z = 1）；反射時略亮、透射時較暗。
                half isLeaf = step(0.5, input.uv1.z);
                half vein = PlantVeinMask(input.uv0, _PlantStyle.x) * _VeinStrength * isLeaf;
                // 高度 AO：越靠根部越暗，草皮倍率較高（補償不投影）。
                half heightAO = lerp(1.0 - saturate(_HeightAO * _PlantStyle.y), 1.0, smoothstep(0.0, 0.8, input.uv1.x));
                half3 albedo = input.color.rgb * lerp(1.0, _VeinTint.rgb, vein);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo * heightAO;
                surfaceData.metallic = 0;
                surfaceData.smoothness = _Smoothness;
                surfaceData.occlusion = heightAO;
                surfaceData.alpha = 1;

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.fogCoord = input.fogFactor;
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                half3 transmitted;
                half4 color = PlantFragmentLighting(inputData, surfaceData, _TransmissionPower, transmitted);

                // 透射：葉片越薄（color.a 越小）透得越多，葉脈處較不透光。
                half thickness = input.color.a;
                half transmittance = (1.0 - thickness * _ThicknessInfluence) * (1.0 - vein * 0.7) * heightAO;
                // 透過來的光保留葉片本身的色相（開根號提高亮度而不改色相），再帶一點葉綠素的黃綠。
                half3 transmissionTint = sqrt(max(input.color.rgb, 0.0)) * _TransmissionColor.rgb;
                color.rgb += transmitted * transmissionTint * (transmittance * _TransmissionStrength * 0.5);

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
            #pragma target 4.5
            #pragma vertex ShadowVertex
            #pragma fragment ShadowFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 uv1        : TEXCOORD1;
                uint instanceID   : SV_InstanceID;
            };

            float4 ShadowVertex(Attributes input) : SV_POSITION
            {
                PlantInstance instance = LoadPlantInstance(input.instanceID);
                float3 positionWS = PlantObjectToWorld(instance, PlantFadePosition(instance, input.positionOS.xyz));
                float3 normalWS = PlantObjectToWorldDirection(instance, input.normalOS);
                PlantSwayWS(instance, input.uv1.x, positionWS, normalWS);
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
            #pragma target 4.5
            #pragma vertex DepthVertex
            #pragma fragment DepthFragment

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 uv1        : TEXCOORD1;
                uint instanceID   : SV_InstanceID;
            };

            float4 DepthVertex(Attributes input) : SV_POSITION
            {
                PlantInstance instance = LoadPlantInstance(input.instanceID);
                float3 positionWS = PlantObjectToWorld(instance, PlantFadePosition(instance, input.positionOS.xyz));
                float3 normalWS = float3(0, 1, 0);
                PlantSwayWS(instance, input.uv1.x, positionWS, normalWS);
                return TransformWorldToHClip(positionWS);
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
            #pragma target 4.5
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 uv1        : TEXCOORD1;
                uint instanceID   : SV_InstanceID;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
            };

            Varyings DepthNormalsVertex(Attributes input)
            {
                Varyings output;
                PlantInstance instance = LoadPlantInstance(input.instanceID);
                float3 positionWS = PlantObjectToWorld(instance, PlantFadePosition(instance, input.positionOS.xyz));
                float3 normalWS = PlantObjectToWorldDirection(instance, input.normalOS);
                PlantSwayWS(instance, input.uv1.x, positionWS, normalWS);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.normalWS = normalWS;
                return output;
            }

            half4 DepthNormalsFragment(Varyings input, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                float3 normalWS = NormalizeNormalPerPixel(input.normalWS);
                return half4(isFrontFace ? normalWS : -normalWS, 0.0);
            }
            ENDHLSL
        }
    }
}

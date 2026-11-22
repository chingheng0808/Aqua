// 魚體游動 shader：頂點動畫做身體正弦擺動。
//
// 相位由 C# 每幀累加後以 _Phase 傳入，shader 不使用 _Time ——
// 若寫成「時間 × 頻率」，頻率隨游速改變的瞬間乘積會跳值，尾巴會看得見地彈一下。
Shader "Aquarium/Fish Swim"
{
    Properties
    {
        [Header(Surface)]
        _BaseColor("Base Color", Color) = (0.72, 0.76, 0.80, 1)
        _Smoothness("Smoothness", Range(0, 1)) = 0.55
        _Metallic("Metallic", Range(0, 1)) = 0.1

        [Header(Guppy Textures)]
        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        _BaseAlphaCutoff("Texture Alpha Cutoff (0 = 不使用貼圖透明度)", Range(0, 1)) = 0
        [Normal] _NormalMap("Normal / Bump", 2D) = "bump" {}
        _AOMap("Ambient Occlusion", 2D) = "white" {}
        _GlossMap("Gloss", 2D) = "white" {}
        _NormalScale("Normal Strength", Range(0, 2)) = 1
        _AOStrength("AO Strength", Range(0, 1)) = 1
        _GlossStrength("Gloss Influence", Range(0, 1)) = 1

        [Header(Swim)]
        _Phase("Phase (由 C# 累加傳入)", Float) = 0
        _Amplitude("Amplitude (公尺)", Float) = 0.006
        _WaveLength("Wave Length (身體長度的倍數)", Float) = 1.0
        _TurnBend("Turn Bend (轉彎彎曲量)", Float) = 0
        _CurrentPose("Current Pose (俯仰、側傾弧度)", Vector) = (0,0,0,0)

        [Header(Body Mapping)]
        _HeadZ("Head Z (物件空間)", Float) = 0.0268
        _TailZ("Tail Z (物件空間)", Float) = -0.043
        _TailStart("Tail Start (振幅包絡飽和點)", Range(0.1, 1)) = 0.75

        [Header(Skin AQ90 FishAppearance)]
        _ScaleParams("Scales (x = 鱗片尺寸／體長, y = 法線強度)", Vector) = (0.03, 0, 0, 0)
        _IridescenceParams("Iridescence (x = 強度, y/z = 膜厚 nm, w = 用遮罩貼圖)", Vector) = (0, 250, 400, 0)
        _IridescenceBand("Iridescence Band (中心高度, 帶寬, 頭端, 尾端)", Vector) = (0.15, 0.25, 0.9, 0.2)
        _IridescenceMask("Iridescence Mask (R)", 2D) = "white" {}

        [Header(Pattern AQ95 FishAppearance)]
        _PatternColor0("Pattern 0 Color (a = 強度)", Color) = (0, 0, 0, 0)
        _PatternBand0("Pattern 0 Band (中心高度, 帶寬, 頭端, 尾端)", Vector) = (0, 0.5, 1, 0)
        _PatternColor1("Pattern 1 Color (a = 強度)", Color) = (0, 0, 0, 0)
        _PatternBand1("Pattern 1 Band (中心高度, 帶寬, 頭端, 尾端)", Vector) = (0, 0.5, 1, 0)
        _PatternColor2("Pattern 2 Color (a = 強度)", Color) = (0, 0, 0, 0)
        _PatternBand2("Pattern 2 Band (中心高度, 帶寬, 頭端, 尾端)", Vector) = (0, 0.5, 1, 0)
        _PatternSoftness("Pattern Softness (三條色帶的邊緣柔和寬度)", Vector) = (0.2, 0.2, 0.2, 0)
        _SpotColor("Spot Color (a = 強度)", Color) = (0, 0, 0, 0)
        _SpotParams("Spots (格距／體長, 出現比例, 半徑／格距, 種子)", Vector) = (0.08, 0.5, 0.3, 0)
        _SpotRegion("Spot Region (中心高度, 帶寬, 頭端, 尾端)", Vector) = (0, 1.5, 0.9, 0.1)

        [Header(Fins and Eyes AQ91 FishAppearance)]
        _FishMaskMode("Fish Mask Mode (1 = 讀 UV2.x 魚鰭遮罩，由 FishMotor 依網格設定)", Float) = 0
        _FinTransmission("Fin Transmission", Color) = (1, 0.85, 0.7, 1)
        _FinParams("Fins (x = 不透明度：越低越暗、透光越明顯, y = 背光透射強度)", Vector) = (0.55, 1.2, 0, 0)
        _EyeParams("Eye (x = 光滑度, y = 濕潤高光, z = 半徑／體長，0 = 不畫)", Vector) = (0.95, 1.5, 0, 0)
        _EyePosition("Eye Position (沿身體, 高度)", Vector) = (0.88, 0.35, 0, 0)
        _IrisColor("Iris Color", Color) = (0.75, 0.78, 0.8, 1)

        [Header(Health AQ113 FishHealth)]
        _Health("Health (1 = 健康；越低體色越淡、虹彩越弱，由 FishSchool 每幀寫入)", Range(0, 1)) = 1

        [Header(Individual AQ146 FishIndividual)]
        _Individual("Individual Color (色相弧度, 飽和度倍率, 明度倍率, 花紋位移；由 FishMotor 寫入)", Vector) = (0, 1, 1, 0)
        _Individual2("Individual Shape (花紋寬度倍率, 魚鰭延伸, 體長倍率, 斑點種子偏移)", Vector) = (1, 0, 1, 0)
        _FinRootZ("Fin Root Z (身體後端；之後的尾鰭沿長軸延伸，由 FishMotor 依網格設定)", Float) = -100
        _FishKitDeform("Fish Kit Independent Fin Motion", Float) = 0
        _FishKitEnvelope("Fish Kit Body Envelope (xyz) and Fin Trail (w)", Vector) = (0.015, -0.07, 0.16, 0)
        _FishKitFinPose("Fish Kit Fin Pose (rest, stroke, sway, fold)", Vector) = (0.08, 0.12, 0.065, 0.15)
        _FishKitStyle("Fish Kit Style (ripple, flag, eye, asymmetry)", Vector) = (0.008, 0.012, 1, 0.06)
        _FishKitSteering("Fish Kit Fin Steering", Float) = 0.14
        _RigidFront("Rigid Front (從頭部算起不擺動的比例，AQ-149 由 FishMotor 依物種寫入)", Range(0, 0.9)) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }

        // ------------------------------------------------------------------
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "FishDeform.hlsl"
        #include "FishKitDeform.hlsl"
        #include "FishSkin.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half _Smoothness;
            half _Metallic;
            half _NormalScale;
            half _AOStrength;
            half _GlossStrength;
            float _HeadZ;
            float _TailZ;
            float _TailStart;
            float4 _ScaleParams;
            float4 _IridescenceParams;
            float4 _IridescenceBand;
            half4 _PatternColor0;
            float4 _PatternBand0;
            half4 _PatternColor1;
            float4 _PatternBand1;
            half4 _PatternColor2;
            float4 _PatternBand2;
            float4 _PatternSoftness;
            half4 _SpotColor;
            float4 _SpotParams;
            float4 _SpotRegion;
            float _BaseAlphaCutoff;
            half4 _FinTransmission;
            float4 _FinParams;
            float4 _EyeParams;
            float4 _EyePosition;
            half4 _IrisColor;
            float _FishKitDeform;
        CBUFFER_END

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        TEXTURE2D(_NormalMap);
        SAMPLER(sampler_NormalMap);
        TEXTURE2D(_AOMap);
        SAMPLER(sampler_AOMap);
        TEXTURE2D(_GlossMap);
        SAMPLER(sampler_GlossMap);
        TEXTURE2D(_IridescenceMask);
        SAMPLER(sampler_IridescenceMask);

        // 外部魚圖集的透明邊界；預設關閉，既有不透明貼圖維持原行為。
        void FishClipTextureAlpha(float2 uv)
        {
            if (_BaseAlphaCutoff > 0.0)
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).a - _BaseAlphaCutoff);
        }

        // 逐實例參數：階段 2 大量的魚各自有不同的相位，才不會整群同步擺尾
        UNITY_INSTANCING_BUFFER_START(PerInstance)
            UNITY_DEFINE_INSTANCED_PROP(float, _Phase)
            UNITY_DEFINE_INSTANCED_PROP(float, _Amplitude)
            UNITY_DEFINE_INSTANCED_PROP(float, _TurnBend)
            UNITY_DEFINE_INSTANCED_PROP(float4, _CurrentPose)
            UNITY_DEFINE_INSTANCED_PROP(float4, _FishKitMotion)
            UNITY_DEFINE_INSTANCED_PROP(float4, _FishKitFinPose)
            UNITY_DEFINE_INSTANCED_PROP(float4, _FishKitStyle)
            UNITY_DEFINE_INSTANCED_PROP(float, _Health)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Individual)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Individual2)
            UNITY_DEFINE_INSTANCED_PROP(float, _FishMaskMode)
            UNITY_DEFINE_INSTANCED_PROP(float, _FinRootZ)
            UNITY_DEFINE_INSTANCED_PROP(float, _RigidFront)
            UNITY_DEFINE_INSTANCED_PROP(float, _WaveLength)
            UNITY_DEFINE_INSTANCED_PROP(float4, _FishKitEnvelope)
            UNITY_DEFINE_INSTANCED_PROP(float, _FishKitSteering)
        UNITY_INSTANCING_BUFFER_END(PerInstance)

        // C# MPB 中的全部逐魚與動畫數值都必須走同一份 instancing 合約；Forward、鰭、深度與陰影共用。
        // 外觀與貼圖由 FishRenderMaterialCache 寫入共用材質，不放進 MPB。
        #define _Health UNITY_ACCESS_INSTANCED_PROP(PerInstance, _Health)
        #define _Individual UNITY_ACCESS_INSTANCED_PROP(PerInstance, _Individual)
        #define _Individual2 UNITY_ACCESS_INSTANCED_PROP(PerInstance, _Individual2)
        #define _FishMaskMode UNITY_ACCESS_INSTANCED_PROP(PerInstance, _FishMaskMode)
        #define _FinRootZ UNITY_ACCESS_INSTANCED_PROP(PerInstance, _FinRootZ)
        #define _RigidFront UNITY_ACCESS_INSTANCED_PROP(PerInstance, _RigidFront)
        #define _WaveLength UNITY_ACCESS_INSTANCED_PROP(PerInstance, _WaveLength)
        #define _FishKitEnvelope UNITY_ACCESS_INSTANCED_PROP(PerInstance, _FishKitEnvelope)
        #define _FishKitSteering UNITY_ACCESS_INSTANCED_PROP(PerInstance, _FishKitSteering)

        // 三個 pass 共用的入口，確保位移完全一致
        // finMask：UV2.x 魚鰭遮罩（沒有遮罩的網格傳 0）。個體差異（AQ-146）：
        // 擺動前在靜止姿態延伸魚鰭；擺動與水流姿態之後整體乘上體長倍率，擺幅與身體一起縮放。
        void DeformVertex(inout float3 positionOS, inout float3 normalOS, inout float4 tangentOS, float finMask, float4 kitRig, float4 kitPivot, float2 kitFlutter)
        {
            positionOS = FishFinStretch(positionOS, finMask, _Individual2.y, _FinRootZ);
            if (_FishKitDeform > 0.5)
                ApplyFishKitDeform(positionOS, normalOS, tangentOS, kitRig, kitPivot, kitFlutter,
                    UNITY_ACCESS_INSTANCED_PROP(PerInstance, _Phase),
                    UNITY_ACCESS_INSTANCED_PROP(PerInstance, _Amplitude),
                    _WaveLength, _HeadZ, _TailZ,
                    UNITY_ACCESS_INSTANCED_PROP(PerInstance, _FishKitMotion), _FishKitEnvelope,
                    UNITY_ACCESS_INSTANCED_PROP(PerInstance, _FishKitFinPose),
                    UNITY_ACCESS_INSTANCED_PROP(PerInstance, _FishKitStyle), _FishKitSteering);
            else ApplyFishDeform(
                positionOS, normalOS, tangentOS,
                UNITY_ACCESS_INSTANCED_PROP(PerInstance, _Phase),
                UNITY_ACCESS_INSTANCED_PROP(PerInstance, _Amplitude),
                _WaveLength, _HeadZ, _TailZ, _TailStart, _RigidFront);
            float4 currentPose = UNITY_ACCESS_INSTANCED_PROP(PerInstance, _CurrentPose);
            ApplyFishTurnArc(positionOS, normalOS, tangentOS,
                UNITY_ACCESS_INSTANCED_PROP(PerInstance, _TurnBend), currentPose.z, _HeadZ, _TailZ, _RigidFront);
            ApplyFishCurrentPose(positionOS, normalOS, tangentOS, currentPose.xy);
            positionOS *= _Individual2.z;
        }
        ENDHLSL

        // ------------------------------------------------------------------
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            // 魚鰭是薄片幾何，兩面都必須可見；否則從另一側看會像缺少貼圖或尾鰭消失。
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FishForwardVertex
            #pragma fragment FishForwardFragment

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            // URP 6.1 起 _FORWARD_PLUS 已淘汰，改用 _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ DEBUG_DISPLAY
            #pragma multi_compile_instancing

            #include "FishForward.hlsl"
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // 魚鰭（AQ-94）：由 FishFinFeature 在不透明物件之後、深度複製之前以透明排序繪製。
        // 寫入深度：景深讀得到對焦中的魚鰭，不會把鰭當成背景而模糊。
        Pass
        {
            Name "FishFin"
            Tags { "LightMode" = "AquaFishFin" }

            Cull Off
            ZWrite On
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FishForwardVertex
            #pragma fragment FishFinFragment

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            // URP 6.1 起 _FORWARD_PLUS 已淘汰，改用 _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ DEBUG_DISPLAY
            #pragma multi_compile_instancing

            #include "FishForward.hlsl"
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // 魚鰭深度（AQ-94）：FishFinFeature 把魚鰭補進 _CameraDepthTexture，
        // 不論 URP 在魚鰭 pass 之前或之後複製深度，景深都讀得到魚鰭。
        Pass
        {
            Name "FishFinDepth"
            Tags { "LightMode" = "AquaFishFinDepth" }

            ZWrite On
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex FishMaskedDepthVertex
            #pragma fragment FishFinDepthFragment
            #pragma multi_compile_instancing
            #include "FishDepth.hlsl"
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
            Cull Off

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex FishShadowVertex
            #pragma fragment FishShadowFragment
            #pragma multi_compile_instancing
            // 水族燈是 Spot Light；少了這個關鍵字，魚不會對點/聚光燈投射陰影
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 masks      : TEXCOORD1;
                float2 uv         : TEXCOORD0;
                float4 kitRig : TEXCOORD2;
                float4 kitPivot : TEXCOORD3;
                float2 kitFlutter : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings FishShadowVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);

                float3 positionOS = input.positionOS.xyz;
                float3 normalOS = input.normalOS;
                float4 tangentOS = input.tangentOS;
                DeformVertex(positionOS, normalOS, tangentOS, _FishMaskMode > 0.5 ? saturate(input.masks.x) : 0.0, input.kitRig, input.kitPivot, input.kitFlutter);

                float3 positionWS = TransformObjectToWorld(positionOS);
                float3 normalWS = TransformObjectToWorldNormal(normalOS);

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

                output.positionCS = positionCS;
                output.uv = input.uv;
                return output;
            }

            half4 FishShadowFragment(Varyings input) : SV_Target
            {
                FishClipTextureAlpha(input.uv);
                return 0;
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex FishMaskedDepthVertex
            #pragma fragment FishBodyDepthFragment
            #pragma multi_compile_instancing
            // 身體的深度，裁掉魚鰭（AQ-94）：魚鰭在透明 pass 自己寫深度，
            // 深度預通道若留著魚鰭，鰭後面的景物會被擋掉，透明的鰭只會疊在空白上。
            #include "FishDepth.hlsl"
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}

Shader "Aquarium/Food Flakes"
{
    // 飼料片：與水中微粒共用頂點與光照（WaterParticlesCore.hlsl），但以自訂 LightMode 在水面之後繪製。
    // 水面（WaterSurfacePass）以 Blend One Zero 覆寫顏色並寫入深度，在它之前畫的粒子會被蓋掉；
    // 漂在水面下 2 mm 的飼料因此看不見（2026-11-21 實測）。UnderwaterAbsorptionFeature 在水面之後畫這個 pass。
    Properties
    {
        _LightGain("受光增益", Range(0, 4)) = 1.2
        _SoftDistance("交界淡出距離", Float) = 0.001
        _FlakeAmbient("環境光", Range(0, 1)) = 0.35
        _DepthNudge("往鏡頭推的深度（公尺）", Float) = 0.004
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Name "FoodFlakes"
            Tags { "LightMode"="AquaFoodFlakes" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #define FOOD_FLAKES 1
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
                float _FlakeAmbient;
                float _DepthNudge;
            CBUFFER_END
            #include "WaterParticlesCore.hlsl"
            ENDHLSL
        }
    }
}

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
            #include "WaterParticlesCore.hlsl"
            ENDHLSL
        }
    }
}

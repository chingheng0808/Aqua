// RG底砂512與體積光256各自烘焙，保留各自時間與銳利度。
Shader "Hidden/Aquarium/CausticsBake"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off
        HLSLINCLUDE
        #pragma vertex Vert
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Caustics.hlsl"
        float4 BakeFragment(Varyings input) : SV_Target
        {
            float time = _Time.y * _AquaCausticsParams0.z;
            float width = max(_AquaCausticsParams1.z, 1e-3);
            float2 p = input.texcoord * AQUA_CAUSTICS_TILE;
            return float4(AquaCausticsLayer(p,time,width,_AquaCausticsParams1.y,AQUA_CAUSTICS_TILE),
                AquaCausticsLayer(p,time*1.13,width,_AquaCausticsParams1.y,AQUA_CAUSTICS_TILE),0,0);
        }
        float4 BakeVolume(Varyings input) : SV_Target
        {
            float time = _Time.y * _AquaCausticsParams0.z * .5;
            float width = max(_AquaCausticsParams1.z,.01);
            float sharpness = max(_AquaCausticsParams1.y*.5,.5);
            float2 p = input.texcoord * AQUA_CAUSTICS_TILE;
            return float4(AquaCausticsLayer(p,time,width,sharpness,AQUA_CAUSTICS_TILE),
                AquaCausticsLayer(p,time*1.13,width,sharpness,AQUA_CAUSTICS_TILE),0,0);
        }
        ENDHLSL
        Pass
        {
            Name "CausticsBake"
            HLSLPROGRAM
            #pragma fragment BakeFragment
            ENDHLSL
        }
        Pass
        {
            Name "VolumetricPatternBake"
            HLSLPROGRAM
            #pragma fragment BakeVolume
            ENDHLSL
        }
    }
}

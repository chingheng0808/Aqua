// 焦散貼圖烘焙（AQ-73）：由 WaterGlobalsPass 每幀畫一次全螢幕三角形到可平鋪的 RG 貼圖。
// R = 第一層、G = 第二層（時間 × 1.13），皆不含捲動；取樣端（AquaCausticsPatternBaked）再套捲動與旋轉。
Shader "Hidden/Aquarium/CausticsBake"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        Pass
        {
            Name "CausticsBake"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment BakeFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Caustics.hlsl"

            float2 BakeFragment(Varyings input) : SV_Target
            {
                float time = _Time.y * _AquaCausticsParams0.z;
                float width = max(_AquaCausticsParams1.z, 1e-3);
                float sharpness = _AquaCausticsParams1.y;
                float2 p = input.texcoord * AQUA_CAUSTICS_TILE;
                float a = AquaCausticsLayer(p, time, width, sharpness, AQUA_CAUSTICS_TILE);
                float b = AquaCausticsLayer(p, time * 1.13, width, sharpness, AQUA_CAUSTICS_TILE);
                return float2(a, b);
            }
            ENDHLSL
        }
    }
}

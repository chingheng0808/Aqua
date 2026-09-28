Shader "Aquarium/Backdrop"
{
    Properties
    {
        [HDR] _BottomColor("Bottom Color", Color) = (0.8,0.9,1,1)
        [HDR] _TopColor("Top Color", Color) = (0.22,0.42,0.6,1)
        _Brightness("Brightness", Float) = 0.8
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "Backdrop"
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _BottomColor;
                float4 _TopColor;
                float _Brightness;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                float gradient = smoothstep(0, 1, input.uv.y);
                float edge = 1 - 0.15 * pow(abs(input.uv.x * 2 - 1), 2);
                return half4(lerp(_BottomColor.rgb, _TopColor.rgb, gradient) * _Brightness * edge, 1);
            }
            ENDHLSL
        }
    }
}

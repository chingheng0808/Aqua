// 桌面背景快照的顏色校正（WallpaperSceneExport）：模式 0 畫出分組 ID，模式 1 重現原生背景的著色
// （灰階頂點色 × 貼圖平均 × 固定方向光，再取 0.7 次方，與 Aquarium.metal 的 surface 相同），兩者寫入線性 RT 讀回原始數值。
Shader "Hidden/MyAqua/WallpaperCalibration"
{
    Properties
    {
        _Id ("Group ID", Vector) = (0, 0, 0, 1)
        _TextureMean ("Texture Mean", Vector) = (1, 1, 1, 1)
        _VertexColor ("Use Vertex Color", Float) = 1
        _Mode ("Mode", Float) = 0
    }
    SubShader
    {
        Pass
        {
            ZWrite On
            ZTest LEqual
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 _Id, _TextureMean;
            float _VertexColor, _Mode;

            struct Attributes { float4 vertex : POSITION; float3 normal : NORMAL; float4 color : COLOR; };
            struct Varyings { float4 position : SV_POSITION; float3 normal : TEXCOORD0; float4 color : COLOR; };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.normal = UnityObjectToWorldNormal(input.normal);
                output.color = lerp(float4(1, 1, 1, 1), input.color, _VertexColor);
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                if (_Mode < 0.5) return _Id;
                float luminance = dot(input.color.rgb, float3(0.2126, 0.7152, 0.0722));
                float light = 0.4 + 0.6 * max(dot(normalize(input.normal), normalize(float3(-0.3, 0.9, -0.4))), 0.0);
                return float4(pow(max(luminance * _TextureMean.rgb * light, 0.0), 0.7), 1);
            }
            ENDCG
        }
    }
}

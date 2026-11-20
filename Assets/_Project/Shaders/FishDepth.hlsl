#ifndef AQUARIUM_FISH_DEPTH_INCLUDED
#define AQUARIUM_FISH_DEPTH_INCLUDED

// 魚的深度 pass（AQ-94）：依 UV2.x 的魚鰭遮罩分成身體與魚鰭兩份，與前向著色的裁切門檻（0.5）一致。
// 使用前需先 include FishSwim.shader 的 HLSLINCLUDE（CBUFFER、DeformVertex）。

struct FishDepthAttributes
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

struct FishDepthVaryings
{
    float4 positionCS : SV_POSITION;
    float  finMask    : TEXCOORD0;
    float2 uv         : TEXCOORD1;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

FishDepthVaryings FishMaskedDepthVertex(FishDepthAttributes input)
{
    FishDepthVaryings output = (FishDepthVaryings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);

    float3 positionOS = input.positionOS.xyz;
    float3 normalOS = input.normalOS;
    float4 tangentOS = input.tangentOS;
    output.finMask = _FishMaskMode > 0.5 ? saturate(input.masks.x) : 0.0;
    DeformVertex(positionOS, normalOS, tangentOS, output.finMask, input.kitRig, input.kitPivot, input.kitFlutter);

    output.positionCS = TransformObjectToHClip(positionOS);
    output.uv = input.uv;
    return output;
}

half4 FishBodyDepthFragment(FishDepthVaryings input) : SV_Target
{
    clip(0.5 - input.finMask);
    FishClipTextureAlpha(input.uv);
    return 0;
}

half4 FishFinDepthFragment(FishDepthVaryings input) : SV_Target
{
    clip(input.finMask - 0.5);
    FishClipTextureAlpha(input.uv);
    return 0;
}

#endif

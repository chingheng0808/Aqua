// 全螢幕水中吸收（AQ-27）。由 UnderwaterAbsorptionFeature 以 Blitter 繪製，不直接指派給材質。
//
// 對每個像素：由深度重建世界座標 → 攝影機射線與水體 AABB 求交 → 水中路徑長度 →
// RGB 分別做 Beer-Lambert 衰減並混入散射色。
Shader "Hidden/Aquarium/UnderwaterAbsorption"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off

        Pass
        {
            Name "UnderwaterAbsorption"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "WaterOptics.hlsl"

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half4 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);

                float rawDepth = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                    bool isFar = rawDepth <= 0.0;
                    float deviceDepth = rawDepth;
                #else
                    bool isFar = rawDepth >= 1.0;
                    float deviceDepth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, rawDepth);
                #endif

                float3 positionWS = ComputeWorldSpacePosition(uv, deviceDepth, UNITY_MATRIX_I_VP);
                float3 toSurface = positionWS - _WorldSpaceCameraPos;
                float sceneDistance = length(toSurface);
                float3 rayDirection = toSurface / max(sceneDistance, 1e-6);
                // 背景（沒有不透明物件）時射線可以穿過整個水體。
                sceneDistance = isFar ? 1e6 : sceneDistance;

                float pathLength = AquaWaterPathLength(_WorldSpaceCameraPos, rayDirection, sceneDistance);
                color.rgb = AquaApplyWater(color.rgb, pathLength);
                return color;
            }
            ENDHLSL
        }
    }
}

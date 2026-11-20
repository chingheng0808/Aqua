// 丁達爾光束（AQ-34）：低解析度水體 ray-march，深度雙邊上採樣。
Shader "Hidden/Aquarium/UnderwaterVolumetric"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off

        HLSLINCLUDE
        #pragma target 3.5
        #pragma vertex Vert
        #pragma multi_compile _ _ADDITIONAL_LIGHTS
        #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
        #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
        #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH

        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"
        #include "WaterOptics.hlsl"
        #include "Caustics.hlsl"

        TEXTURE2D_X(_AquaVolumeLowRes);
        float4 _AquaVolumeLowResTexelSize;
        float4 _AquaVolumetricParams; // 強度、步數、水深消散、雙邊深度權重
        float4 _AquaVolumetricParams1; // x 漣漪條紋對比, y 條紋尺度倍數, z 使用預烘圖案

        float SceneDistance(float2 uv, out float eyeDepth)
        {
            float rawDepth = SampleSceneDepth(uv);
            #if UNITY_REVERSED_Z
                bool farPixel = rawDepth <= 0.0;
                float deviceDepth = rawDepth;
            #else
                bool farPixel = rawDepth >= 1.0;
                float deviceDepth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, rawDepth);
            #endif
            float3 sceneWS = ComputeWorldSpacePosition(uv, deviceDepth, UNITY_MATRIX_I_VP);
            eyeDepth = farPixel ? 1e4 : LinearEyeDepth(rawDepth, _ZBufferParams);
            return farPixel ? 1e4 : distance(sceneWS, _WorldSpaceCameraPos);
        }

        half4 Raymarch(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float2 uv = input.texcoord;
            float eyeDepth;
            float sceneDistance = SceneDistance(uv, eyeDepth);
            #if UNITY_REVERSED_Z
                float farDeviceDepth = 0.001;
            #else
                float farDeviceDepth = 0.999;
            #endif
            float3 farWS = ComputeWorldSpacePosition(uv, farDeviceDepth, UNITY_MATRIX_I_VP);
            float3 directionWS = normalize(farWS - _WorldSpaceCameraPos);
            float2 interval = AquaRayBoxIntersect(_WorldSpaceCameraPos, directionWS,
                _AquaWaterBoundsMin, _AquaWaterBoundsMax);
            float enter = max(interval.x, 0.0);
            float exit = min(interval.y, sceneDistance);
            float pathLength = max(exit - enter, 0.0);
            if (pathLength <= 1e-4 || _AquaVolumetricParams.x <= 0.0)
                return half4(0, 0, 0, eyeDepth);

            int stepCount = clamp((int)_AquaVolumetricParams.y, 4, 16);
            float stepLength = pathLength / stepCount;
            // 每個像素錯開起始位置，可打散低步數造成的條紋。
            // 用 interleaved gradient noise 而非 sin 雜湊：相鄰像素的偏移分佈均勻，
            // 上採樣的雙線性內插會把它平均掉；白雜訊則會留下明顯的顆粒。
            float jitter = InterleavedGradientNoise(input.positionCS.xy, 0);
            half3 accumulated = 0;

            // 漣漪條紋：每一步都取樣正上方水面的焦散圖案（燈在正上方，垂直投影即可），
            // 同一個 XZ 的整根光柱明暗一致，看起來就是從水面垂下、會晃動的光條。
            // 尺度放大數倍：視線橫越水體時會穿過好幾個細胞，細紋會被平均掉。
            float rippleContrast = saturate(_AquaVolumetricParams1.x);
            float rippleScale = max(_AquaCausticsParams0.y, 0.01) * max(_AquaVolumetricParams1.y, 1.0);
            float rippleTime = _Time.y * _AquaCausticsParams0.z * 0.5;
            float rippleWidth = max(_AquaCausticsParams1.z, 0.01);
            float rippleSharpness = max(_AquaCausticsParams1.y * 0.5, 0.5);

            [loop]
            for (int step = 0; step < 16; step++)
            {
                if (step >= stepCount) break;
                float distanceAlongRay = enter + (step + jitter) * stepLength;
                float3 positionWS = _WorldSpaceCameraPos + directionWS * distanceAlongRay;
                float waterDepth = max(_AquaWaterBoundsMax.y - positionWS.y, 0.0);
                float depthFade = exp(-waterDepth * _AquaVolumetricParams.z);
                float ripple = rippleContrast > 0.0
                    ? (_AquaVolumetricParams1.z > 0.5
                        ? AquaVolumetricPatternBaked(positionWS.xz / rippleScale, rippleTime)
                        : AquaCausticsPattern(positionWS.xz / rippleScale, rippleTime, rippleWidth, rippleSharpness))
                    : 0.35;
                // 與底砂焦散相同的「重新分配」係數：平均約 1，亮條 > 1、暗處 < 1。
                float rippleModulation = lerp(1.0, 0.35 + ripple * 2.6, rippleContrast);

                InputData inputData = (InputData)0;
                inputData.positionWS = positionWS;
                inputData.normalizedScreenSpaceUV = uv;
                half3 lighting = 0;
                #if defined(_ADDITIONAL_LIGHTS)
                uint lightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(lightCount)
                    Light light = GetAdditionalLight(lightIndex, positionWS, half4(1, 1, 1, 1));
                    float forwardScatter = 0.7 + 0.3 * pow(saturate(dot(-directionWS, light.direction)), 4.0);
                    lighting += light.color * light.distanceAttenuation * light.shadowAttenuation * forwardScatter;
                LIGHT_LOOP_END
                #endif

                // Beer 衰減讓離攝影機較遠的光束逐漸融入水色。
                float transmission = exp(-dot(_AquaWaterAbsorption, float3(0.25, 0.5, 0.25))
                    * (distanceAlongRay - enter));
                accumulated += lighting * (stepLength * depthFade * transmission * rippleModulation);
            }

            accumulated *= _AquaVolumetricParams.x;
            return half4(accumulated, eyeDepth);
        }

        // 以 full-res depth 對周圍 4×4 個 quarter-res sample 加權，避免魚與缸邊漏光。
        // 空間權重用半徑 1.5 texel 的帳篷濾波：比 2×2 雙線性寬，順便抹平 ray-march jitter 的雜訊紋理。
        half4 Composite(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            float2 uv = input.texcoord;
            half4 baseColor = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);
            float centerEyeDepth;
            SceneDistance(uv, centerEyeDepth);

            float2 pixel = uv * _AquaVolumeLowResTexelSize.zw - 0.5;
            float2 basePixel = floor(pixel);
            half3 sum = 0;
            float totalWeight = 0;
            [unroll]
            for (int y = -1; y <= 2; y++)
            {
                [unroll]
                for (int x = -1; x <= 2; x++)
                {
                    float2 samplePixel = basePixel + float2(x, y);
                    float2 sampleUV = (samplePixel + 0.5) * _AquaVolumeLowResTexelSize.xy;
                    half4 sampleValue = SAMPLE_TEXTURE2D_X_LOD(_AquaVolumeLowRes, sampler_PointClamp,
                        saturate(sampleUV), 0);
                    float2 offset = abs(samplePixel - pixel);
                    float spatial = max(1.5 - offset.x, 0.0) * max(1.5 - offset.y, 0.0);
                    float depthWeight = exp(-abs(sampleValue.a - centerEyeDepth) * _AquaVolumetricParams.w);
                    float weight = spatial * depthWeight + 1e-4;
                    sum += sampleValue.rgb * weight;
                    totalWeight += weight;
                }
            }
            baseColor.rgb += sum / max(totalWeight, 1e-4);
            return baseColor;
        }
        ENDHLSL

        Pass
        {
            Name "QuarterResRaymarch"
            HLSLPROGRAM
            #pragma fragment Raymarch
            ENDHLSL
        }

        Pass
        {
            Name "BilateralUpsample"
            HLSLPROGRAM
            #pragma fragment Composite
            ENDHLSL
        }
    }
}

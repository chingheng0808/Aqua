// 水面基本光學（AQ-30）：程序化漣漪、菲涅耳反射與 Snell 折射；水下全反射（AQ-31）。
//
// 由 UnderwaterAbsorptionFeature 的 WaterSurfacePass 在 CopyColor 之前繪製（LightMode = AquaWaterSurface），
// 不走 URP 的透明 pass。背景從 _AquaSceneColor（繪製前的場景複本）取樣，
// 之後產生的 _CameraOpaqueTexture 就含有水面，玻璃折射取到的背景才正確。
Shader "Aquarium/WaterSurface"
{
    Properties
    {
        [HDR] _ReflectionColor("Reflection Tint / Fallback", Color) = (0.035, 0.09, 0.12, 1)
        _ReflectionStrength("Reflection Strength", Range(0, 2)) = 1
        _Smoothness("Reflection Smoothness", Range(0, 1)) = 0.9
        _RippleScale("Ripple Frequency (1/m)", Range(1, 40)) = 13
        _RippleStrength("Ripple Slope", Range(0, 0.4)) = 0.08
        _RippleSpeed("Ripple Speed", Range(0, 3)) = 0.55
        _RefractionStrength("Refraction Strength", Range(0, 1)) = 0.55
        _HighlightStrength("Light Glint Strength", Range(0, 3)) = 0.5
        _SSRMaxDistance("Underwater Reflection Distance (m)", Range(0.1, 1.5)) = 0.7
        _SSRThickness("Reflection Hit Thickness (m)", Range(0.005, 0.5)) = 0.35
        _SSRSteps("Reflection Steps", Range(8, 32)) = 32
        _SSRFrontTolerance("Reflection Front Tolerance (m)", Range(0, 0.1)) = 0.02
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-10" }
        Pass
        {
            Name "WaterSurface"
            // 自訂 LightMode：只由 WaterSurfacePass 繪製，URP 的透明 pass 不會再畫一次。
            Tags { "LightMode" = "AquaWaterSurface" }
            Cull Off
            // 寫入深度：之後位於水面後方的透明物件（例如從上方看到的後玻璃）會被擋住。
            ZWrite On
            ZTest LEqual
            Blend One Zero

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "WaterOptics.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ReflectionColor;
                half _ReflectionStrength;
                half _Smoothness;
                float _RippleScale;
                float _RippleStrength;
                float _RippleSpeed;
                float _RefractionStrength;
                half _HighlightStrength;
                float _SSRMaxDistance;
                float _SSRThickness;
                float _SSRSteps;
                float _SSRFrontTolerance;
            CBUFFER_END

            // WaterSurfacePass 在繪製前複製的場景色（已含水中吸收與體積光）。
            TEXTURE2D_X(_AquaSceneColor);

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                return output;
            }

            // 單一方向波的斜率：高度 sin(dot(q, d)·k + phase)/k 的梯度，振幅以斜率計。
            float2 RippleWave(float2 q, float2 direction, float frequency, float phase, float amplitude)
            {
                return direction * (cos(dot(q, direction) * frequency + phase) * amplitude);
            }

            // 漣漪斜率（AQ-48）。
            // 舊版只有四組固定方向的正弦波，波峰是等距平行直線；斜看水面時相鄰像素列的法線
            // 整齊交替，水下鏡像呈規則的百葉窗條紋。改為：
            // ① 低頻、緩慢流動的 domain warp 扭曲取樣座標，波峰彎曲，條紋間距沿水平方向變化；
            // ② 另加兩組頻率與原有各組不成整數比的波，打破週期。
            // 整體斜率的均方根乘上 0.96，與舊版相同，正視時的漣漪強度不變。
            float2 RippleGradient(float2 xz, float time)
            {
                float2 p = xz * _RippleScale;
                float2 warp = float2(
                    sin(dot(p, float2(0.37, 0.93)) * 1.7 + time * 0.23),
                    sin(dot(p, float2(-0.81, 0.59)) * 1.3 - time * 0.19)) * 0.35;
                float2 q = p + warp;
                float2 g = 0;
                g += RippleWave(q, normalize(float2(1.0, 0.32)), 6.2831853, time * 1.1, 1.0);
                g += RippleWave(q, normalize(float2(-0.38, 1.0)), 8.7964594, -time * 1.4, 0.65);
                g += RippleWave(q, normalize(float2(0.8, -0.6)), 12.566371, time * 0.8, 0.35);
                g += RippleWave(q, normalize(float2(-0.7, -0.71)), 17.592919, -time * 1.7, 0.18);
                g += RippleWave(q, normalize(float2(0.23, -0.97)), 10.93, time * 1.25, 0.28);
                g += RippleWave(q, normalize(float2(-0.96, -0.28)), 15.07, -time * 0.95, 0.22);
                return g * (_RippleStrength * 0.96);
            }

            float2 ProjectUV(float3 positionWS)
            {
                float4 clip = TransformWorldToHClip(positionWS);
                return ComputeScreenPos(clip).xy / max(clip.w, 1e-4);
            }

            // 迴圈內也會呼叫，一律明確指定 LOD，避免非均勻流程中的隱式微分。
            half3 SampleSceneCopy(float2 uv)
            {
                return SAMPLE_TEXTURE2D_X_LOD(_AquaSceneColor, sampler_LinearClamp,
                    UnityStereoTransformScreenSpaceTex(uv), 0).rgb;
            }

            bool InsideWater(float3 positionWS, float epsilon)
            {
                return all(positionWS >= _AquaWaterBoundsMin - epsilon)
                    && all(positionWS <= _AquaWaterBoundsMax + epsilon);
            }

            // 由 opaque depth 重建該螢幕位置的世界座標；背景（沒有物件）時 hasDepth = false。
            float3 SceneWorldPosition(float2 uv, out bool hasDepth)
            {
                float rawDepth = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                    hasDepth = rawDepth > 0.0;
                    float deviceDepth = rawDepth;
                #else
                    hasDepth = rawDepth < 1.0;
                    float deviceDepth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, rawDepth);
                #endif
                return ComputeWorldSpacePosition(uv, deviceDepth, UNITY_MATRIX_I_VP);
            }

            // 水下全反射的鏡像內容：只讀既有的場景色與深度，不建立第二台攝影機。
            //
            // 位置一律沿「平面鏡」方向（水平面反射）求，漣漪只在最後做小幅螢幕偏移。
            // 若直接沿漣漪法線的反射方向走，射線在半公尺外的落點會隨法線劇烈跳動，
            // 倒影會碎成一圈圈的輪廓，而不是隨波晃動的鏡像。
            // 沿鏡射射線取樣一點：回傳是否仍在畫面內；depthDelta = 射線深度 − 場景深度（> 0 表示已走到表面後方）。
            bool ProbeReflection(float3 originWS, float3 directionWS, float distance,
                out float2 uv, out float depthDelta, out bool sceneInWater)
            {
                float3 rayPosition = originWS + directionWS * distance;
                float4 clip = TransformWorldToHClip(rayPosition);
                uv = 0;
                depthDelta = -1e4;
                sceneInWater = false;
                if (clip.w <= 0.0) return false;
                uv = ComputeScreenPos(clip).xy / clip.w;
                if (any(uv <= 0.001) || any(uv >= 0.999)) return false;
                bool hasDepth;
                float3 sceneWS = SceneWorldPosition(uv, hasDepth);
                if (!hasDepth) return true;
                depthDelta = -TransformWorldToView(rayPosition).z + TransformWorldToView(sceneWS).z;
                // 只接受水體內的魚或底砂；室內牆面不能出現在水下鏡面。
                sceneInWater = InsideWater(sceneWS, 0.02);
                return true;
            }

            half3 TraceUnderwaterReflection(float3 originWS, float3 incident, float2 rippleOffset)
            {
                float3 directionWS = reflect(incident, float3(0.0, -1.0, 0.0));
                float2 waterInterval = AquaRayBoxIntersect(originWS, directionWS,
                    _AquaWaterBoundsMin, _AquaWaterBoundsMax);
                float maxDistance = min(_SSRMaxDistance, waterInterval.y);
                float stepLength = maxDistance / max(_SSRSteps, 1.0);

                // ① 沿鏡射射線 ray-march，第一個落在缸內物件（魚、底砂）表面附近的點就是倒影。
                // 命中條件（AQ-46）：射線已走到深度表面後方（厚度內），或只在前方一小段容差內。
                // 舊版以 |深度差| < 厚度判定，射線還在物件前方 35 cm 就算命中，靠近水面的物件
                // 會拉成一整條殘影，固定步長也讓鏡像呈階梯狀條紋。命中後在上一步與這一步之間
                // 二分搜尋交點，鏡像邊緣連續。前方容差保留，避免步長跨過細薄的魚而漏掉倒影。
                float previousDistance = 0.0;
                [loop]
                for (int i = 0; i < 32; i++)
                {
                    if (i >= (int)_SSRSteps || maxDistance <= 0.0) break;
                    float rayDistance = (i + 1) * stepLength;
                    float2 uv;
                    float depthDelta;
                    bool sceneInWater;
                    if (!ProbeReflection(originWS, directionWS, rayDistance, uv, depthDelta, sceneInWater)) break;
                    if (sceneInWater && depthDelta > -_SSRFrontTolerance && depthDelta < _SSRThickness)
                    {
                        if (depthDelta >= 0.0)
                        {
                            float low = previousDistance;
                            float high = rayDistance;
                            [unroll]
                            for (int refine = 0; refine < 5; refine++)
                            {
                                float middle = 0.5 * (low + high);
                                float2 middleUV;
                                float middleDelta;
                                bool middleInWater;
                                bool onScreen = ProbeReflection(originWS, directionWS, middle, middleUV, middleDelta, middleInWater);
                                if (onScreen && middleInWater && middleDelta >= 0.0 && middleDelta < _SSRThickness)
                                {
                                    high = middle;
                                    uv = middleUV;
                                }
                                else
                                {
                                    low = middle;
                                }
                            }
                        }
                        return SampleSceneCopy(clamp(uv + rippleOffset, 0.001, 0.999));
                    }
                    previousDistance = rayDistance;
                }

                // ② 沒打到物件：鏡射射線最後會從底面（底砂）或側面、後面離開水體。
                // 出口在畫面上的顏色就是那裡的底砂或「隔著玻璃看到的水」（已含水色與光束）。
                if (waterInterval.y > 0.0)
                {
                    float4 exitClip = TransformWorldToHClip(originWS + directionWS * waterInterval.y);
                    if (exitClip.w > 0.0)
                    {
                        float2 exitUV = ComputeScreenPos(exitClip).xy / exitClip.w + rippleOffset;
                        return SampleSceneCopy(clamp(exitUV, 0.001, 0.999));
                    }
                }

                // ③ 出口在攝影機後方時退回水體散射色。
                return _AquaWaterScatterColor;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float3 viewDirection = normalize(_WorldSpaceCameraPos - input.positionWS);
                bool fromAbove = viewDirection.y >= 0.0;
                float2 gradient = RippleGradient(input.positionWS.xz, _Time.y * _RippleSpeed);
                float3 upwardNormal = normalize(float3(-gradient.x, 1.0, -gradient.y));
                float3 normalWS = fromAbove ? upwardNormal : -upwardNormal;

                // 以介質兩側的折射率求折射向量：空氣→水 1/1.333，水→空氣 1.333。
                float eta = fromAbove ? (1.0 / 1.333) : 1.333;
                float3 incident = -viewDirection;
                float3 transmitted = refract(incident, normalWS, eta);
                float cosTheta = saturate(dot(viewDirection, normalWS));
                // Schlick 近似須用折射率較低一側的角度（AQ-46）。水→空氣時改用穿透角的 cos：
                // 接近臨界角時 cos → 0，菲涅耳連續升到 1。舊版用入射側的 cos，臨界角前只有約 0.02、
                // 過了臨界角瞬間跳到 1，漣漪讓相鄰像素列在兩者間切換，水下鏡像呈規則條紋。
                float cosFresnel = fromAbove ? cosTheta : sqrt(saturate(1.0 - eta * eta * (1.0 - cosTheta * cosTheta)));
                float fresnel = 0.0204 + 0.9796 * pow(1.0 - cosFresnel, 5.0);
                bool totalInternalReflection = !fromAbove && dot(transmitted, transmitted) < 1e-6;
                if (totalInternalReflection) fresnel = 1.0;

                // 用 opaque depth 估計介面後景物的距離，再投影折射後射線的取樣位置。
                bool hasDepth;
                float3 scenePosition = SceneWorldPosition(uv, hasDepth);
                float distanceBehind = hasDepth ? clamp(length(scenePosition - input.positionWS), 0.05, 0.6) : 0.3;
                float2 refractedUV = ProjectUV(input.positionWS + transmitted * distanceBehind);
                float2 sampleUV = clamp(lerp(uv, refractedUV, _RefractionStrength), 0.001, 0.999);

                // 螢幕空間折射只能拿畫面上已有的像素。取樣點必須落在介面另一側的介質：
                // 從上方看要在水裡，從下方看要在水外；否則（例如取到缸後方的房間地板）退回不折射的位置。
                bool sampleHasDepth;
                float3 sampledPosition = SceneWorldPosition(sampleUV, sampleHasDepth);
                bool sampleInWater = sampleHasDepth && InsideWater(sampledPosition, 0.01);
                bool validSample = fromAbove ? sampleInWater : !sampleInWater;
                sampleUV = validSample ? sampleUV : uv;
                half3 refractedColor = SampleSceneCopy(sampleUV);

                float3 reflectedDirection = reflect(incident, normalWS);
                half3 probeReflection = GlossyEnvironmentReflection(reflectedDirection, input.positionWS,
                    1.0h - _Smoothness, 1.0h, uv);
                half3 reflectedColor = fromAbove
                    ? probeReflection + _ReflectionColor.rgb
                    : TraceUnderwaterReflection(input.positionWS - float3(0.0, 0.002, 0.0),
                        incident, gradient * 0.03);

                // 燈具在漣漪法線上形成移動的小面積高光。
                half3 glint = 0;
                #if defined(_ADDITIONAL_LIGHTS)
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalizedScreenSpaceUV = uv;
                uint lightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(lightCount)
                    Light light = GetAdditionalLight(lightIndex, input.positionWS, half4(1, 1, 1, 1));
                    float3 halfVector = normalize(light.direction + viewDirection);
                    float specular = pow(saturate(dot(normalWS, halfVector)), 160.0);
                    glint += light.color * specular * light.distanceAttenuation * light.shadowAttenuation;
                LIGHT_LOOP_END
                #endif

                // 從水下看時，攝影機到水面這段也在水中（與玻璃相同的處理）。
                // 穿出水面的光（水面上方的房間、燈的高光）沒經過吸收 pass，要在這裡衰減；
                // 反射取到的缸內像素本身已含攝影機到該點的水色，不再重複衰減。從上方看時路徑為 0，不影響。
                float distanceToSurface = distance(_WorldSpaceCameraPos, input.positionWS);
                float waterPath = AquaWaterPathLength(_WorldSpaceCameraPos, -viewDirection, distanceToSurface);
                refractedColor = AquaApplyWater(refractedColor, waterPath);
                glint *= AquaWaterTransmittance(waterPath);

                half3 color = lerp(refractedColor, reflectedColor * _ReflectionStrength, fresnel);
                color += glint * (_HighlightStrength * 0.03h);
                return half4(color, 1.0h);
            }
            ENDHLSL
        }
    }
}

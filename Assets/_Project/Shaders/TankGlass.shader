// 魚缸玻璃（AQ-32/33）：菲涅耳環境反射、含鐵玻璃吸收與螢幕空間折射。
// AQ-112：水面下、一側是水的玻璃，依玻璃髒污（全域 _AquaGlassDirt）在內側長出藻斑與藻膜。
Shader "Aquarium/TankGlass"
{
    Properties
    {
        _GlassThickness("Glass Thickness (m)", Range(0.001, 0.03)) = 0.008
        // Vector 而非 Color：Linear 色彩空間下 Color 屬性會被當成 sRGB 轉換（5 → 34.5），單位就不是 1/m 了。
        _GlassAbsorption("RGB Absorption (1/m)", Vector) = (5, 0.8, 3, 0)
        _ReflectionStrength("Reflection Strength", Range(0, 3)) = 0.8
        _Smoothness("Reflection Smoothness", Range(0, 1)) = 0.92
        _RefractionStrength("Refraction Strength", Range(0, 1)) = 0
        // AQ-85 玻璃邊緣：邊緣帶內的光沿玻璃平面走得遠，吸收成青綠色；折射偏移依波長拆開成彩邊。
        [Toggle] _EdgeEffects("Edge Effects", Float) = 0
        _EdgeWidth("Edge Width (m)", Range(0.001, 0.02)) = 0.008
        _EdgeAbsorption("Edge Path Multiplier", Range(0, 50)) = 20
        _Dispersion("Edge Dispersion (relative)", Range(0, 0.2)) = 0
        _AlgaeBlurStrength("Algae Blur Strength (0 = 清晰)", Range(0, 1)) = 0
        _EdgeGuideDistance("Edge Light Guide Distance (m)", Range(0, 0.2)) = 0.04
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-20" }
        Pass
        {
            Name "Glass"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend One Zero

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "WaterOptics.hlsl"
            #include "GlassAlgae.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _GlassThickness;
                float4 _GlassAbsorption;
                half _ReflectionStrength;
                half _Smoothness;
                float _RefractionStrength;
                float _EdgeEffects;
                float _EdgeWidth;
                float _EdgeAbsorption;
                float _Dispersion;
                float _AlgaeBlurStrength;
                float _EdgeGuideDistance;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                nointerpolation float3 paneSize : TEXCOORD3;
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
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.positionOS = input.positionOS.xyz;
                output.paneSize = float3(length(unity_ObjectToWorld._m00_m10_m20),
                    length(unity_ObjectToWorld._m01_m11_m21), length(unity_ObjectToWorld._m02_m12_m22));
                return output;
            }

            float2 ProjectUV(float3 positionWS)
            {
                float4 clip = TransformWorldToHClip(positionWS);
                return ComputeScreenPos(clip).xy / max(clip.w, 1e-4);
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

            half4 Frag(Varyings input, FRONT_FACE_TYPE frontFace : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float3 viewDirection = normalize(_WorldSpaceCameraPos - input.positionWS);
                half faceSign = IS_FRONT_VFACE(frontFace, 1.0h, -1.0h);
                float3 normalWS = normalize(input.normalWS * faceSign);
                float cosTheta = saturate(dot(normalWS, viewDirection));

                // 厚度 / cosθ：側視時光在玻璃內走得更長，紅藍通道比綠光吸收得快。
                float pathLength = _GlassThickness / max(cosTheta, 0.08);
                // 忽略最薄軸，只在玻璃平面的實際邊界計算額外吸收與色散。
                float3 edgeDistance = (0.5 - abs(input.positionOS)) * input.paneSize;
                float smallest = min(input.paneSize.x, min(input.paneSize.y, input.paneSize.z));
                edgeDistance += step(input.paneSize, smallest + 0.0001) * 10;
                float nearestEdge = min(edgeDistance.x, min(edgeDistance.y, edgeDistance.z));
                float edge = (1 - smoothstep(0, _EdgeWidth, nearestEdge)) * _EdgeEffects;
                // 邊緣帶等同從側面看進玻璃：光在玻璃平面內走的距離遠大於厚度，超白玻璃調低吸收即可變淡。
                half3 glassTransmittance = exp(-max(_GlassAbsorption.rgb, 0.0) * pathLength * (1 + edge * _EdgeAbsorption));

                // 玻璃兩側各是什麼介質：沿法線往兩側探一小段，落在水體內就是水。
                // 前玻璃從外面看是 空氣→玻璃→水；隔著水看到的後玻璃、側玻璃則是 水→玻璃→空氣，折射方向相反。
                // 探測距離要大於玻璃厚度，才能從外表面穿過玻璃到達水體。
                const float probeDistance = 0.03;
                bool nearIsWater = InsideWater(input.positionWS + normalWS * probeDistance, 0.0);
                bool farIsWater = InsideWater(input.positionWS - normalWS * probeDistance, 0.0);
                float nearIndex = nearIsWater ? 1.333 : 1.0;
                float farIndex = farIsWater ? 1.333 : 1.0;

                float3 incident = -viewDirection;
                float3 throughGlass = refract(incident, normalWS, nearIndex / 1.5);
                float3 throughFar = refract(throughGlass, normalWS, 1.5 / farIndex);
                // 水→玻璃→空氣在入射角大於約 48.6° 時全反射：斜看後玻璃會像鏡子。
                bool totalInternalReflection = dot(throughFar, throughFar) < 1e-6;
                throughFar = totalInternalReflection ? incident : throughFar;

                // 用 depth 推估背後景物距離，比固定螢幕位移更能在斜視角保持連續的視差。
                bool hasDepth;
                float3 opaquePosition = SceneWorldPosition(uv, hasDepth);
                float distanceBehind = hasDepth ? clamp(length(opaquePosition - input.positionWS), 0.02, 0.55) : 0.25;
                float2 straightUV = ProjectUV(input.positionWS + incident * distanceBehind);
                float2 bentUV = ProjectUV(input.positionWS + throughFar * distanceBehind
                    + throughGlass * pathLength);
                float2 refractionOffset = (bentUV - straightUV) * _RefractionStrength;
                float2 sampleUV = clamp(uv + refractionOffset, 0.001, 0.999);

                // 螢幕空間折射只能拿畫面上已有的像素：取樣點必須和玻璃背後是同一種介質，
                // 否則（例如前玻璃邊緣取到缸外的房間）退回不折射的位置。
                if (nearIsWater != farIsWater)
                {
                    bool sampleHasDepth;
                    float3 sampledPosition = SceneWorldPosition(sampleUV, sampleHasDepth);
                    bool sampleInWater = sampleHasDepth && InsideWater(sampledPosition, 0.01);
                    bool keepRefraction = sampleInWater == farIsWater;
                    sampleUV = keepRefraction ? sampleUV : uv;
                    refractionOffset = keepRefraction ? refractionOffset : 0;
                }
                // opaque texture 由 CopyColor 產生，已含水中吸收、體積光與水面（WaterSurfacePass）。
                half3 transmitted = SampleSceneColor(sampleUV);
                // 中央面只取樣一次，邊緣帶才多取三次。
                [branch] if (edge > 0.001)
                {
                    // 導光：從側面看進玻璃邊緣時，看到的是缸內光線在玻璃平面內全反射導過來的影像，
                    // 以「沿玻璃平面往內一小段」的畫面近似，暗房中邊緣也能呈現青綠色。
                    float3 nearestAxis = step(edgeDistance, nearestEdge + 1e-5);
                    float3 inwardOS = -sign(input.positionOS) * nearestAxis;
                    float3 inwardWS = SafeNormalize(TransformObjectToWorldDir(inwardOS, false));
                    float2 guidedUV = ProjectUV(input.positionWS + inwardWS * _EdgeGuideDistance) + refractionOffset;
                    // 邊緣色散：紅光折射得少、藍光折射得多，偏移量與主折射成比例，彩邊寬度隨視角與背景距離連續變化。
                    float2 dispersionOffset = refractionOffset * _Dispersion;
                    half3 guided;
                    guided.r = SampleSceneColor(clamp(guidedUV - dispersionOffset, 0.001, 0.999)).r;
                    guided.g = SampleSceneColor(clamp(guidedUV, 0.001, 0.999)).g;
                    guided.b = SampleSceneColor(clamp(guidedUV + dispersionOffset, 0.001, 0.999)).b;
                    transmitted = lerp(transmitted, guided, edge);
                }
                // 玻璃內側的藻斑與藻膜（AQ-112）：只在隔開水與空氣、水面以下的立面玻璃；在玻璃吸收之前疊加（藻在水側）。
                [branch] if (_AquaGlassDirt > 0.001 && nearIsWater != farIsWater && abs(normalWS.y) < 0.5
                    && input.positionWS.y <= _AquaWaterBoundsMax.y)
                {
                    // 玻璃平面上的座標（公尺）：前後玻璃用 (x, y)，側玻璃用 (z, y)。
                    float2 planePosition = abs(normalWS.z) > abs(normalWS.x) ? input.positionWS.xy : input.positionWS.zy;
                    // 髒污仍有藻色，空間模糊須明確開啟；清晰預設不額外取樣。
                    half3 blurred = transmitted;
                    [branch] if (_AlgaeBlurStrength > 0.0)
                    {
                        float blurRadius = 0.004 * saturate(_AquaGlassDirt);
                        half3 fogged = 0.25h * (SampleSceneColor(clamp(sampleUV + float2(blurRadius, 0), 0.001, 0.999))
                            + SampleSceneColor(clamp(sampleUV - float2(blurRadius, 0), 0.001, 0.999))
                            + SampleSceneColor(clamp(sampleUV + float2(0, blurRadius), 0.001, 0.999))
                            + SampleSceneColor(clamp(sampleUV - float2(0, blurRadius), 0.001, 0.999)));
                        blurred = lerp(transmitted, fogged, _AlgaeBlurStrength);
                    }
                    transmitted = AquaApplyGlassAlgae(transmitted, blurred, planePosition,
                        input.positionWS.y - _AquaWaterBoundsMin.y, nearestEdge);
                }
                transmitted *= glassTransmittance;

                // 玻璃／空氣 n≈1.5／1.0，Schlick F0≈0.04；全反射時反射率 = 1。
                half fresnel = 0.04h + 0.96h * pow(1.0h - cosTheta, 5.0h);
                fresnel = totalInternalReflection ? 1.0h : fresnel;
                half3 reflectionDirection = reflect(incident, normalWS);
                half3 reflected = GlossyEnvironmentReflection(reflectionDirection, input.positionWS,
                    1.0h - _Smoothness, 1.0h, uv) * _ReflectionStrength;

                // 透明物件在水中吸收全螢幕 pass 之後繪製；只對玻璃自身的反射做水中衰減。
                // opaque texture 已含 AQ-27 的水色，透射背景不能再衰減一次。
                float distanceToGlass = distance(_WorldSpaceCameraPos, input.positionWS);
                float3 rayDirection = (input.positionWS - _WorldSpaceCameraPos) / max(distanceToGlass, 1e-5);
                float waterPath = AquaWaterPathLength(_WorldSpaceCameraPos, rayDirection, distanceToGlass);
                reflected = AquaApplyWater(reflected, waterPath);

                return half4(lerp(transmitted, reflected, fresnel), 1.0h);
            }
            ENDHLSL
        }
    }
}

// 水中粒子（懸浮微粒、氣泡、飼料片）共用的頂點與片段程式。
// 由 WaterParticles.shader 與 FoodFlakes.shader include；各自宣告 UnityPerMaterial CBUFFER（SRP Batcher 需要每個 shader 一致的配置）。
// 需要的材質屬性：_LightGain、_SoftDistance；FOOD_FLAKES 另需 _FlakeAmbient、_DepthNudge。
#ifndef AQUA_WATER_PARTICLES_CORE_INCLUDED
#define AQUA_WATER_PARTICLES_CORE_INCLUDED
            struct Attributes { float3 positionOS:POSITION; float2 uv:TEXCOORD0; float2 size:TEXCOORD1; half4 color:COLOR; };
            struct Varyings { float4 positionCS:SV_POSITION; float3 positionWS:TEXCOORD0; float2 uv:TEXCOORD1; half4 color:COLOR; float ring:TEXCOORD2; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 center = TransformObjectToWorld(v.positionOS);
                float3 right = UNITY_MATRIX_I_V._m00_m10_m20;
                float3 up = UNITY_MATRIX_I_V._m01_m11_m21;
                if (v.size.y > 0.5) { right = float3(1,0,0); up = float3(0,0,1); }
                o.positionWS = center + ((v.uv.x - 0.5) * right + (v.uv.y - 0.5) * up) * v.size.x;
                #if defined(FOOD_FLAKES)
                    // 飼料漂在水面下 2 mm：往鏡頭推 _DepthNudge，從水面上方看時不會被水面的深度擋住；
                    // 只影響深度測試的位置，光照與水的吸收仍用原本的位置。
                    float3 toCamera = normalize(_WorldSpaceCameraPos - o.positionWS);
                    o.positionCS = TransformWorldToHClip(o.positionWS + toCamera * _DepthNudge);
                #else
                    o.positionCS = TransformWorldToHClip(o.positionWS);
                #endif
                o.uv = v.uv; o.color = v.color; o.ring = v.size.y;
                return o;
            }
            half3 ScatterLight(Light light, float3 viewDir)
            {
                // 輕微前向散射；不用環境光底值，暗處的微粒不會自行發光。
                float phase = 0.35 + 0.65 * pow(saturate(dot(-light.direction, viewDir)), 3);
                return light.color * light.distanceAttenuation * light.shadowAttenuation * phase;
            }
            half4 Frag(Varyings i):SV_Target
            {
                float2 p = i.uv * 2 - 1;
                float r = length(p);
                clip(1 - r);
                float2 screenUV = GetNormalizedScreenSpaceUV(i.positionCS);
                float sceneEye = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float eye = -TransformWorldToView(i.positionWS).z;
                float soft = saturate((sceneEye - eye) / max(_SoftDistance, 0.0001));
                float3 viewDir = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 lightColor = ScatterLight(GetMainLight(TransformWorldToShadowCoord(i.positionWS)), viewDir);
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalizedScreenSpaceUV = screenUV;
                #if defined(_ADDITIONAL_LIGHTS)
                #if USE_CLUSTER_LIGHT_LOOP
                [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                {
                    CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                    lightColor += ScatterLight(GetAdditionalLight(lightIndex, i.positionWS, half4(1,1,1,1)), viewDir);
                }
                #endif
                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    lightColor += ScatterLight(GetAdditionalLight(lightIndex, i.positionWS, half4(1,1,1,1)), viewDir);
                LIGHT_LOOP_END
                #endif
                float path = AquaWaterPathLength(_WorldSpaceCameraPos, -viewDir, distance(i.positionWS, _WorldSpaceCameraPos));
                half3 tint = i.color.rgb * AquaWaterTransmittance(path);
                // 氣泡與微粒都沒有固定底亮度：可見度完全由實際燈光決定，關燈後不會自行發光。
                float brightness = dot(lightColor, half3(0.2126, 0.7152, 0.0722)) * _LightGain;
                #if defined(FOOD_FLAKES)
                    // 飼料片：邊緣清楚的實心薄片，帶一點環境光（從水面下看是逆光的剪影），夜間仍看得出輪廓。
                    float edge = 1 - smoothstep(0.72, 1.0, r);
                    half3 lit = tint * (saturate(lightColor * _LightGain) + _FlakeAmbient);
                    return half4(lit, i.color.a * edge * soft * saturate(brightness + _FlakeAmbient));
                #elif defined(_BUBBLE)
                    float rim = exp(-pow((r - 0.8) * 14, 2));
                    float glint = exp(-dot(p - float2(-0.3, 0.38), p - float2(-0.3, 0.38)) * 65);
                    float shape = i.ring > 0.5 ? rim : rim * 0.55 + glint * 0.95;
                    return half4(tint * min(lightColor * _LightGain, 1.5), i.color.a * shape * saturate(brightness) * soft);
                #else
                    float shape = pow(saturate(1 - r * r), 2);
                    return half4(tint * saturate(lightColor * _LightGain), i.color.a * shape * saturate(brightness) * soft);
                #endif
            }
#endif

// 噪點動畫半透明光柱（AQ-39）：沿軸圓柱 billboard，疊加式混合。
// 由 LightShafts 元件產生幾何，UnderwaterAbsorptionFeature 的獨立 pass 在水體吸收、體積光之後、
// 微粒與水面之前繪製，玻璃折射取樣得到光柱。
Shader "Aquarium/Light Shafts"
{
    Properties
    {
        _Intensity("整體強度", Range(0, 0.2)) = 0.03
        _NoiseScale("噪點頻率 (x 橫向／光柱寬, y 沿軸／公尺)", Vector) = (2.5, 3.0, 0, 0)
        _NoiseSpeed("噪點沿軸流動速度 (公尺／秒)", Float) = 0.04
        _NoiseStrength("噪點對比", Range(0, 1)) = 0.7
        _EdgeSoftness("橫向邊緣柔和度", Range(0.5, 8)) = 2.5
        _DepthFalloff("水深衰減 (1/公尺)", Float) = 2.2
        _TopFade("水面淡入距離 (公尺)", Float) = 0.015
        _EndFade("末端淡出距離 (公尺)", Float) = 0.08
        _SoftDistance("交界淡出距離 (公尺)", Float) = 0.04
        _RippleContrast("水面漣漪明滅對比", Range(0, 1)) = 0.6
        _RippleScale("漣漪取樣尺度倍數", Float) = 3.0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-30" }
        Pass
        {
            Name "LightShafts"
            Tags { "LightMode"="AquaLightShafts" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "WaterOptics.hlsl"
            #include "Caustics.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Intensity;
                float4 _NoiseScale;
                float _NoiseSpeed;
                float _NoiseStrength;
                float _EdgeSoftness;
                float _DepthFalloff;
                float _TopFade;
                float _EndFade;
                float _SoftDistance;
                float _RippleContrast;
                float _RippleScale;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 axisOS : NORMAL;
                float2 uv : TEXCOORD0;
                float2 size : TEXCOORD1;   // x 寬度、y 長度（公尺）
                float3 entry : TEXCOORD2;  // xy 入水點世界 XZ、z 逐柱相位
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                float4 shaft : TEXCOORD2;  // x 長度、y 相位、z 側視係數、w 漣漪明滅
                half3 color : COLOR;
            };

            // 簡單的值雜訊：兩層疊加，沿軸拉長成條紋。
            float Hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), u.x),
                            lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), u.x), u.y);
            }

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 centerWS = TransformObjectToWorld(v.positionOS);
                float3 axisWS = normalize(TransformObjectToWorldDir(v.axisOS));
                float3 toCamera = normalize(_WorldSpaceCameraPos - centerWS);
                // 圓柱 billboard：繞光柱軸轉向攝影機。沿軸看時 cross 趨近零，交給 facing 淡出。
                float3 right = cross(axisWS, toCamera);
                float facing = length(right);
                right = facing > 1e-4 ? right / facing : float3(1, 0, 0);
                o.positionWS = centerWS + right * ((v.uv.x - 0.5) * v.size.x);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = v.uv;

                // 入水點的水面漣漪：同一根光柱整體明滅，與 AQ-34 光束、底砂焦散使用同一組參數。
                float rippleScale = max(_AquaCausticsParams0.y, 0.01) * max(_RippleScale, 1.0);
                float ripple = AquaCausticsPattern(v.entry.xy / rippleScale,
                    _Time.y * _AquaCausticsParams0.z * 0.5, max(_AquaCausticsParams1.z, 0.01),
                    max(_AquaCausticsParams1.y * 0.5, 0.5));
                float flicker = lerp(1.0, 0.4 + ripple * 2.0, saturate(_RippleContrast));
                o.shaft = float4(v.size.y, v.entry.z, facing, flicker);
                o.color = v.color.rgb;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                // 水體外（billboard 展開超出缸壁）不畫。
                float3 outside = max(_AquaWaterBoundsMin - i.positionWS, i.positionWS - _AquaWaterBoundsMax);
                clip(-max(max(outside.x, outside.y), outside.z) + 0.001);

                float across = i.uv.x * 2.0 - 1.0;
                float along = i.uv.y * i.shaft.x;
                float phase = i.shaft.y * 17.0;

                // 橫向條紋噪點隨時間沿軸往下流動，並讓邊緣輕微扭動。
                float2 noiseUV = float2(i.uv.x * _NoiseScale.x + phase, along * _NoiseScale.y - _Time.y * _NoiseSpeed * _NoiseScale.y);
                float noise = ValueNoise(noiseUV) * 0.65 + ValueNoise(noiseUV * 2.13 + 7.1) * 0.35;
                float wobble = (ValueNoise(float2(phase, along * 1.5 - _Time.y * 0.1)) - 0.5) * 0.35;
                float edge = pow(saturate(1.0 - (across + wobble) * (across + wobble)), _EdgeSoftness);
                float streaks = lerp(1.0, noise * 2.0, saturate(_NoiseStrength));

                float waterDepth = max(_AquaWaterBoundsMax.y - i.positionWS.y, 0.0);
                float depthFade = exp(-waterDepth * _DepthFalloff) * smoothstep(0.0, max(_TopFade, 1e-4), waterDepth);
                float endFade = smoothstep(0.0, max(_EndFade, 1e-4), i.shaft.x - along);
                float facingFade = smoothstep(0.15, 0.5, i.shaft.z);

                float2 screenUV = GetNormalizedScreenSpaceUV(i.positionCS);
                float sceneEye = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float eye = -TransformWorldToView(i.positionWS).z;
                float soft = saturate((sceneEye - eye) / max(_SoftDistance, 1e-4));
                float nearFade = saturate(eye / 0.15);

                float3 viewDir = GetWorldSpaceNormalizeViewDir(i.positionWS);
                float path = AquaWaterPathLength(_WorldSpaceCameraPos, -viewDir, distance(i.positionWS, _WorldSpaceCameraPos));
                float3 transmittance = AquaWaterTransmittance(path);

                float3 color = i.color * (_Intensity * edge * streaks * depthFade * endFade * facingFade * soft
                    * nearFade * i.shaft.w) * transmittance;
                return half4(color, 0);
            }
            ENDHLSL
        }
    }
}

// 魚體游動 shader：頂點動畫做身體正弦擺動。
//
// 相位由 C# 每幀累加後以 _Phase 傳入，shader 不使用 _Time ——
// 若寫成「時間 × 頻率」，頻率隨游速改變的瞬間乘積會跳值，尾巴會看得見地彈一下。
Shader "Aquarium/Fish Swim"
{
    Properties
    {
        [Header(Surface)]
        _BaseColor("Base Color", Color) = (0.72, 0.76, 0.80, 1)
        _Smoothness("Smoothness", Range(0, 1)) = 0.55
        _Metallic("Metallic", Range(0, 1)) = 0.1

        [Header(Guppy Textures)]
        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [Normal] _NormalMap("Normal / Bump", 2D) = "bump" {}
        _AOMap("Ambient Occlusion", 2D) = "white" {}
        _GlossMap("Gloss", 2D) = "white" {}
        _NormalScale("Normal Strength", Range(0, 2)) = 1
        _AOStrength("AO Strength", Range(0, 1)) = 1
        _GlossStrength("Gloss Influence", Range(0, 1)) = 1

        [Header(Swim)]
        _Phase("Phase (由 C# 累加傳入)", Float) = 0
        _Amplitude("Amplitude (公尺)", Float) = 0.006
        _WaveLength("Wave Length (身體長度的倍數)", Float) = 1.0
        _TurnBend("Turn Bend (轉彎彎曲量)", Float) = 0
        _CurrentPose("Current Pose (俯仰、側傾弧度)", Vector) = (0,0,0,0)

        [Header(Body Mapping)]
        _HeadZ("Head Z (物件空間)", Float) = 0.0268
        _TailZ("Tail Z (物件空間)", Float) = -0.043
        _TailStart("Tail Start (振幅包絡飽和點)", Range(0.1, 1)) = 0.75

        [Header(Skin AQ90 FishAppearance)]
        _ScaleParams("Scales (x = 鱗片尺寸／體長, y = 法線強度)", Vector) = (0.03, 0, 0, 0)
        _IridescenceParams("Iridescence (x = 強度, y/z = 膜厚 nm, w = 用遮罩貼圖)", Vector) = (0, 250, 400, 0)
        _IridescenceBand("Iridescence Band (中心高度, 帶寬, 頭端, 尾端)", Vector) = (0.15, 0.25, 0.9, 0.2)
        _IridescenceMask("Iridescence Mask (R)", 2D) = "white" {}

        [Header(Fins and Eyes AQ91 FishAppearance)]
        _FishMaskMode("Fish Mask Mode (1 = 讀 UV2.x 魚鰭遮罩，由 FishMotor 依網格設定)", Float) = 0
        _FinTransmission("Fin Transmission", Color) = (1, 0.85, 0.7, 1)
        _FinParams("Fins (x = 不透明度：越低越暗、透光越明顯, y = 背光透射強度)", Vector) = (0.55, 1.2, 0, 0)
        _EyeParams("Eye (x = 光滑度, y = 濕潤高光, z = 半徑／體長，0 = 不畫)", Vector) = (0.95, 1.5, 0, 0)
        _EyePosition("Eye Position (沿身體, 高度)", Vector) = (0.88, 0.35, 0, 0)
        _IrisColor("Iris Color", Color) = (0.75, 0.78, 0.8, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }

        // ------------------------------------------------------------------
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "FishDeform.hlsl"
        #include "FishSkin.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half _Smoothness;
            half _Metallic;
            half _NormalScale;
            half _AOStrength;
            half _GlossStrength;
            float _WaveLength;
            float _HeadZ;
            float _TailZ;
            float _TailStart;
            float4 _ScaleParams;
            float4 _IridescenceParams;
            float4 _IridescenceBand;
            float _FishMaskMode;
            half4 _FinTransmission;
            float4 _FinParams;
            float4 _EyeParams;
            float4 _EyePosition;
            half4 _IrisColor;
        CBUFFER_END

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        TEXTURE2D(_NormalMap);
        SAMPLER(sampler_NormalMap);
        TEXTURE2D(_AOMap);
        SAMPLER(sampler_AOMap);
        TEXTURE2D(_GlossMap);
        SAMPLER(sampler_GlossMap);
        TEXTURE2D(_IridescenceMask);
        SAMPLER(sampler_IridescenceMask);

        // 逐實例參數：階段 2 大量的魚各自有不同的相位，才不會整群同步擺尾
        UNITY_INSTANCING_BUFFER_START(PerInstance)
            UNITY_DEFINE_INSTANCED_PROP(float, _Phase)
            UNITY_DEFINE_INSTANCED_PROP(float, _Amplitude)
            UNITY_DEFINE_INSTANCED_PROP(float, _TurnBend)
            UNITY_DEFINE_INSTANCED_PROP(float4, _CurrentPose)
        UNITY_INSTANCING_BUFFER_END(PerInstance)

        // 三個 pass 共用的入口，確保位移完全一致
        void DeformVertex(inout float3 positionOS, inout float3 normalOS, inout float4 tangentOS)
        {
            ApplyFishDeform(
                positionOS, normalOS, tangentOS,
                UNITY_ACCESS_INSTANCED_PROP(PerInstance, _Phase),
                UNITY_ACCESS_INSTANCED_PROP(PerInstance, _Amplitude),
                UNITY_ACCESS_INSTANCED_PROP(PerInstance, _TurnBend),
                _WaveLength, _HeadZ, _TailZ, _TailStart);
            ApplyFishCurrentPose(positionOS, normalOS, tangentOS,
                UNITY_ACCESS_INSTANCED_PROP(PerInstance, _CurrentPose).xy);
        }
        ENDHLSL

        // ------------------------------------------------------------------
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            // 魚鰭是薄片幾何，兩面都必須可見；否則從另一側看會像缺少貼圖或尾鰭消失。
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FishForwardVertex
            #pragma fragment FishForwardFragment

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            // URP 6.1 起 _FORWARD_PLUS 已淘汰，改用 _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ DEBUG_DISPLAY
            #pragma multi_compile_instancing

            // 眼睛的濕潤高光用 URP 的清漆層（AQ-91）；身體的 clearCoatMask 為 0，不影響其他部位。
            #define _CLEARCOAT 1
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "UnderwaterLighting.hlsl"

            // 魚鰭的透光（AQ-91）：薄組織內的散射讓任何方向的光都會讓鰭微微發亮（常數項，垂直的鰭在頂光下也有），
            // 光從背面照進來時更亮，再加上順著視線的前向散射（燈在鰭正後方時最亮）。只用距離衰減，不用陰影。
            half FishTransmissionLobe(float3 normalWS, float3 viewWS, float3 lightWS)
            {
                return 0.35 + 0.5 * saturate(dot(-normalWS, lightWS)) + 0.6 * pow(saturate(dot(viewWS, -lightWS)), 4.0);
            }

            half3 FishFinBacklight(InputData inputData)
            {
                half3 sum = 0;
                half4 shadowMask = half4(1, 1, 1, 1);
                AmbientOcclusionFactor aoFactor = (AmbientOcclusionFactor)0;
                aoFactor.directAmbientOcclusion = 1;
                aoFactor.indirectAmbientOcclusion = 1;
                Light mainLight = GetMainLight();
                sum += mainLight.color * FishTransmissionLobe(inputData.normalWS, inputData.viewDirectionWS, mainLight.direction);
                #if defined(_ADDITIONAL_LIGHTS)
                uint pixelLightCount = GetAdditionalLightsCount();
                #if USE_CLUSTER_LIGHT_LOOP
                [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                {
                    CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                    Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor);
                    sum += light.color * light.distanceAttenuation * FishTransmissionLobe(inputData.normalWS, inputData.viewDirectionWS, light.direction);
                }
                #endif
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor);
                    sum += light.color * light.distanceAttenuation * FishTransmissionLobe(inputData.normalWS, inputData.viewDirectionWS, light.direction);
                LIGHT_LOOP_END
                #endif
                return sum;
            }

            // 水中反彈光（AQ-100）：rgb 為底砂／水草／水體的綜合反射率 × 強度，w 為燈具面積光的包覆量。
            // 由 WaterGlobalsPass 依 UnderwaterVolume 設定；只加在魚身上，房間的暗房亮度不變。
            float4 _AquaBounceParams;

            // 單盞燈補給魚的兩種間接光（只算漫反射）：
            // 1. 下方反彈：燈光照到魚附近的底砂與水草再反彈上來。以燈在魚這裡的照度近似底砂的照度，
            //    法線朝下拿滿、水平拿一半、朝上為 0。魚在陰影裡時，周圍多半也被水草遮住，反彈光跟著減少。
            // 2. 面積光包覆：水族燈是整片燈板，體側的 N·L 接近 0 時仍照得到。只補「包覆後的 N·L − 原本的 N·L」，
            //    正對燈的背部不會變亮，受陰影影響。
            half3 FishBounceFromLight(Light light, float3 normalWS)
            {
                half3 irradiance = light.color * light.distanceAttenuation;
                half below = saturate(0.5h - 0.5h * (half)normalWS.y);
                half occlusion = lerp(0.35h, 1.0h, light.shadowAttenuation);
                half ndotl = dot(normalWS, light.direction);
                half w = _AquaBounceParams.w;
                half wrap = (saturate((ndotl + w) / (1.0h + w)) - saturate(ndotl)) * light.shadowAttenuation;
                return irradiance * (_AquaBounceParams.rgb * (below * occlusion) + wrap);
            }

            half3 FishBounceLight(InputData inputData, half3 diffuse)
            {
                if (all(_AquaBounceParams == 0.0)) return 0;
                half3 sum = 0;
                half4 shadowMask = CalculateShadowMask(inputData);
                AmbientOcclusionFactor aoFactor = (AmbientOcclusionFactor)0;
                aoFactor.directAmbientOcclusion = 1;
                aoFactor.indirectAmbientOcclusion = 1;
                sum += FishBounceFromLight(GetMainLight(inputData, shadowMask, aoFactor), inputData.normalWS);
                #if defined(_ADDITIONAL_LIGHTS)
                uint pixelLightCount = GetAdditionalLightsCount();
                #if USE_CLUSTER_LIGHT_LOOP
                [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                {
                    CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                    sum += FishBounceFromLight(GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor), inputData.normalWS);
                }
                #endif
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    sum += FishBounceFromLight(GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor), inputData.normalWS);
                LIGHT_LOOP_END
                #endif
                return sum * diffuse;
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                float2 masks      : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float2 uv          : TEXCOORD2;
                float  fogFactor   : TEXCOORD3;
                // 法線貼圖需要完整的 TBN 才能從切線空間轉到世界空間
                float3 tangentWS   : TEXCOORD4;
                float3 bitangentWS : TEXCOORD5;
                // 變形前的靜止姿態物件座標：鱗片與虹彩的位置跟著身體，不隨擺尾滑動（AQ-90）
                float3 restOS      : TEXCOORD6;
                // 魚鰭遮罩（UV2.x，AQ-91）：0 身體、1 魚鰭
                float  finMask     : TEXCOORD7;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings FishForwardVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 positionOS = input.positionOS.xyz;
                float3 normalOS = input.normalOS;
                float4 tangentOS = input.tangentOS;
                output.restOS = positionOS;
                output.finMask = _FishMaskMode > 0.5 ? saturate(input.masks.x) : 0.0;
                DeformVertex(positionOS, normalOS, tangentOS);

                VertexPositionInputs positionInputs = GetVertexPositionInputs(positionOS);
                VertexNormalInputs normalInputs = GetVertexNormalInputs(normalOS, tangentOS);

                output.positionCS = positionInputs.positionCS;
                output.positionWS = positionInputs.positionWS;
                output.normalWS = normalInputs.normalWS;
                // ApplyFishDeform 已經把切線一起旋轉過，這裡帶到 fragment 組 TBN
                output.tangentWS = normalInputs.tangentWS;
                output.bitangentWS = normalInputs.bitangentWS;
                output.uv = input.uv;
                output.fogFactor = ComputeFogFactor(positionInputs.positionCS.z);
                return output;
            }

            half4 FishForwardFragment(Varyings input, FRONT_FACE_TYPE frontFace : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                // 鰭是零厚度平片且此 pass 為 Cull Off，背面 fragment 會沿用正面的
                // 切線基底。三軸一起翻轉，背面的打光與法線貼圖方向才會正確。
                half faceSign = IS_FRONT_VFACE(frontFace, 1.0h, -1.0h);

                // 魚鰭（AQ-91）：維持不透明（dither 裁切的孔洞在景深下會擴成散景圓點，真正的透視需要另外的透明 pass），
                // 以「漫反射較少、背光透射較多」表現薄而半透的鰭；不透明度越低，鰭越暗、透光越明顯。
                half fin = input.finMask;

                half4 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half4 gloss = SAMPLE_TEXTURE2D(_GlossMap, sampler_GlossMap, input.uv);
                half ao = SAMPLE_TEXTURE2D(_AOMap, sampler_AOMap, input.uv).r;
                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo.rgb * _BaseColor.rgb;
                surfaceData.metallic = _Metallic;
                surfaceData.smoothness = saturate(_Smoothness * lerp(1.0h, gloss.r, _GlossStrength));
                surfaceData.occlusion = lerp(1.0h, ao, _AOStrength);
                surfaceData.alpha = 1.0h;
                surfaceData.normalTS = UnpackNormalScale(
                    SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, input.uv), _NormalScale);

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;

                // 把切線空間的法線轉到世界空間。
                // UniversalFragmentPBR 讀的是 inputData.normalWS —— 少了這一步，
                // surfaceData.normalTS 會被完全忽略，法線貼圖等於白取樣。
                float3x3 tangentToWorld = float3x3(
                    normalize(input.tangentWS) * faceSign,
                    normalize(input.bitangentWS) * faceSign,
                    normalize(input.normalWS) * faceSign);
                inputData.normalWS = normalize(TransformTangentToWorld(surfaceData.normalTS, tangentToWorld));
                inputData.tangentToWorld = tangentToWorld;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

                // 魚皮（AQ-90）：鱗片擾動法線；虹彩帶依觀看角度的薄膜干涉色偏移底色並提高金屬度，
                // 燈光與環境反射都會帶出結構色。參數來自 FishAppearance（強度 0 時完全不影響）。
                float3 body = FishBodyCoords(input.restOS, _HeadZ, _TailZ);
                if (_ScaleParams.y > 0.0 && fin < 0.5)
                {
                    float2 slope = FishScaleSlope(input.restOS, body.z, _ScaleParams.x) * _ScaleParams.y;
                    float3 n = inputData.normalWS;
                    float3 alongWS = TransformObjectToWorldDir(float3(0.0, 0.0, 1.0));
                    float3 upWS = TransformObjectToWorldDir(float3(0.0, 1.0, 0.0));
                    alongWS = normalize(alongWS - n * dot(n, alongWS) + 1e-5);
                    upWS = normalize(upWS - n * dot(n, upWS) + 1e-5);
                    inputData.normalWS = normalize(n - slope.x * alongWS - slope.y * upWS);
                }
                if (_IridescenceParams.x > 0.0)
                {
                    half mask = _IridescenceParams.w > 0.5
                        ? SAMPLE_TEXTURE2D(_IridescenceMask, sampler_IridescenceMask, input.uv).r
                        : FishIridescenceBand(body, _IridescenceBand);
                    half k = saturate(mask * _IridescenceParams.x) * (1.0h - fin);
                    float cosView = saturate(dot(inputData.normalWS, inputData.viewDirectionWS));
                    half3 film = FishThinFilm(cosView, FishFilmThickness(body, _IridescenceParams.yz));
                    surfaceData.albedo = lerp(surfaceData.albedo, film, k * 0.85h);
                    surfaceData.metallic = lerp(surfaceData.metallic, 0.85h, k * 0.6h);
                    surfaceData.smoothness = lerp(surfaceData.smoothness, max(surfaceData.smoothness, 0.8h), k);
                }
                half finDiffuse = lerp(1.0h, lerp(0.4h, 1.0h, _FinParams.x), fin);
                half3 finAlbedo = surfaceData.albedo;
                surfaceData.albedo *= finDiffuse;

                // 程序化眼睛（AQ-91）：深色瞳孔、虹膜環，眼球凸面的法線與清漆層的濕潤高光。
                if (_EyeParams.z > 0.0 && fin < 0.5)
                {
                    float3 eye = FishEyeCoords(input.restOS, _HeadZ, _TailZ, _EyePosition.xy, _EyeParams.z);
                    half eyeMask = 1.0h - smoothstep(0.9h, 1.0h, eye.x);
                    if (eyeMask > 0.0h)
                    {
                        half pupil = 1.0h - smoothstep(0.5h, 0.6h, eye.x);
                        half3 eyeColor = lerp(_IrisColor.rgb, half3(0.01h, 0.01h, 0.012h), pupil);
                        surfaceData.albedo = lerp(surfaceData.albedo, eyeColor, eyeMask);
                        surfaceData.metallic = lerp(surfaceData.metallic, 0.0h, eyeMask);
                        surfaceData.smoothness = lerp(surfaceData.smoothness, _EyeParams.x, eyeMask);
                        surfaceData.clearCoatMask = eyeMask * saturate(_EyeParams.y * 0.5h);
                        surfaceData.clearCoatSmoothness = 1.0h;
                        // 眼球的凸面：沿身體與高度方向往外傾，高光才會是一個小亮點而不是一片平面反光。
                        float3 n = inputData.normalWS;
                        float3 alongWS = TransformObjectToWorldDir(float3(0.0, 0.0, 1.0));
                        float3 upWS = TransformObjectToWorldDir(float3(0.0, 1.0, 0.0));
                        alongWS = normalize(alongWS - n * dot(n, alongWS) + 1e-5);
                        upWS = normalize(upWS - n * dot(n, upWS) + 1e-5);
                        float bulge = 0.6 * eyeMask;
                        inputData.normalWS = normalize(n + (eye.y * alongWS + eye.z * upWS) * bulge);
                    }
                }
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.fogCoord = input.fogFactor;
                inputData.bakedGI = SampleSH(inputData.normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                // 與底砂共用逐燈焦散：魚背可見亮紋，法線朝下的腹部不受影響。
                half4 color = AquaFragmentPBR(inputData, surfaceData);
                BRDFData bounceBrdf;
                InitializeBRDFData(surfaceData, bounceBrdf);
                color.rgb += FishBounceLight(inputData, bounceBrdf.diffuse) * surfaceData.occlusion;
                if (fin > 0.0h)
                    color.rgb += fin * (1.0h - 0.5h * _FinParams.x) * FishFinBacklight(inputData) * _FinTransmission.rgb * (_FinParams.y * finAlbedo);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                return color;
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex FishShadowVertex
            #pragma fragment FishShadowFragment
            #pragma multi_compile_instancing
            // 水族燈是 Spot Light；少了這個關鍵字，魚不會對點/聚光燈投射陰影
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings FishShadowVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);

                float3 positionOS = input.positionOS.xyz;
                float3 normalOS = input.normalOS;
                float4 tangentOS = input.tangentOS;
                DeformVertex(positionOS, normalOS, tangentOS);

                float3 positionWS = TransformObjectToWorld(positionOS);
                float3 normalWS = TransformObjectToWorldNormal(normalOS);

                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));

                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                output.positionCS = positionCS;
                return output;
            }

            half4 FishShadowFragment(Varyings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex FishDepthVertex
            #pragma fragment FishDepthFragment
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings FishDepthVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);

                float3 positionOS = input.positionOS.xyz;
                float3 normalOS = input.normalOS;
                float4 tangentOS = input.tangentOS;
                DeformVertex(positionOS, normalOS, tangentOS);

                output.positionCS = TransformObjectToHClip(positionOS);
                return output;
            }

            half4 FishDepthFragment(Varyings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}

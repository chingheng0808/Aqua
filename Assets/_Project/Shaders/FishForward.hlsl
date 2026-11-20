#ifndef AQUARIUM_FISH_FORWARD_INCLUDED
#define AQUARIUM_FISH_FORWARD_INCLUDED

// 魚體的前向著色（AQ-94 自 FishSwim.shader 的 ForwardLit 抽出）：不透明的身體與透明的魚鰭兩個 pass 共用。
// 使用前需在 pass 內宣告 multi_compile，並先 include FishSwim.shader 的 HLSLINCLUDE（CBUFFER、DeformVertex）。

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
    float4 kitRig : TEXCOORD2;
    float4 kitPivot : TEXCOORD3;
    float2 kitFlutter : TEXCOORD4;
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
    DeformVertex(positionOS, normalOS, tangentOS, output.finMask, input.kitRig, input.kitPivot, input.kitFlutter);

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

// 魚鰭在透明 pass 的 alpha（AQ-94）：鰭根（遮罩 0.5，緊貼身體）接近不透明，往外漸漸降到 FishAppearance 的不透明度，
// 身體與鰭的交界不會出現一條不透明到半透明的硬邊。
half FishFinAlpha(half fin)
{
    return lerp(1.0h, _FinParams.x, smoothstep(0.5h, 0.85h, fin));
}

// 身體與魚鰭共用的著色。finPass = false：不透明 pass，裁掉魚鰭；true：透明 pass，只留魚鰭。
// 沒有魚鰭遮罩的網格（_FishMaskMode = 0）遮罩全為 0，整條魚都在不透明 pass。
half4 FishShade(Varyings input, half faceSign, bool finPass)
{
    // 魚鰭（AQ-94）：身體在不透明 pass、魚鰭在 FishFinFeature 的透明 pass，看得到鰭後面的景物。
    // AQ-91 的 dither 裁切在淺景深下會擴成散景圓點，所以改成真正的透明混合並寫入深度。
    half fin = input.finMask;
    clip(finPass ? fin - 0.5h : 0.5h - fin);

    FishClipTextureAlpha(input.uv);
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
    // 花紋（AQ-95）：非虹彩的色帶與斑點，套在虹彩之前（虹彩仍疊在上面）；魚鰭不套用。
    if (!finPass)
    {
        // 個體差異（AQ-146）：色帶的中心高度與寬度、斑點的排列依每條魚不同。
        surfaceData.albedo = lerp(surfaceData.albedo, _PatternColor0.rgb, FishPatternBand(body, FishIndividualBand(_PatternBand0, _Individual.w, _Individual2.x), _PatternSoftness.x) * _PatternColor0.a);
        surfaceData.albedo = lerp(surfaceData.albedo, _PatternColor1.rgb, FishPatternBand(body, FishIndividualBand(_PatternBand1, _Individual.w, _Individual2.x), _PatternSoftness.y) * _PatternColor1.a);
        surfaceData.albedo = lerp(surfaceData.albedo, _PatternColor2.rgb, FishPatternBand(body, FishIndividualBand(_PatternBand2, _Individual.w, _Individual2.x), _PatternSoftness.z) * _PatternColor2.a);
        if (_SpotColor.a > 0.0 && _SpotParams.x > 0.0)
        {
            float4 spotParams = float4(_SpotParams.xyz, _SpotParams.w + _Individual2.w);
            half spot = FishSpotMask(input.restOS, body.z, spotParams) * FishPatternBand(body, _SpotRegion, 0.3);
            surfaceData.albedo = lerp(surfaceData.albedo, _SpotColor.rgb, spot * _SpotColor.a);
        }
    }
    // 個體體色差異（AQ-146）：色相、飽和度、明度，身體與魚鰭一起套用。
    surfaceData.albedo = FishIndividualAlbedo(surfaceData.albedo, _Individual);
    // 健康（AQ-113）：虛弱時底色與花紋褪成灰白，虹彩也減弱（在虹彩之前套用）。
    half sick = FishHealthFade(_Health);
    surfaceData.albedo = FishSickAlbedo(surfaceData.albedo, sick);
    if (_IridescenceParams.x > 0.0)
    {
        half mask = _IridescenceParams.w > 0.5
            ? SAMPLE_TEXTURE2D(_IridescenceMask, sampler_IridescenceMask, input.uv).r
            : FishIridescenceBand(body, FishIndividualBand(_IridescenceBand, _Individual.w, _Individual2.x));
        half k = saturate(mask * _IridescenceParams.x) * (1.0h - fin) * (1.0h - 0.8h * sick);
        float cosView = saturate(dot(inputData.normalWS, inputData.viewDirectionWS));
        half3 film = FishThinFilm(cosView, FishFilmThickness(body, _IridescenceParams.yz));
        surfaceData.albedo = lerp(surfaceData.albedo, film, k * 0.85h);
        surfaceData.metallic = lerp(surfaceData.metallic, 0.85h, k * 0.6h);
        surfaceData.smoothness = lerp(surfaceData.smoothness, max(surfaceData.smoothness, 0.8h), k);
    }
    // 透明後鰭後面的景物會透出來，不必再以壓暗漫反射模擬半透明。
    half3 finAlbedo = surfaceData.albedo;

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
    if (finPass)
    {
        // 虛弱的魚鰭較不透光、背光也較暗（AQ-113）。
        color.rgb += fin * (1.0h - 0.5h * _FinParams.x) * FishFinBacklight(inputData) * _FinTransmission.rgb * (_FinParams.y * finAlbedo)
            * (1.0h - 0.6h * sick);
        // 虛弱的魚鰭變得混濁、較不透明。
        color.a = lerp(FishFinAlpha(fin), 1.0h, 0.4h * sick);
        if (_BaseAlphaCutoff > 0.0) color.a *= albedo.a;
    }
    else
    {
        color.a = 1.0h;
    }
    color.rgb = MixFog(color.rgb, inputData.fogCoord);
    return color;
}

// 鰭是零厚度平片且兩個 pass 都是 Cull Off，背面 fragment 會沿用正面的
// 切線基底。三軸一起翻轉，背面的打光與法線貼圖方向才會正確。
half4 FishForwardFragment(Varyings input, FRONT_FACE_TYPE frontFace : FRONT_FACE_SEMANTIC) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    return FishShade(input, IS_FRONT_VFACE(frontFace, 1.0h, -1.0h), false);
}

half4 FishFinFragment(Varyings input, FRONT_FACE_TYPE frontFace : FRONT_FACE_SEMANTIC) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    return FishShade(input, IS_FRONT_VFACE(frontFace, 1.0h, -1.0h), true);
}

#endif

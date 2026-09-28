#ifndef AQUARIUM_FISH_SKIN_INCLUDED
#define AQUARIUM_FISH_SKIN_INCLUDED

// 魚皮的程序化效果（AQ-90）：鱗片法線與虹彩（簡化薄膜干涉）。
// 公式與 C# 的 Aquarium.Fish.FishSkin 逐行對應，Validate Fish Skin 以 compute shader 比對兩者。
// 只用原生 HLSL，可同時給一般 shader 與 compute shader include。
//
// 座標：一律用魚的靜止姿態物件座標（+Z 頭、+Y 背），不依賴網格 UV，匯入的外部模型也能用。
// along = 0 尾 ～ 1 頭；身體高度以體長的 15% 當作 ±1（燈科魚、孔雀魚的體高約為體長的 25～30%）。

#define FISH_SKIN_PI 3.14159265

// 虹彩細胞的鳥嘌呤晶體（n ≈ 1.83）夾在細胞質（n ≈ 1.33）中：相對折射率。
#define FISH_FILM_RELATIVE_INDEX 1.376

// ---------------------------------------------------------------
// 薄膜干涉：雙光束近似。光程差 2·n·d·cosθt，反射率 R(λ) = ½(1 − cos(2π·光程差/λ))，
// 以 R 650、G 532、B 450 nm 三個波長取樣。cosTheta 為觀看方向與法線的夾角餘弦。
// 回傳 0～1 的 RGB 反射色。
// ---------------------------------------------------------------
float3 FishThinFilm(float cosTheta, float thicknessNm)
{
    float sinT2 = (1.0 - saturate(cosTheta) * saturate(cosTheta)) / (FISH_FILM_RELATIVE_INDEX * FISH_FILM_RELATIVE_INDEX);
    float cosT = sqrt(saturate(1.0 - sinT2));
    float path = 2.0 * FISH_FILM_RELATIVE_INDEX * thicknessNm * cosT;
    float3 wavelength = float3(650.0, 532.0, 450.0);
    return 0.5 - 0.5 * cos(2.0 * FISH_SKIN_PI * path / wavelength);
}

// 身體座標：x = along（0 尾 ～ 1 頭），y = 高度（以體長 15% 為 1），z = 體長（公尺）。
float3 FishBodyCoords(float3 positionOS, float headZ, float tailZ)
{
    float bodyLength = max(headZ - tailZ, 1e-4);
    return float3(saturate((positionOS.z - tailZ) / bodyLength), positionOS.y / (0.15 * bodyLength), bodyLength);
}

// 程序化帶狀遮罩：band = (帶中心高度, 帶寬, 頭端起點 along, 尾端終點 along)，邊緣柔和。
float FishIridescenceBand(float3 body, float4 band)
{
    float vertical = 1.0 - smoothstep(band.y * 0.5, band.y * 0.5 + 0.15, abs(body.y - band.x));
    float head = 1.0 - smoothstep(band.z - 0.05, band.z + 0.02, body.x);
    float tail = smoothstep(band.w - 0.02, band.w + 0.08, body.x);
    return vertical * head * tail;
}

// 膜厚：沿身體從尾到頭在範圍內漸變，並隨高度略為起伏，帶子不會是單一色。
float FishFilmThickness(float3 body, float2 range)
{
    float t = saturate(body.x * 0.8 + 0.1 + 0.08 * sin(body.y * 3.1 + body.x * 7.3));
    return lerp(range.x, range.y, t);
}

// ---------------------------------------------------------------
// 鱗片：以沿身體（z）與高度（y）排成交錯排列的鱗片，每片的邊緣是一圈隆起（高斯環），
// 光線打在鱗片邊緣形成網紋，而不是每片中央一個亮點。環是對稱的，斜率在一個週期內的平均為零。
// 回傳高度場對 (z, y) 的斜率（以一片鱗片為單位的無因次值，最大約 0.6），乘上強度後擾動法線。
// scaleSize 為體長的比例、bodyLength 為體長（公尺）。
// ---------------------------------------------------------------
float2 FishScaleSlope(float3 positionOS, float bodyLength, float scaleSize)
{
    float size = max(scaleSize * bodyLength, 1e-5);
    float2 p = float2(positionOS.z, positionOS.y) / size;
    // 相鄰兩列錯開半片。
    float row = floor(p.y);
    p.x += 0.5 * fmod(abs(row), 2.0);
    float2 d = frac(p) - float2(0.5, 0.5);
    float dist = length(d);
    // 以半徑 0.45 片正規化；環的位置在 0.85、寬度 σ² = 0.02，整圈都落在格子內。
    float r = dist / 0.45;
    float x = r - 0.85;
    float f = exp(-x * x / 0.02);
    float dfdr = f * (-2.0 * x / 0.02);
    return dist > 1e-5 ? (d / dist) * dfdr * 0.1 : float2(0.0, 0.0);
}

// 程序化眼睛（AQ-91）：eyePosition = (沿身體 0 尾～1 頭, 高度 -1 腹～1 背)，radius 為體長的比例。
// 回傳 (r, dz, dy)：r = 到眼睛中心的距離 / 半徑（> 1 在眼睛外），dz、dy 為以半徑正規化的偏移（眼球凸面的法線用）。
float3 FishEyeCoords(float3 positionOS, float headZ, float tailZ, float2 eyePosition, float radius)
{
    float bodyLength = max(headZ - tailZ, 1e-4);
    float2 center = float2(tailZ + eyePosition.x * bodyLength, eyePosition.y * 0.15 * bodyLength);
    float r = max(radius * bodyLength, 1e-5);
    float2 d = (float2(positionOS.z, positionOS.y) - center) / r;
    return float3(length(d), d);
}

#endif

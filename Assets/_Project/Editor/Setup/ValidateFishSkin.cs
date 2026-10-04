using System;
using System.Runtime.InteropServices;
using Aquarium.Fish;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using Random = System.Random;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 魚皮的驗證（AQ-90），不更動場景與資產。
    /// ① GPU 與 C# 一致：以 compute shader 執行 FishSkin.hlsl，與 FishSkin 的 C# 公式比對。
    /// ② 薄膜干涉：燈科魚的膜厚正面看是藍到青；色相隨觀看角度改變；反射色在 0～1。
    /// ③ 帶狀遮罩：帶子內為 1、腹部與尾端外為 0。
    /// ④ 鱗片：斜率有起伏、整體平均接近 0（不會讓整條魚的法線偏向一邊）、沿身體以一片鱗片為週期重複。
    /// ⑤ 花紋（AQ-95）：色帶內為 1、外為 0，柔和寬度越大邊緣越寬；斑點的出現比例為 0 時全無、
    ///    斑點數量隨出現比例增加、換種子會換排列、左右兩側（x 正負）相同、遮罩在 0～1。
    /// </summary>
    public static class ValidateFishSkin
    {
        private const string ComputePath = "Assets/_Project/Editor/Setup/ValidateFishSkin.compute";
        private const int Count = 1024;

        [StructLayout(LayoutKind.Sequential)]
        private struct SkinSample
        {
            public float3 PositionOS;
            public float CosTheta;
            public float HeadZ;
            public float TailZ;
            public float ScaleSize;
            public float ThicknessMin;
            public float ThicknessMax;
            public float4 Band;
            public float Softness;
            public float4 Spot;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IndividualSample
        {
            public float3 Albedo;
            public float4 Individual;
            public float4 Band;
            public float Shift;
            public float Width;
            public float3 PositionOS;
            public float Fin;
            public float Stretch;
            public float RootZ;
        }

        [MenuItem("Aquarium/Validation/Validate Fish Skin")]
        public static void Run()
        {
            try
            {
                var parity = ValidateGpuParity();
                var film = ValidateFilm();
                ValidateBand();
                var scales = ValidateScales();
                var patterns = ValidatePatterns();
                var fins = ValidateFinMask();
                var health = ValidateHealth();
                var individual = ValidateIndividual();
                Debug.Log($"[AQ-90] 魚皮驗證通過：GPU 與 C# 最大差 {parity:E1}（含 AQ-95 花紋、AQ-113 健康）；{film}；帶狀遮罩內 1、腹部與尾端外 0；{scales}；{patterns}；{fins}；{health}；{individual}");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        private static float ValidateGpuParity()
        {
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(ComputePath);
            Require(shader != null, $"找不到 {ComputePath}");
            var random = new Random(90);
            float R(float min, float max) => min + (float)random.NextDouble() * (max - min);
            var samples = new SkinSample[Count];
            for (var i = 0; i < Count; i++)
                samples[i] = new SkinSample
                {
                    PositionOS = new float3(R(-0.01f, 0.01f), R(-0.008f, 0.008f), R(-0.04f, 0.03f)),
                    CosTheta = R(0f, 1f),
                    HeadZ = 0.027f,
                    TailZ = -0.043f,
                    ScaleSize = R(0.01f, 0.06f),
                    ThicknessMin = R(150f, 300f),
                    ThicknessMax = R(300f, 600f),
                    Band = new float4(R(-0.5f, 0.5f), R(0.1f, 0.6f), R(0.7f, 1f), R(0f, 0.4f)),
                    Softness = R(0.02f, 0.6f),
                    Spot = new float4(R(0.03f, 0.2f), R(0f, 1f), R(0.1f, 0.5f), random.Next(0, 1000)),
                };
            var sampleBuffer = new ComputeBuffer(Count, Marshal.SizeOf<SkinSample>());
            var resultBuffer = new ComputeBuffer(Count * 4, 16);
            var result = new float4[Count * 4];
            try
            {
                sampleBuffer.SetData(samples);
                var kernel = shader.FindKernel("SkinParity");
                shader.SetBuffer(kernel, "_Samples", sampleBuffer);
                shader.SetBuffer(kernel, "_Result", resultBuffer);
                shader.SetInt("_Count", Count);
                shader.Dispatch(kernel, (Count + 63) / 64, 1, 1);
                resultBuffer.GetData(result);
            }
            finally
            {
                sampleBuffer.Release();
                resultBuffer.Release();
            }

            var maxError = 0f;
            for (var i = 0; i < Count; i++)
            {
                var s = samples[i];
                var body = FishSkin.BodyCoords(s.PositionOS, s.HeadZ, s.TailZ);
                var thickness = FishSkin.FilmThickness(body, new float2(s.ThicknessMin, s.ThicknessMax));
                var film = FishSkin.ThinFilm(s.CosTheta, thickness);
                var band = FishSkin.IridescenceBand(body, s.Band);
                var slope = FishSkin.ScaleSlope(s.PositionOS, body.z, s.ScaleSize);
                var a = result[i * 4];
                var b = result[i * 4 + 1];
                var c = result[i * 4 + 2];
                var d = result[i * 4 + 3];
                // 健康（AQ-113）：以 cosTheta 當作健康值。
                var fade = FishSkin.HealthFade(s.CosTheta);
                maxError = math.max(maxError, math.abs(c.z - fade));
                maxError = math.max(maxError, math.cmax(math.abs(d.xyz - FishSkin.SickAlbedo(film, fade))));
                maxError = math.max(maxError, math.abs(c.x - FishSkin.PatternBand(body, s.Band, s.Softness)));
                maxError = math.max(maxError, math.abs(c.y - FishSkin.SpotMask(s.PositionOS, body.z, s.Spot)));
                maxError = math.max(maxError, math.cmax(math.abs(a - new float4(film, band))));
                // 鱗片斜率在鱗片邊緣附近對 frac 的捨入很敏感，以相對誤差比較。
                maxError = math.max(maxError, math.cmax(math.abs(b.xy - slope)) / math.max(1f, math.cmax(math.abs(slope))));
                maxError = math.max(maxError, math.abs(b.z - thickness) / thickness);
            }
            Require(maxError < 2e-3f, $"GPU 與 C# 不一致（最大差 {maxError:E2}）");
            return maxError;
        }

        /// <summary>
        /// 個體差異（AQ-146）：GPU 與 C# 一致；中性值（色相 0、倍率 1、延伸 0）完全不改變；
        /// 色相旋轉保持明度、飽和度倍率 0 變成灰階；魚鰭延伸時鰭根（遮罩 0.5）不動、鰭尖（遮罩 1）依比例延伸、身體不動。
        /// </summary>
        private static string ValidateIndividual()
        {
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(ComputePath);
            var random = new Random(146);
            float R(float min, float max) => min + (float)random.NextDouble() * (max - min);
            var samples = new IndividualSample[Count];
            for (var i = 0; i < Count; i++)
                samples[i] = new IndividualSample
                {
                    Albedo = new float3(R(0f, 1f), R(0f, 1f), R(0f, 1f)),
                    Individual = new float4(R(-0.6f, 0.6f), R(0.5f, 1.5f), R(0.7f, 1.3f), 0f),
                    Band = new float4(R(-0.5f, 0.5f), R(0.1f, 0.6f), R(0.7f, 1f), R(0f, 0.4f)),
                    Shift = R(-0.1f, 0.1f),
                    Width = R(0.7f, 1.3f),
                    PositionOS = new float3(R(-0.01f, 0.01f), R(-0.01f, 0.01f), R(-0.05f, 0.03f)),
                    Fin = R(0f, 1f),
                    Stretch = R(-0.3f, 0.3f),
                    RootZ = R(-0.04f, -0.02f),
                };
            var sampleBuffer = new ComputeBuffer(Count, Marshal.SizeOf<IndividualSample>());
            var resultBuffer = new ComputeBuffer(Count * 2, 16);
            var result = new float4[Count * 2];
            try
            {
                sampleBuffer.SetData(samples);
                var kernel = shader.FindKernel("IndividualParity");
                shader.SetBuffer(kernel, "_IndividualSamples", sampleBuffer);
                shader.SetBuffer(kernel, "_IndividualResult", resultBuffer);
                shader.SetInt("_Count", Count);
                shader.Dispatch(kernel, (Count + 63) / 64, 1, 1);
                resultBuffer.GetData(result);
            }
            finally
            {
                sampleBuffer.Release();
                resultBuffer.Release();
            }
            var maxError = 0f;
            for (var i = 0; i < Count; i++)
            {
                var s = samples[i];
                var body = FishSkin.BodyCoords(s.PositionOS, 0.027f, -0.043f);
                maxError = math.max(maxError, math.cmax(math.abs(result[i * 2].xyz - FishSkin.IndividualAlbedo(s.Albedo, s.Individual))));
                maxError = math.max(maxError, math.abs(result[i * 2].w - FishSkin.PatternBand(body, FishSkin.IndividualBand(s.Band, s.Shift, s.Width), 0.2f)));
                maxError = math.max(maxError, math.cmax(math.abs(result[i * 2 + 1].xyz - FishSkin.FinStretch(s.PositionOS, s.Fin, s.Stretch, s.RootZ))) / 0.05f);
            }
            Require(maxError < 2e-3f, $"個體差異的 GPU 與 C# 不一致（最大差 {maxError:E2}）");

            var neutral = new float4(0f, 1f, 1f, 0f);
            var color = new float3(0.2f, 0.45f, 0.8f);
            Require(math.cmax(math.abs(FishSkin.IndividualAlbedo(color, neutral) - color)) < 2e-3f, "中性的個體差異不應改變體色");
            var rotated = FishSkin.IndividualAlbedo(color, new float4(0.5f, 1f, 1f, 0f));
            var luma = new float3(0.299f, 0.587f, 0.114f);
            Require(math.abs(math.dot(rotated, luma) - math.dot(color, luma)) < 0.02f && math.cmax(math.abs(rotated - color)) > 0.05f, "色相旋轉應改變顏色但保持明度");
            var gray = FishSkin.IndividualAlbedo(color, new float4(0f, 0f, 1f, 0f));
            Require(math.cmax(gray) - math.cmin(gray) < 2e-3f, "飽和度倍率 0 應變成灰階");
            var root = new float3(0f, 0.008f, -0.01f);
            var tip = new float3(0f, 0.015f, -0.055f);
            Require(math.all(FishSkin.FinStretch(root, 0.5f, 0.2f, -0.04f) == root), "鰭根（遮罩 0.5）不應移動");
            Require(math.all(FishSkin.FinStretch(root, 0f, 0.2f, -0.04f) == root), "身體（遮罩 0）不應移動");
            var stretched = FishSkin.FinStretch(tip, 1f, 0.2f, -0.04f);
            Require(math.abs(stretched.y - tip.y * 1.2f) < 1e-6f && math.abs(stretched.z - (-0.04f - 0.015f * 1.2f)) < 1e-6f, "鰭尖應依比例延伸（尾鰭沿長軸）");
            return $"個體差異 GPU 與 C# 最大差 {maxError:E1}、中性不變、色相旋轉保持明度、魚鰭只延伸鰭尖";
        }

        /// <summary>
        /// 健康（AQ-113）：0.9 以上完全不變；越虛弱飽和度越低、越偏灰白，且單調；燈科魚的藍帶與紅色在健康 0.2 時明顯變淡；
        /// 健康造成的速度上限：0.9 以上等於衝刺速度（不受影響），0.2 時低於衝刺速度的一半。
        /// </summary>
        private static string ValidateHealth()
        {
            float Saturation(float3 c) => math.cmax(c) - math.cmin(c);
            var blue = new float3(0.05f, 0.35f, 0.9f);
            var red = new float3(0.75f, 0.08f, 0.05f);
            Require(math.all(FishSkin.SickAlbedo(blue, FishSkin.HealthFade(0.95f)) == blue), "健康 0.95 時體色不應改變");
            var previous = Saturation(red);
            for (var h = 0.9f; h >= 0f; h -= 0.1f)
            {
                var s = Saturation(FishSkin.SickAlbedo(red, FishSkin.HealthFade(h)));
                Require(s <= previous + 1e-5f, $"健康下降時飽和度應單調下降（健康 {h:F1}）");
                previous = s;
            }
            var sickBlue = FishSkin.SickAlbedo(blue, FishSkin.HealthFade(0.2f));
            var sickRed = FishSkin.SickAlbedo(red, FishSkin.HealthFade(0.2f));
            var blueRatio = Saturation(sickBlue) / Saturation(blue);
            var redRatio = Saturation(sickRed) / Saturation(red);
            Require(blueRatio < 0.5f && redRatio < 0.5f, $"健康 0.2 時藍帶與紅色應明顯變淡（飽和度剩 {blueRatio:P0}／{redRatio:P0}）");
            const float burst = 0.13f;
            Require(Math.Abs(FishSteering.VitalitySpeedLimit(burst, 0.95f) - burst) < 1e-6f, "健康時速度上限應等於衝刺速度");
            var weak = FishSteering.VitalitySpeedLimit(burst, 0.2f);
            Require(weak < burst * 0.5f, $"健康 0.2 時速度上限應低於衝刺速度的一半（{weak / burst:P0}）");
            return $"健康：0.9 以上不變、越虛弱越灰白（單調），健康 0.2 時藍帶與紅色的飽和度剩 {blueRatio:P0}／{redRatio:P0}，速度上限為衝刺速度的 {weak / burst:P0}";
        }

        private static string ValidateFilm()
        {
            // 燈科魚：膜厚 236 nm 正面看是藍到青（B 最亮、R 最暗）。
            var neon = FishSkin.ThinFilm(1f, 236f);
            Require(neon.z > 0.8f && neon.z > neon.x * 3f, $"燈科魚的膜厚正面看應是藍到青（RGB {neon}）");
            // 色相隨角度改變：同一個膜厚從正面轉到斜看（cos 0.35），色相差 20° 以上。
            var front = FishSkin.ThinFilm(1f, 300f);
            var grazing = FishSkin.ThinFilm(0.35f, 300f);
            var hueShift = HueDistance(front, grazing);
            Require(hueShift > 20f, $"色相沒有隨觀看角度改變（{hueShift:F1}°）");
            for (var cos = 0f; cos <= 1f; cos += 0.05f)
            for (var d = 100f; d <= 800f; d += 50f)
            {
                var c = FishSkin.ThinFilm(cos, d);
                Require(math.all(c >= 0f) && math.all(c <= 1f), "反射色超出 0～1");
            }
            return $"燈科魚 236 nm 正面 RGB ({neon.x:F2}, {neon.y:F2}, {neon.z:F2})、300 nm 正面到斜看色相偏移 {hueShift:F0}°";
        }

        private static void ValidateBand()
        {
            var band = new float4(0.2f, 0.18f, 0.95f, 0.3f);
            Require(FishSkin.IridescenceBand(new float3(0.6f, 0.2f, 0.035f), band) > 0.99f, "帶子中間的遮罩應為 1");
            Require(FishSkin.IridescenceBand(new float3(0.6f, -0.8f, 0.035f), band) < 1e-3f, "腹部的遮罩應為 0");
            Require(FishSkin.IridescenceBand(new float3(0.1f, 0.2f, 0.035f), band) < 1e-3f, "尾端外的遮罩應為 0");
        }

        private static string ValidatePatterns()
        {
            // 色帶：燈科魚的紅帶（下半身、身體中段到尾柄）。
            var band = new float4(-0.42f, 0.62f, 0.56f, 0.1f);
            Require(FishSkin.PatternBand(new float3(0.33f, -0.42f, 0.035f), band, 0.18f) > 0.99f, "色帶中間的遮罩應為 1");
            Require(FishSkin.PatternBand(new float3(0.33f, 0.6f, 0.035f), band, 0.18f) < 1e-3f, "色帶上方（背部）的遮罩應為 0");
            Require(FishSkin.PatternBand(new float3(0.8f, -0.42f, 0.035f), band, 0.18f) < 1e-3f, "色帶頭端之外的遮罩應為 0");
            Require(FishSkin.PatternBand(new float3(0.02f, -0.42f, 0.035f), band, 0.18f) < 1e-3f, "色帶尾端之外的遮罩應為 0");
            // 柔和寬度越大，帶緣外側的遮罩越高。
            var edge = new float3(0.33f, -0.42f + 0.31f + 0.1f, 0.035f);
            Require(FishSkin.PatternBand(edge, band, 0.4f) > FishSkin.PatternBand(edge, band, 0.1f), "柔和寬度沒有加寬邊緣");

            // 斑點：在身體側面取樣，統計遮罩 > 0.5 的比例。
            const float bodyLength = 0.06f;
            float Coverage(float4 spot)
            {
                var hit = 0;
                var total = 0;
                for (var z = -0.03f; z < 0.03f; z += 0.0005f)
                for (var y = -0.008f; y < 0.008f; y += 0.0005f)
                {
                    var m = FishSkin.SpotMask(new float3(0.004f, y, z), bodyLength, spot);
                    Require(m >= 0f && m <= 1f, "斑點遮罩超出 0～1");
                    Require(math.abs(m - FishSkin.SpotMask(new float3(-0.004f, y, z), bodyLength, spot)) < 1e-6f, "斑點左右兩側不一致");
                    if (m > 0.5f) hit++;
                    total++;
                }
                return (float)hit / total;
            }
            var none = Coverage(new float4(0.07f, 0f, 0.28f, 7f));
            var half = Coverage(new float4(0.07f, 0.55f, 0.28f, 7f));
            var full = Coverage(new float4(0.07f, 1f, 0.28f, 7f));
            Require(none == 0f, "出現比例 0 時仍有斑點");
            Require(half > 0.03f && full > half * 1.4f, $"斑點數量沒有隨出現比例增加（0.55：{half:P1}、1：{full:P1}）");
            var reseeded = 0;
            for (var z = -0.03f; z < 0.03f; z += 0.001f)
                if ((FishSkin.SpotMask(new float3(0f, 0.002f, z), bodyLength, new float4(0.07f, 0.55f, 0.28f, 7f)) > 0.5f) !=
                    (FishSkin.SpotMask(new float3(0f, 0.002f, z), bodyLength, new float4(0.07f, 0.55f, 0.28f, 8f)) > 0.5f)) reseeded++;
            Require(reseeded > 3, "換種子沒有改變斑點排列");
            return $"花紋色帶內 1、外 0；斑點覆蓋率（出現比例 0／0.55／1）{none:P0}／{half:P1}／{full:P1}，左右一致、換種子換排列";
        }

        private static string ValidateScales()
        {
            const float bodyLength = 0.07f;
            const float scaleSize = 0.03f;
            var size = scaleSize * bodyLength;
            var sum = float2.zero;
            var maxSlope = 0f;
            var samples = 0;
            for (var z = -0.03f; z < 0.02f; z += size / 17f)
            for (var y = -0.006f; y < 0.006f; y += size / 13f)
            {
                var slope = FishSkin.ScaleSlope(new float3(0f, y, z), bodyLength, scaleSize);
                sum += slope;
                maxSlope = math.max(maxSlope, math.length(slope));
                samples++;
                // 沿身體移動兩片（兩列錯開半片，所以兩片後回到同一個相位）：斜率相同。
                var repeated = FishSkin.ScaleSlope(new float3(0f, y, z + 2f * size), bodyLength, scaleSize);
                Require(math.length(repeated - slope) < 1e-2f * math.max(1f, math.length(slope)), "鱗片沒有以固定週期重複");
            }
            var mean = math.length(sum / samples);
            Require(maxSlope > 0.4f, $"鱗片斜率太小（最大 {maxSlope:F2}）");
            Require(mean < maxSlope * 0.05f, $"鱗片斜率的平均偏向一邊（平均 {mean:F2}、最大 {maxSlope:F2}）");
            return $"鱗片斜率最大 {maxSlope:F2}、平均 {mean:F3}，以一片為週期重複";
        }

        /// <summary>
        /// 魚鰭遮罩（AQ-91）：程序化網格（Fish_Basic、AQ-96 的 Fish_NeonTetra）有 UV2，身體頂點為 0、魚鰭頂點為 1；
        /// 尾鰭（身體後端之後）、背鰭與脂鰭（身體頂端之上）、臀鰭（身體底部之下）的頂點都標成魚鰭。
        /// </summary>
        private static string ValidateFinMask() =>
            ValidateFinMask("Fish_Basic") + "；" + ValidateFinMask("Fish_NeonTetra");

        private static string ValidateFinMask(string name)
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>($"Assets/_Project/Art/Meshes/{name}.asset");
            Require(mesh != null, $"找不到 {name} 網格，請先執行 Generate Fish Mesh");
            Require(mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1), $"{name} 沒有 UV2 魚鰭遮罩");
            var masks = new System.Collections.Generic.List<Vector2>();
            mesh.GetUVs(1, masks);
            var vertices = mesh.vertices;
            float bodyTail = float.PositiveInfinity, bodyTop = float.NegativeInfinity, bodyBottom = float.PositiveInfinity;
            var fins = 0;
            for (var i = 0; i < vertices.Length; i++)
            {
                Require(masks[i].x == 0f || masks[i].x == 1f, "魚鰭遮罩應為 0 或 1");
                if (masks[i].x > 0.5f) { fins++; continue; }
                bodyTail = math.min(bodyTail, vertices[i].z);
                bodyTop = math.max(bodyTop, vertices[i].y);
                bodyBottom = math.min(bodyBottom, vertices[i].y);
            }
            for (var i = 0; i < vertices.Length; i++)
                if (vertices[i].z < bodyTail - 1e-4f || vertices[i].y > bodyTop + 1e-4f || vertices[i].y < bodyBottom - 1e-4f)
                    Require(masks[i].x > 0.5f, $"身體範圍外的頂點沒有標成魚鰭（{vertices[i]}）");
            Require(fins > 0, "沒有任何魚鰭頂點");
            return $"{name} 魚鰭遮罩：{fins}／{vertices.Length} 個頂點為魚鰭，身體範圍外的都已標記";
        }

        private static float HueDistance(float3 a, float3 b)
        {
            Color.RGBToHSV(new Color(a.x, a.y, a.z), out var ha, out _, out _);
            Color.RGBToHSV(new Color(b.x, b.y, b.z), out var hb, out _, out _);
            var d = math.abs(ha - hb) * 360f;
            return math.min(d, 360f - d);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-90] " + message);
        }
    }
}

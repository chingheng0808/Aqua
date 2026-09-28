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
                var fins = ValidateFinMask();
                Debug.Log($"[AQ-90] 魚皮驗證通過：GPU 與 C# 最大差 {parity:E1}；{film}；帶狀遮罩內 1、腹部與尾端外 0；{scales}；{fins}");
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
                };
            var sampleBuffer = new ComputeBuffer(Count, Marshal.SizeOf<SkinSample>());
            var resultBuffer = new ComputeBuffer(Count * 2, 16);
            var result = new float4[Count * 2];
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
                var a = result[i * 2];
                var b = result[i * 2 + 1];
                maxError = math.max(maxError, math.cmax(math.abs(a - new float4(film, band))));
                // 鱗片斜率在鱗片邊緣附近對 frac 的捨入很敏感，以相對誤差比較。
                maxError = math.max(maxError, math.cmax(math.abs(b.xy - slope)) / math.max(1f, math.cmax(math.abs(slope))));
                maxError = math.max(maxError, math.abs(b.z - thickness) / thickness);
            }
            Require(maxError < 2e-3f, $"GPU 與 C# 不一致（最大差 {maxError:E2}）");
            return maxError;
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
        /// 魚鰭遮罩（AQ-91）：Fish_Basic 網格有 UV2，身體頂點為 0、魚鰭頂點為 1；
        /// 尾鰭（身體後端之後）與背鰭（身體頂端之上）的頂點都標成魚鰭。
        /// </summary>
        private static string ValidateFinMask()
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/_Project/Art/Meshes/Fish_Basic.asset");
            Require(mesh != null, "找不到 Fish_Basic 網格，請先執行 Generate Fish Mesh");
            Require(mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1), "Fish_Basic 沒有 UV2 魚鰭遮罩");
            var masks = new System.Collections.Generic.List<Vector2>();
            mesh.GetUVs(1, masks);
            var vertices = mesh.vertices;
            float bodyTail = float.PositiveInfinity, bodyTop = float.NegativeInfinity;
            var fins = 0;
            for (var i = 0; i < vertices.Length; i++)
            {
                Require(masks[i].x == 0f || masks[i].x == 1f, "魚鰭遮罩應為 0 或 1");
                if (masks[i].x > 0.5f) { fins++; continue; }
                bodyTail = math.min(bodyTail, vertices[i].z);
                bodyTop = math.max(bodyTop, vertices[i].y);
            }
            for (var i = 0; i < vertices.Length; i++)
                if (vertices[i].z < bodyTail - 1e-4f || vertices[i].y > bodyTop + 1e-4f)
                    Require(masks[i].x > 0.5f, $"身體範圍外的頂點沒有標成魚鰭（{vertices[i]}）");
            Require(fins > 0, "沒有任何魚鰭頂點");
            return $"Fish_Basic 魚鰭遮罩：{fins}／{vertices.Length} 個頂點為魚鰭，身體範圍外的都已標記";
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

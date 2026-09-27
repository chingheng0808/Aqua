using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 以程式產生水草網格（AQ-57）。固定亂數種子，重跑結果一致；覆寫既有資產以保留 GUID。
    /// 頂點格式見 <see cref="Aquarium.Plants.PlantProfile"/>。
    /// </summary>
    public static class GeneratePlantMeshes
    {
        internal const string MeshFolder = "Assets/_Project/Art/Meshes/Plants";
        internal const int StemVariantCount = 4;
        internal const int RibbonVariantCount = 3;
        internal const int CarpetVariantCount = 4;
        internal const int MossVariantCount = 3;
        /// <summary>草皮每叢的三角形預算：要以 instancing 鋪上數千叢。</summary>
        private const int CarpetTriangleBudget = 200;
        /// <summary>莫絲每團的三角形預算：一根沉木上會刷幾百團。</summary>
        private const int MossTriangleBudget = 420;

        internal static string StemMeshPath(int variant) => $"{MeshFolder}/Plant_Rotala_{variant}.asset";
        internal static string RibbonMeshPath(int variant) => $"{MeshFolder}/Plant_Vallisneria_{variant}.asset";
        internal static string CarpetMeshPath(int variant) => $"{MeshFolder}/Plant_Eleocharis_{variant}.asset";
        internal static string MossMeshPath(int variant) => $"{MeshFolder}/Plant_JavaMoss_{variant}.asset";

        [MenuItem("Aquarium/Setup/Generate Plant Meshes")]
        public static void Run()
        {
            Directory.CreateDirectory(MeshFolder);
            AssetDatabase.Refresh();
            var report = new List<string>();
            for (var v = 0; v < StemVariantCount; v++)
            {
                var mesh = BuildRotalaClump(v);
                report.Add($"　{Path.GetFileName(StemMeshPath(v))}：{mesh.vertexCount} 頂點、{mesh.triangles.Length / 3} 三角形、高 {mesh.bounds.max.y * 100f:F1} cm");
                SaveMesh(mesh, StemMeshPath(v));
            }
            for (var v = 0; v < RibbonVariantCount; v++)
            {
                var mesh = BuildVallisneria(v);
                report.Add($"　{Path.GetFileName(RibbonMeshPath(v))}：{mesh.vertexCount} 頂點、{mesh.triangles.Length / 3} 三角形、高 {mesh.bounds.max.y * 100f:F1} cm");
                SaveMesh(mesh, RibbonMeshPath(v));
            }
            for (var v = 0; v < CarpetVariantCount; v++)
            {
                var mesh = BuildEleocharisTuft(v);
                var triangles = mesh.triangles.Length / 3;
                report.Add($"　{Path.GetFileName(CarpetMeshPath(v))}：{mesh.vertexCount} 頂點、{triangles} 三角形（預算 {CarpetTriangleBudget}）、高 {mesh.bounds.max.y * 100f:F1} cm");
                if (triangles > CarpetTriangleBudget) Debug.LogError($"[Aquarium] 草皮網格 {CarpetMeshPath(v)} 超出三角形預算：{triangles} > {CarpetTriangleBudget}");
                SaveMesh(mesh, CarpetMeshPath(v));
            }
            for (var v = 0; v < MossVariantCount; v++)
            {
                var mesh = BuildJavaMoss(v);
                var triangles = mesh.triangles.Length / 3;
                report.Add($"　{Path.GetFileName(MossMeshPath(v))}：{mesh.vertexCount} 頂點、{triangles} 三角形（預算 {MossTriangleBudget}）、高 {mesh.bounds.max.y * 100f:F1} cm");
                if (triangles > MossTriangleBudget) Debug.LogError($"[Aquarium] 莫絲網格 {MossMeshPath(v)} 超出三角形預算：{triangles} > {MossTriangleBudget}");
                SaveMesh(mesh, MossMeshPath(v));
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[Aquarium] 水草網格已產生：\n" + string.Join("\n", report));
        }

        // ------------------------------------------------------------------
        // 有莖草：紅蝴蝶（Rotala rotundifolia）
        // ------------------------------------------------------------------

        /// <summary>一個變體是 3 根莖的一小叢，高度 10～15 cm；種植時通常成叢，減少 instance 數量。</summary>
        private static Mesh BuildRotalaClump(int variant)
        {
            var random = new System.Random(5700 + variant * 31);
            var builder = new PlantMeshBuilder();
            var clumpHeight = Mathf.Lerp(0.10f, 0.15f, variant / (float)(StemVariantCount - 1));
            const int Stems = 3;
            for (var s = 0; s < Stems; s++)
            {
                var angle = (s / (float)Stems + Range(random, -0.08f, 0.08f)) * Mathf.PI * 2f;
                var radius = s == 0 ? Range(random, 0f, 0.002f) : Range(random, 0.004f, 0.008f);
                var root = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                var height = clumpHeight * (s == 0 ? 1f : Range(random, 0.72f, 0.92f));
                // 外側的莖往外傾，整叢像一束。
                var lean = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (s == 0 ? Range(random, 0.02f, 0.05f) : Range(random, 0.08f, 0.16f));
                AddRotalaStem(builder, random, root, height, lean);
            }
            return builder.Build($"Plant_Rotala_{variant}");
        }

        private static void AddRotalaStem(PlantMeshBuilder builder, System.Random random, Vector3 root, float height, Vector3 lean)
        {
            const int SpineSegments = 16;
            var bendPhase = Range(random, 0f, Mathf.PI * 2f);
            var bendAxis = new Vector3(Mathf.Cos(bendPhase), 0f, Mathf.Sin(bendPhase));
            var spine = new List<Vector3>(SpineSegments + 1);
            var radii = new List<float>(SpineSegments + 1);
            var ringColors = new List<Color>(SpineSegments + 1);
            for (var i = 0; i <= SpineSegments; i++)
            {
                var t = i / (float)SpineSegments;
                // 整體外傾加上輕微 S 形，頂端略往上翹回。
                var offset = lean * (height * Mathf.Pow(t, 1.5f)) + bendAxis * (0.004f * Mathf.Sin(t * Mathf.PI * 1.4f));
                spine.Add(root + offset + Vector3.up * (height * t));
                radii.Add(Mathf.Lerp(0.0013f, 0.0007f, t));
                ringColors.Add(StemColor(t));
            }
            builder.AddTube(spine, radii, ringColors, 5, (float)random.NextDouble());

            // 節：從 1.5 cm 高開始（下段常是光禿的莖），節距越往上越短，頂端葉片密集成冠。
            var h = 0.015f;
            var pairAngle = Range(random, 0f, 180f);
            while (h < height * 0.985f)
            {
                var t = h / height;
                var node = SpineAt(spine, t);
                var stemDirection = (SpineAt(spine, Mathf.Min(1f, t + 0.02f)) - SpineAt(spine, Mathf.Max(0f, t - 0.02f))).normalized;
                var leafLength = Mathf.Lerp(0.010f, 0.004f, Mathf.Pow(t, 1.4f)) * Range(random, 0.9f, 1.1f);
                // 下方的葉子幾乎平展，頂端的葉子往上收攏。
                var spread = Mathf.Lerp(72f, 28f, Mathf.Pow(t, 1.8f)) * Mathf.Deg2Rad;
                for (var k = 0; k < 2; k++)
                {
                    var azimuth = (pairAngle + k * 180f) * Mathf.Deg2Rad;
                    var radial = Vector3.ProjectOnPlane(new Vector3(Mathf.Cos(azimuth), 0f, Mathf.Sin(azimuth)), stemDirection).normalized;
                    var direction = stemDirection * Mathf.Cos(spread) + radial * Mathf.Sin(spread);
                    var side = Vector3.Cross(stemDirection, radial);
                    var (baseColor, tipColor) = LeafColors(t, (float)random.NextDouble());
                    builder.AddLeaf(node + radial * 0.001f, direction, side, leafLength, leafLength * 0.4f,
                        RoundLeaf, cup: 0.25f, droop: Mathf.Lerp(0.18f, 0.02f, t),
                        baseColor, tipColor, (float)random.NextDouble(), lengthSegments: 3, widthSegments: 2,
                        thickness: Mathf.Lerp(0.8f, 0.45f, t));
                }
                // 十字對生：相鄰兩對葉子轉 90 度。
                pairAngle += 90f + Range(random, -8f, 8f);
                h += Mathf.Lerp(0.009f, 0.0025f, Mathf.Pow(t, 1.2f)) * Range(random, 0.9f, 1.1f);
            }
        }

        // ------------------------------------------------------------------
        // 帶狀葉：苦草（Vallisneria）
        // ------------------------------------------------------------------

        /// <summary>
        /// 一株 5～9 片長帶狀葉，從根部略往外放射，高 20～28 cm（缸後段底砂較高，太長會伸出水面）。
        /// 沿葉長切 18 段，vertex 擺動才彎得出平滑的弧線；葉片很薄，逆光時透光明顯。
        /// </summary>
        private static Mesh BuildVallisneria(int variant)
        {
            var random = new System.Random(5800 + variant * 37);
            var builder = new PlantMeshBuilder();
            var leaves = 5 + variant * 2;
            var tallest = Mathf.Lerp(0.22f, 0.28f, variant / (float)(RibbonVariantCount - 1));
            for (var i = 0; i < leaves; i++)
            {
                var azimuth = (i / (float)leaves + Range(random, -0.1f, 0.1f)) * Mathf.PI * 2f;
                var outward = new Vector3(Mathf.Cos(azimuth), 0f, Mathf.Sin(azimuth));
                var tilt = Range(random, 4f, 16f) * Mathf.Deg2Rad;
                var direction = Vector3.up * Mathf.Cos(tilt) + outward * Mathf.Sin(tilt);
                // 葉面大致朝外，帶一點隨機扭轉。
                var side = Quaternion.AngleAxis(Range(random, -35f, 35f), direction) * Vector3.Cross(Vector3.up, outward);
                var length = tallest * Range(random, 0.7f, 1f);
                var width = Range(random, 0.0025f, 0.004f);
                var green = new Color(0.22f, 0.48f, 0.14f) * Range(random, 0.9f, 1.08f);
                var tip = Color.Lerp(green, new Color(0.45f, 0.6f, 0.2f), 0.35f);
                builder.AddLeaf(outward * 0.0015f, direction, side, length, width, RibbonLeaf,
                    cup: 0.15f, droop: Range(random, 0.02f, 0.07f), green, tip, (float)random.NextDouble(),
                    lengthSegments: 18, widthSegments: 1, thickness: 0.4f);
            }
            return builder.Build($"Plant_Vallisneria_{variant}");
        }

        /// <summary>苦草葉：基部略窄，幾乎等寬，最後 12% 收成圓鈍的葉尖。</summary>
        private static float RibbonLeaf(float t) =>
            Mathf.Lerp(0.6f, 1f, Mathf.SmoothStep(0f, 0.06f, t)) * (t < 0.88f ? 1f : Mathf.Lerp(1f, 0.2f, (t - 0.88f) / 0.12f));

        // ------------------------------------------------------------------
        // 前景草皮：牛毛氈（Eleocharis）
        // ------------------------------------------------------------------

        /// <summary>一叢約 12 根針狀葉，高 3～6 cm，從直徑約 6 mm 的基部往外微彎。面數壓在預算內。</summary>
        private static Mesh BuildEleocharisTuft(int variant)
        {
            var random = new System.Random(5900 + variant * 41);
            var builder = new PlantMeshBuilder();
            var needles = 11 + variant % 3;
            var tallest = Mathf.Lerp(0.035f, 0.06f, variant / (float)(CarpetVariantCount - 1));
            for (var i = 0; i < needles; i++)
            {
                var azimuth = Range(random, 0f, Mathf.PI * 2f);
                var outward = new Vector3(Mathf.Cos(azimuth), 0f, Mathf.Sin(azimuth));
                var root = outward * Range(random, 0f, 0.003f);
                var tilt = Range(random, 3f, 22f) * Mathf.Deg2Rad;
                var direction = Vector3.up * Mathf.Cos(tilt) + outward * Mathf.Sin(tilt);
                var side = Vector3.Cross(Vector3.up, outward);
                var length = tallest * Range(random, 0.55f, 1f);
                var baseColor = new Color(0.36f, 0.58f, 0.2f) * Range(random, 0.9f, 1.1f);
                var tipColor = new Color(0.3f, 0.62f, 0.16f);
                builder.AddLeaf(root, direction, side, length, 0.00035f, Needle,
                    cup: 0f, droop: Range(random, 0.03f, 0.12f), baseColor, tipColor, (float)random.NextDouble(),
                    lengthSegments: 4, widthSegments: 1, thickness: 0.7f);
            }
            return builder.Build($"Plant_Eleocharis_{variant}");
        }

        // ------------------------------------------------------------------
        // 附生：莫絲（Taxiphyllum barbieri，AQ-75）
        // ------------------------------------------------------------------

        /// <summary>
        /// 一團約 2.5～3.5 cm 寬、1 cm 高的莫絲：20 多根細絲從中心往外斜長並拱垂，每根再分出兩根側枝，
        /// 整體像一小撮蓬鬆的絲團。原點在附著點，+Y 為表面法線；種在沉木側面時整團沿法線朝外。
        /// </summary>
        private static Mesh BuildJavaMoss(int variant)
        {
            var random = new System.Random(6000 + variant * 43);
            var builder = new PlantMeshBuilder();
            var filaments = 20 + variant * 2;
            var reach = Mathf.Lerp(0.012f, 0.017f, variant / (float)(MossVariantCount - 1));
            for (var i = 0; i < filaments; i++)
            {
                var azimuth = (i / (float)filaments + Range(random, -0.2f, 0.2f)) * Mathf.PI * 2f;
                var outward = new Vector3(Mathf.Cos(azimuth), 0f, Mathf.Sin(azimuth));
                var root = outward * Range(random, 0f, 0.004f) + Vector3.up * Range(random, 0f, 0.002f);
                // 仰角 15～65 度：大多往外攤，少數往上翹，團塊中間較厚。
                var elevation = Range(random, 15f, 65f) * Mathf.Deg2Rad;
                var direction = outward * Mathf.Cos(elevation) + Vector3.up * Mathf.Sin(elevation);
                var side = Quaternion.AngleAxis(Range(random, -60f, 60f), direction) * Vector3.Cross(Vector3.up, outward);
                var length = reach * Range(random, 0.6f, 1f);
                var (baseColor, tipColor) = MossColors((float)random.NextDouble());
                var droop = Range(random, 0.15f, 0.35f);
                builder.AddLeaf(root, direction, side, length, 0.0006f, MossFrond, cup: 0.1f, droop: droop,
                    baseColor, tipColor, (float)random.NextDouble(), lengthSegments: 3, widthSegments: 1, thickness: 0.45f);
                // 兩根側枝：從主絲的 40%、70% 處分出，往兩側偏 30～50 度。
                for (var b = 0; b < 2; b++)
                {
                    var t = b == 0 ? 0.4f : 0.7f;
                    var at = root + direction * (length * t) - Vector3.up * (droop * length * t * t);
                    var turn = (b == 0 ? 1f : -1f) * Range(random, 30f, 50f);
                    var branch = Quaternion.AngleAxis(turn, Vector3.up) * direction;
                    builder.AddLeaf(at, branch, side, length * Range(random, 0.35f, 0.5f), 0.0005f, MossFrond, cup: 0.1f,
                        droop: droop * 0.8f, baseColor, tipColor, (float)random.NextDouble(), lengthSegments: 2, widthSegments: 1,
                        thickness: 0.4f);
                }
            }
            return builder.Build($"Plant_JavaMoss_{variant}");
        }

        /// <summary>莫絲的細枝：基部略窄，往末端緩慢收細（小葉片排成的羽狀枝，遠看是一條細帶）。</summary>
        private static float MossFrond(float t) => Mathf.Lerp(0.6f, 1f, Mathf.Clamp01(t / 0.2f)) * (1f - t * 0.55f);

        /// <summary>莫絲是偏暗的深綠，新芽（末端）較亮、帶一點黃綠。</summary>
        private static (Color baseColor, Color tipColor) MossColors(float jitter)
        {
            var dark = new Color(0.12f, 0.28f, 0.07f) * Mathf.Lerp(0.85f, 1.1f, jitter);
            var tip = Color.Lerp(dark, new Color(0.3f, 0.5f, 0.12f), 0.65f);
            return (dark, tip);
        }

        /// <summary>針狀葉：由基部往葉尖逐漸收尖。</summary>
        private static float Needle(float t) => Mathf.Pow(1f - t * 0.92f, 0.7f);

        /// <summary>紅蝴蝶的圓葉：基部略窄、中段最寬、葉尖圓鈍。</summary>
        private static float RoundLeaf(float t) => Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Lerp(0.04f, 0.96f, t)), 0.7f) * Mathf.Lerp(0.85f, 1f, t);

        private static Color StemColor(float t) =>
            Color.Lerp(new Color(0.32f, 0.36f, 0.16f), new Color(0.6f, 0.26f, 0.24f), Mathf.SmoothStep(0.45f, 1f, t));

        /// <summary>下段綠、中段黃綠、頂端（約上 30%）轉成粉紅偏紅，這是紅蝴蝶在強光下的典型色。</summary>
        private static (Color baseColor, Color tipColor) LeafColors(float t, float jitter)
        {
            var green = new Color(0.20f, 0.46f, 0.13f);
            var yellowGreen = new Color(0.42f, 0.55f, 0.16f);
            var pink = new Color(0.72f, 0.33f, 0.34f);
            var body = t < 0.55f
                ? Color.Lerp(green, yellowGreen, t / 0.55f)
                : Color.Lerp(yellowGreen, pink, Mathf.SmoothStep(0f, 1f, (t - 0.55f) / 0.35f));
            body *= Mathf.Lerp(0.9f, 1.08f, jitter);
            // 葉緣與葉尖比基部略紅。
            var tip = Color.Lerp(body, pink, Mathf.SmoothStep(0.35f, 0.9f, t) * 0.5f);
            return (body, tip);
        }

        private static Vector3 SpineAt(List<Vector3> spine, float t)
        {
            var f = Mathf.Clamp01(t) * (spine.Count - 1);
            var i = Mathf.Min((int)f, spine.Count - 2);
            return Vector3.Lerp(spine[i], spine[i + 1], f - i);
        }

        private static float Range(System.Random random, float min, float max) => min + (float)random.NextDouble() * (max - min);

        private static void SaveMesh(Mesh mesh, string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                // 覆寫既有資產而非重建，GUID 不變，Profile 與場景的引用不會斷。
                EditorUtility.CopySerialized(mesh, existing);
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(mesh);
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, path);
            }
        }
    }
}

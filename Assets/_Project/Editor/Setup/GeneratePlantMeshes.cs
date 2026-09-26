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

        internal static string StemMeshPath(int variant) => $"{MeshFolder}/Plant_Rotala_{variant}.asset";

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

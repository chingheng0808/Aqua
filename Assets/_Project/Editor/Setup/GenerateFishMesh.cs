using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 產生程序化的魚體 mesh，作為擺動 shader 的載體。
    ///
    /// 軸向慣例：+Z 為前方（頭），原點在身體中心。
    /// 沿長軸的段數要足夠，否則 sine 擺動會呈現折線而不是平滑彎曲。
    /// </summary>
    public static class GenerateFishMesh
    {
        private const string MeshFolder = "Assets/_Project/Art/Meshes";
        private const string MeshPath = MeshFolder + "/Fish_Basic.asset";

        // --- 尺寸（公尺）---
        /// <summary>體長，不含尾鰭。</summary>
        private const float BodyLength = 0.05f;

        /// <summary>魚體側扁：高度明顯大於寬度。</summary>
        private const float MaxHalfHeight = 0.0075f;
        private const float MaxHalfWidth = 0.0035f;

        // --- 分段 ---
        /// <summary>沿長軸的段數。太少會讓 sine 擺動變成折線。</summary>
        private const int LengthSegments = 24;

        /// <summary>每個剖面的環狀分段數。</summary>
        private const int RadialSegments = 10;

        // --- 側影 ---
        /// <summary>最寬處在身體的哪個比例（0 = 頭，1 = 尾柄）。</summary>
        private const float PeakU = 0.28f;

        /// <summary>頭部端點的剖面比例，不為 0 以避免退化三角形。</summary>
        private const float HeadScale = 0.10f;

        /// <summary>尾柄的剖面比例。</summary>
        private const float PeduncleScale = 0.18f;

        // --- 鰭 ---
        private const float TailFinLength = 0.018f;
        private const float TailFinHalfHeight = 0.011f;

        /// <summary>尾鰭中央內凹的深度比例，形成分叉。</summary>
        private const float TailForkRatio = 0.4f;

        private const float DorsalFrontU = 0.34f;
        private const float DorsalRearU = 0.64f;
        private const float DorsalPeakU = 0.46f;
        private const float DorsalHeight = 0.006f;

        private const float HalfLength = BodyLength * 0.5f;

        [MenuItem("Aquarium/Setup/Generate Fish Mesh")]
        public static void Run()
        {
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();

            BuildBody(vertices, uvs, triangles);
            var bodyVertexCount = vertices.Count;
            BuildTailFin(vertices, uvs, triangles);
            BuildDorsalFin(vertices, uvs, triangles);

            // UV2.x = 魚鰭遮罩（AQ-91）：身體 0、魚鰭 1，FishSwim 以此做鰭的透光與半透明，並排除鱗片與虹彩。
            var masks = new List<Vector2>(vertices.Count);
            for (var i = 0; i < vertices.Count; i++) masks.Add(new Vector2(i < bodyVertexCount ? 0f : 1f, 0f));

            var mesh = new Mesh { name = "Fish_Basic" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, masks);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();

            SaveMesh(mesh);

            Debug.Log(
                $"[Aquarium] Generate Fish Mesh：完成\n" +
                $"{MeshPath}\n" +
                $"頂點 {mesh.vertexCount}、三角形 {mesh.triangles.Length / 3}，" +
                $"體長 {BodyLength * 100f:0.#} 公分（含尾鰭 {(BodyLength + TailFinLength) * 100f:0.#} 公分）");
        }

        // ------------------------------------------------------------------
        // 身體
        // ------------------------------------------------------------------

        /// <summary>
        /// 紡錘形的剖面比例：頭部以橢圓弧平滑張開，過了最寬處再以冪次收細到尾柄。
        /// </summary>
        private static float BodyProfile(float u)
        {
            if (u <= PeakU)
            {
                var t = u / PeakU;
                var ellipse = Mathf.Sqrt(Mathf.Max(0f, 1f - (1f - t) * (1f - t)));
                return Mathf.Lerp(HeadScale, 1f, ellipse);
            }

            var k = (u - PeakU) / (1f - PeakU);
            return Mathf.Lerp(1f, PeduncleScale, Mathf.Pow(k, 1.4f));
        }

        private static void BuildBody(List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            var ringStart = vertices.Count;
            var ringStride = RadialSegments + 1; // 多一圈供 UV 接縫使用

            for (var i = 0; i <= LengthSegments; i++)
            {
                var u = (float)i / LengthSegments;
                var z = HalfLength - u * BodyLength;
                var scale = BodyProfile(u);
                var halfWidth = MaxHalfWidth * scale;
                var halfHeight = MaxHalfHeight * scale;

                for (var j = 0; j <= RadialSegments; j++)
                {
                    var angle = (float)j / RadialSegments * Mathf.PI * 2f;
                    vertices.Add(new Vector3(halfWidth * Mathf.Sin(angle), halfHeight * Mathf.Cos(angle), z));
                    // U 沿長軸展開（尾 0 → 頭 1），V 繞剖面一圈
                    uvs.Add(new Vector2(1f - u, (float)j / RadialSegments));
                }
            }

            for (var i = 0; i < LengthSegments; i++)
            {
                for (var j = 0; j < RadialSegments; j++)
                {
                    var a = ringStart + i * ringStride + j;
                    var b = a + 1;
                    var c = a + ringStride;
                    var d = c + 1;

                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                    triangles.Add(b); triangles.Add(d); triangles.Add(c);
                }
            }

            // 頭尾兩端封口，避免看進中空的身體
            AddCap(vertices, uvs, triangles, ringStart, ringStride,
                apex: new Vector3(0f, 0f, HalfLength + MaxHalfWidth * 0.5f), facingForward: true);

            AddCap(vertices, uvs, triangles, ringStart + LengthSegments * ringStride, ringStride,
                apex: new Vector3(0f, 0f, -HalfLength), facingForward: false);
        }

        /// <summary>以三角扇封住一圈剖面。</summary>
        private static void AddCap(
            List<Vector3> vertices, List<Vector2> uvs, List<int> triangles,
            int ringIndex, int ringStride, Vector3 apex, bool facingForward)
        {
            var apexIndex = vertices.Count;
            vertices.Add(apex);
            uvs.Add(new Vector2(facingForward ? 1f : 0f, 0.5f));

            for (var j = 0; j < RadialSegments; j++)
            {
                var r0 = ringIndex + j;
                var r1 = ringIndex + j + 1;

                if (facingForward)
                {
                    triangles.Add(apexIndex); triangles.Add(r1); triangles.Add(r0);
                }
                else
                {
                    triangles.Add(apexIndex); triangles.Add(r0); triangles.Add(r1);
                }
            }

            // ringStride 目前未用到，保留參數讓呼叫端語意完整
            _ = ringStride;
        }

        // ------------------------------------------------------------------
        // 鰭（零厚度平片，位於 x = 0 平面；雙面由 shader 的 Cull Off 負責）
        // ------------------------------------------------------------------

        private static void BuildTailFin(List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            var zRoot = -HalfLength;
            var zBack = zRoot - TailFinLength;
            var zFork = zBack + TailFinLength * TailForkRatio;
            var rootHalfHeight = MaxHalfHeight * PeduncleScale;

            var rootTop = new Vector3(0f, rootHalfHeight, zRoot);
            var rootMid = new Vector3(0f, 0f, zRoot);
            var rootBottom = new Vector3(0f, -rootHalfHeight, zRoot);
            var tipTop = new Vector3(0f, TailFinHalfHeight, zBack);
            var tipBottom = new Vector3(0f, -TailFinHalfHeight, zBack);
            var fork = new Vector3(0f, 0f, zFork); // 後緣中央內凹形成分叉

            AddFinTriangle(vertices, uvs, triangles, rootTop, tipTop, fork);
            AddFinTriangle(vertices, uvs, triangles, rootTop, fork, rootMid);
            AddFinTriangle(vertices, uvs, triangles, rootMid, fork, rootBottom);
            AddFinTriangle(vertices, uvs, triangles, rootBottom, fork, tipBottom);
        }

        private static void BuildDorsalFin(List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            // 鰭根略微陷入身體，避免與體表之間出現縫隙
            var front = new Vector3(0f, BodyTop(DorsalFrontU) * 0.92f, ZAt(DorsalFrontU));
            var rear = new Vector3(0f, BodyTop(DorsalRearU) * 0.92f, ZAt(DorsalRearU));
            var tip = new Vector3(0f, BodyTop(DorsalPeakU) + DorsalHeight, ZAt(DorsalPeakU));

            AddFinTriangle(vertices, uvs, triangles, front, tip, rear);
        }

        private static float ZAt(float u) => HalfLength - u * BodyLength;

        private static float BodyTop(float u) => MaxHalfHeight * BodyProfile(u);

        /// <summary>
        /// 加入一片單面鰭三角形。
        ///
        /// 刻意「不」在網格層複製出背面：FishSwim shader 的三個 pass 都是 Cull Off，
        /// 兩種雙面機制並存會讓每個鰭三角形被畫兩次且完全共面，造成 z-fighting
        /// 與雙倍 overdraw。雙面交給 shader 處理，網格保持單面。
        /// </summary>
        private static void AddFinTriangle(
            List<Vector3> vertices, List<Vector2> uvs, List<int> triangles,
            Vector3 a, Vector3 b, Vector3 c)
        {
            var baseIndex = vertices.Count;

            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            uvs.Add(UvFor(a)); uvs.Add(UvFor(b)); uvs.Add(UvFor(c));
            triangles.Add(baseIndex); triangles.Add(baseIndex + 1); triangles.Add(baseIndex + 2);
        }

        /// <summary>鰭的 UV 以身體的長軸與高度線性對應，讓貼圖方向與身體一致。</summary>
        private static Vector2 UvFor(Vector3 position)
        {
            var u = Mathf.InverseLerp(-HalfLength - TailFinLength, HalfLength, position.z);
            var v = Mathf.InverseLerp(-TailFinHalfHeight, TailFinHalfHeight, position.y);
            return new Vector2(u, v);
        }

        // ------------------------------------------------------------------
        // 存檔
        // ------------------------------------------------------------------

        private static void SaveMesh(Mesh mesh)
        {
            Directory.CreateDirectory(MeshFolder);
            AssetDatabase.Refresh();

            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            if (existing != null)
            {
                // 覆寫既有資產而非重建，GUID 才不會變 ——
                // 否則每次重新產生都會讓材質與場景的引用斷掉。
                EditorUtility.CopySerialized(mesh, existing);
                // CopySerialized 不會重新上傳 GPU 端的頂點配置：新增的 UV2（魚鰭遮罩，AQ-91）在重新開啟專案前
                // 都讀不到（Unity 會以 UV0 代替缺少的 UV 通道）。重設一次 UV2 讓網格重建頂點配置並上傳。
                var masks = new List<Vector2>();
                mesh.GetUVs(1, masks);
                existing.SetUVs(1, masks);
                EditorUtility.SetDirty(existing);
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, MeshPath);
            }

            AssetDatabase.SaveAssets();
        }
    }
}

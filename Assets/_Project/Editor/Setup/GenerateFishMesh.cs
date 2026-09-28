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
    ///
    /// 體型以 <see cref="Shape"/> 參數描述（AQ-96）：共用的 Fish_Basic 與物種專屬的 Fish_NeonTetra。
    /// 物種網格另外產生同名的 FishSwim 材質（沿用 Fish_Basic 材質的設定，依網格寫入頭尾範圍），
    /// Build Fish Species 以 FishProfile 的 mesh／material 引用。
    /// </summary>
    public static class GenerateFishMesh
    {
        private const string MeshFolder = "Assets/_Project/Art/Meshes";
        private const string MaterialFolder = "Assets/_Project/Art/Materials";

        /// <summary>魚體的形狀參數（公尺）。</summary>
        private sealed class Shape
        {
            public string Name;
            /// <summary>體長，不含尾鰭。</summary>
            public float BodyLength;
            /// <summary>魚體側扁：高度明顯大於寬度。</summary>
            public float MaxHalfHeight, MaxHalfWidth;
            /// <summary>沿長軸的段數。太少會讓 sine 擺動變成折線。</summary>
            public int LengthSegments = 24;
            /// <summary>每個剖面的環狀分段數。</summary>
            public int RadialSegments = 10;
            /// <summary>最寬處在身體的哪個比例（0 = 頭，1 = 尾柄）。</summary>
            public float PeakU;
            /// <summary>頭部端點的剖面比例，不為 0 以避免退化三角形。</summary>
            public float HeadScale;
            /// <summary>尾柄的剖面比例。</summary>
            public float PeduncleScale;
            public float TailFinLength, TailFinHalfHeight;
            /// <summary>尾鰭中央內凹的深度比例，形成分叉。</summary>
            public float TailForkRatio;
            public float DorsalFrontU, DorsalRearU, DorsalPeakU, DorsalHeight;
            /// <summary>脂鰭（背鰭與尾鰭之間的小鰭，燈科魚的特徵）；高度 0 = 沒有。</summary>
            public float AdiposeFrontU, AdiposeRearU, AdiposeHeight;
            /// <summary>臀鰭（腹側後段）；深度 0 = 沒有。</summary>
            public float AnalFrontU, AnalRearU, AnalPeakU, AnalDepth;

            public float HalfLength => BodyLength * 0.5f;
            public string MeshPath => $"{MeshFolder}/{Name}.asset";
            public string MaterialPath => $"{MaterialFolder}/{Name}.mat";
            /// <summary>頭端（封口的頂點）與尾鰭末端的物件座標 Z，寫進材質的 _HeadZ／_TailZ。</summary>
            public float HeadZ => HalfLength + MaxHalfWidth * 0.5f;
            public float TailZ => -HalfLength - TailFinLength;
        }

        /// <summary>共用的基本魚：階段 1 的測試魚與沒有專屬網格的物種使用。數值不可改動，否則既有場景的魚會變形。</summary>
        private static readonly Shape Basic = new Shape
        {
            Name = "Fish_Basic",
            BodyLength = 0.05f, MaxHalfHeight = 0.0075f, MaxHalfWidth = 0.0035f,
            PeakU = 0.28f, HeadScale = 0.10f, PeduncleScale = 0.18f,
            TailFinLength = 0.018f, TailFinHalfHeight = 0.011f, TailForkRatio = 0.4f,
            DorsalFrontU = 0.34f, DorsalRearU = 0.64f, DorsalPeakU = 0.46f, DorsalHeight = 0.006f,
        };

        /// <summary>
        /// 燈科魚（AQ-96）：全長約 3.5 cm（與 FishProfile 的體長一致），比 Fish_Basic 細長（體高約體長的 24%），
        /// 最寬處略後、尾柄細、尾鰭分叉深；背鰭小而靠中段，多一片脂鰭與腹側的臀鰭。
        /// </summary>
        private static readonly Shape NeonTetra = new Shape
        {
            Name = "Fish_NeonTetra",
            BodyLength = 0.026f, MaxHalfHeight = 0.0032f, MaxHalfWidth = 0.0015f,
            PeakU = 0.33f, HeadScale = 0.10f, PeduncleScale = 0.2f,
            TailFinLength = 0.0085f, TailFinHalfHeight = 0.0048f, TailForkRatio = 0.5f,
            DorsalFrontU = 0.38f, DorsalRearU = 0.56f, DorsalPeakU = 0.44f, DorsalHeight = 0.0028f,
            AdiposeFrontU = 0.8f, AdiposeRearU = 0.87f, AdiposeHeight = 0.0011f,
            AnalFrontU = 0.52f, AnalRearU = 0.8f, AnalPeakU = 0.58f, AnalDepth = 0.0022f,
        };

        [MenuItem("Aquarium/Setup/Generate Fish Mesh")]
        public static void Run()
        {
            var basic = Generate(Basic);
            var neon = Generate(NeonTetra);
            SaveSpeciesMaterial(NeonTetra);
            AssetDatabase.SaveAssets();

            Debug.Log(
                "[Aquarium] Generate Fish Mesh：完成\n" +
                Describe(Basic, basic) + "\n" +
                Describe(NeonTetra, neon) + $"；材質 {NeonTetra.MaterialPath}（頭 {NeonTetra.HeadZ:0.####}、尾 {NeonTetra.TailZ:0.####}）");
        }

        private static string Describe(Shape shape, Mesh mesh) =>
            $"{shape.MeshPath}：頂點 {mesh.vertexCount}、三角形 {mesh.triangles.Length / 3}，" +
            $"體長 {shape.BodyLength * 100f:0.#} 公分（全長 {(shape.HeadZ - shape.TailZ) * 100f:0.#} 公分）";

        private static Mesh Generate(Shape shape)
        {
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();

            BuildBody(shape, vertices, uvs, triangles);
            var bodyVertexCount = vertices.Count;
            BuildTailFin(shape, vertices, uvs, triangles);
            BuildDorsalFin(shape, vertices, uvs, triangles);
            BuildAdiposeFin(shape, vertices, uvs, triangles);
            BuildAnalFin(shape, vertices, uvs, triangles);

            // UV2.x = 魚鰭遮罩（AQ-91）：身體 0、魚鰭 1，FishSwim 以此做鰭的透光與半透明，並排除鱗片與虹彩。
            var masks = new List<Vector2>(vertices.Count);
            for (var i = 0; i < vertices.Count; i++) masks.Add(new Vector2(i < bodyVertexCount ? 0f : 1f, 0f));

            var mesh = new Mesh { name = shape.Name };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, masks);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();

            SaveMesh(mesh, shape.MeshPath);
            return mesh;
        }

        // ------------------------------------------------------------------
        // 身體
        // ------------------------------------------------------------------

        /// <summary>
        /// 紡錘形的剖面比例：頭部以橢圓弧平滑張開，過了最寬處再以冪次收細到尾柄。
        /// </summary>
        private static float BodyProfile(Shape shape, float u)
        {
            if (u <= shape.PeakU)
            {
                var t = u / shape.PeakU;
                var ellipse = Mathf.Sqrt(Mathf.Max(0f, 1f - (1f - t) * (1f - t)));
                return Mathf.Lerp(shape.HeadScale, 1f, ellipse);
            }

            var k = (u - shape.PeakU) / (1f - shape.PeakU);
            return Mathf.Lerp(1f, shape.PeduncleScale, Mathf.Pow(k, 1.4f));
        }

        private static void BuildBody(Shape shape, List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            var ringStart = vertices.Count;
            var ringStride = shape.RadialSegments + 1; // 多一圈供 UV 接縫使用

            for (var i = 0; i <= shape.LengthSegments; i++)
            {
                var u = (float)i / shape.LengthSegments;
                var z = shape.HalfLength - u * shape.BodyLength;
                var scale = BodyProfile(shape, u);
                var halfWidth = shape.MaxHalfWidth * scale;
                var halfHeight = shape.MaxHalfHeight * scale;

                for (var j = 0; j <= shape.RadialSegments; j++)
                {
                    var angle = (float)j / shape.RadialSegments * Mathf.PI * 2f;
                    vertices.Add(new Vector3(halfWidth * Mathf.Sin(angle), halfHeight * Mathf.Cos(angle), z));
                    // U 沿長軸展開（尾 0 → 頭 1），V 繞剖面一圈
                    uvs.Add(new Vector2(1f - u, (float)j / shape.RadialSegments));
                }
            }

            for (var i = 0; i < shape.LengthSegments; i++)
            {
                for (var j = 0; j < shape.RadialSegments; j++)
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
            AddCap(shape, vertices, uvs, triangles, ringStart,
                apex: new Vector3(0f, 0f, shape.HeadZ), facingForward: true);

            AddCap(shape, vertices, uvs, triangles, ringStart + shape.LengthSegments * ringStride,
                apex: new Vector3(0f, 0f, -shape.HalfLength), facingForward: false);
        }

        /// <summary>以三角扇封住一圈剖面。</summary>
        private static void AddCap(
            Shape shape, List<Vector3> vertices, List<Vector2> uvs, List<int> triangles,
            int ringIndex, Vector3 apex, bool facingForward)
        {
            var apexIndex = vertices.Count;
            vertices.Add(apex);
            uvs.Add(new Vector2(facingForward ? 1f : 0f, 0.5f));

            for (var j = 0; j < shape.RadialSegments; j++)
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
        }

        // ------------------------------------------------------------------
        // 鰭（零厚度平片，位於 x = 0 平面；雙面由 shader 的 Cull Off 負責）
        // ------------------------------------------------------------------

        private static void BuildTailFin(Shape shape, List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            var zRoot = -shape.HalfLength;
            var zBack = zRoot - shape.TailFinLength;
            var zFork = zBack + shape.TailFinLength * shape.TailForkRatio;
            var rootHalfHeight = shape.MaxHalfHeight * shape.PeduncleScale;

            var rootTop = new Vector3(0f, rootHalfHeight, zRoot);
            var rootMid = new Vector3(0f, 0f, zRoot);
            var rootBottom = new Vector3(0f, -rootHalfHeight, zRoot);
            var tipTop = new Vector3(0f, shape.TailFinHalfHeight, zBack);
            var tipBottom = new Vector3(0f, -shape.TailFinHalfHeight, zBack);
            var fork = new Vector3(0f, 0f, zFork); // 後緣中央內凹形成分叉

            AddFinTriangle(shape, vertices, uvs, triangles, rootTop, tipTop, fork);
            AddFinTriangle(shape, vertices, uvs, triangles, rootTop, fork, rootMid);
            AddFinTriangle(shape, vertices, uvs, triangles, rootMid, fork, rootBottom);
            AddFinTriangle(shape, vertices, uvs, triangles, rootBottom, fork, tipBottom);
        }

        private static void BuildDorsalFin(Shape shape, List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            // 鰭根略微陷入身體，避免與體表之間出現縫隙
            var front = new Vector3(0f, BodyTop(shape, shape.DorsalFrontU) * 0.92f, ZAt(shape, shape.DorsalFrontU));
            var rear = new Vector3(0f, BodyTop(shape, shape.DorsalRearU) * 0.92f, ZAt(shape, shape.DorsalRearU));
            var tip = new Vector3(0f, BodyTop(shape, shape.DorsalPeakU) + shape.DorsalHeight, ZAt(shape, shape.DorsalPeakU));

            AddFinTriangle(shape, vertices, uvs, triangles, front, tip, rear);
        }

        /// <summary>脂鰭：背部後段一片低矮的小鰭，後緣翹起。</summary>
        private static void BuildAdiposeFin(Shape shape, List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            if (shape.AdiposeHeight <= 0f) return;
            var front = new Vector3(0f, BodyTop(shape, shape.AdiposeFrontU) * 0.9f, ZAt(shape, shape.AdiposeFrontU));
            var rear = new Vector3(0f, BodyTop(shape, shape.AdiposeRearU) * 0.9f, ZAt(shape, shape.AdiposeRearU));
            var tip = new Vector3(0f, BodyTop(shape, shape.AdiposeRearU) + shape.AdiposeHeight, ZAt(shape, shape.AdiposeRearU) - 0.0004f);

            AddFinTriangle(shape, vertices, uvs, triangles, front, tip, rear);
        }

        /// <summary>臀鰭：腹側後段往下的三角鰭，與背鰭上下對稱的做法。</summary>
        private static void BuildAnalFin(Shape shape, List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            if (shape.AnalDepth <= 0f) return;
            var front = new Vector3(0f, -BodyTop(shape, shape.AnalFrontU) * 0.92f, ZAt(shape, shape.AnalFrontU));
            var rear = new Vector3(0f, -BodyTop(shape, shape.AnalRearU) * 0.92f, ZAt(shape, shape.AnalRearU));
            var tip = new Vector3(0f, -BodyTop(shape, shape.AnalPeakU) - shape.AnalDepth, ZAt(shape, shape.AnalPeakU));

            AddFinTriangle(shape, vertices, uvs, triangles, front, rear, tip);
        }

        private static float ZAt(Shape shape, float u) => shape.HalfLength - u * shape.BodyLength;

        private static float BodyTop(Shape shape, float u) => shape.MaxHalfHeight * BodyProfile(shape, u);

        /// <summary>
        /// 加入一片單面鰭三角形。
        ///
        /// 刻意「不」在網格層複製出背面：FishSwim shader 的 pass 都是 Cull Off，
        /// 兩種雙面機制並存會讓每個鰭三角形被畫兩次且完全共面，造成 z-fighting
        /// 與雙倍 overdraw。雙面交給 shader 處理，網格保持單面。
        /// </summary>
        private static void AddFinTriangle(
            Shape shape, List<Vector3> vertices, List<Vector2> uvs, List<int> triangles,
            Vector3 a, Vector3 b, Vector3 c)
        {
            var baseIndex = vertices.Count;

            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            uvs.Add(UvFor(shape, a)); uvs.Add(UvFor(shape, b)); uvs.Add(UvFor(shape, c));
            triangles.Add(baseIndex); triangles.Add(baseIndex + 1); triangles.Add(baseIndex + 2);
        }

        /// <summary>鰭的 UV 以身體的長軸與高度線性對應，讓貼圖方向與身體一致。</summary>
        private static Vector2 UvFor(Shape shape, Vector3 position)
        {
            var u = Mathf.InverseLerp(-shape.HalfLength - shape.TailFinLength, shape.HalfLength, position.z);
            var v = Mathf.InverseLerp(-shape.TailFinHalfHeight, shape.TailFinHalfHeight, position.y);
            return new Vector2(u, v);
        }

        // ------------------------------------------------------------------
        // 存檔
        // ------------------------------------------------------------------

        private static void SaveMesh(Mesh mesh, string path)
        {
            Directory.CreateDirectory(MeshFolder);
            AssetDatabase.Refresh();

            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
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
                AssetDatabase.CreateAsset(mesh, path);
            }
        }

        /// <summary>
        /// 物種網格的材質（AQ-96）：複製 Fish_Basic 材質的所有設定，只改頭尾範圍，覆寫既有資產並保留 GUID。
        /// 外觀（底色、虹彩、花紋等）由 FishAppearance 以 MaterialPropertyBlock 寫入，不在材質上。
        /// </summary>
        private static void SaveSpeciesMaterial(Shape shape)
        {
            var source = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
            if (source == null)
            {
                Debug.LogError($"[Aquarium] Generate Fish Mesh：找不到 {SetupFishMotorTest.MaterialPath}，無法建立 {shape.MaterialPath}");
                return;
            }
            var material = new Material(source) { name = shape.Name };
            material.SetFloat("_HeadZ", shape.HeadZ);
            material.SetFloat("_TailZ", shape.TailZ);
            var existing = AssetDatabase.LoadAssetAtPath<Material>(shape.MaterialPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(material, existing);
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(material);
            }
            else
            {
                AssetDatabase.CreateAsset(material, shape.MaterialPath);
            }
        }
    }
}

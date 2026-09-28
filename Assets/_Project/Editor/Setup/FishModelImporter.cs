using System.Collections.Generic;
using System.IO;
using Aquarium.Fish;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 外部魚模型的匯入後處理（AQ-92）：把任意方向的 FBX 網格轉成專案慣例的魚（頭朝 +Z、背朝 +Y、原點在包圍盒中心），
    /// 算出擺動用的頭尾範圍、推估魚鰭遮罩（UV2.x），並建立 FishSwim 材質與 FishAppearance。
    ///
    /// 方向判斷只看網格本身，與模型原本怎麼擺無關（驗證以旋轉過的同一個模型確認結果一致）：
    /// 1. 主軸分析（頂點的共變異矩陣）：變異最大的軸是身長，其次是背腹高度，最小的是左右厚度。
    /// 2. 頭尾：兩端各 15% 的高度範圍，較高的一端有尾鰭 → 尾（厚度不可靠：孔雀魚的尾鰭會左右展開）。
    /// 3. 背腹：排除尾端 25%（尾鰭）後，往外延伸較遠的一側有背鰭 → 背。
    /// 判斷錯時可用 <see cref="Options"/> 的 FlipHead／FlipDorsal 手動翻轉；主軸本身選錯時（例如鼠魚的胸鰭向兩側展開，
    /// 左右比背腹寬），以 HeadAxis／DorsalAxis 指定來源座標中頭與背的大致方向。
    ///
    /// 魚鰭遮罩：尾柄（後半段高度最窄處）之後全部是尾鰭；其餘各段先找出「軀幹核心帶」
    /// （左右厚度達該段最大厚度一半以上的高度範圍），超出核心帶半高 1.25 倍的頂點視為背鰭、臀鰭等。
    ///
    /// 選單 Aquarium/Setup/Import Fish Models 處理 Art/Models/Fish/ 下所有 FBX；重跑結果一致，覆寫網格並保留 GUID。
    ///
    /// 每個模型可放一個同名的設定檔 &lt;名稱&gt;.fish.json（AQ-97），例如
    /// <c>{ "finSubmeshes": [1], "totalLength": 0.06 }</c>：指定哪些子網格是魚鰭（直接標成魚鰭，不用幾何推估）、
    /// 縮放到的全長（公尺，含尾鰭），以及 flipHead／flipDorsal、headAxis／dorsalAxis（例如 <c>"headAxis": {"x":0,"y":-1,"z":0}</c>）。多個子網格一律合併成一個（魚的 shader 只有一個材質）。
    /// </summary>
    public static class FishModelImporter
    {
        internal const string SourceFolder = "Assets/_Project/Art/Models/Fish";
        private const string MeshFolder = "Assets/_Project/Art/Meshes";
        private const string MaterialFolder = "Assets/_Project/Art/Materials";
        private const string DataFolder = "Assets/_Project/Data";

        public struct Options
        {
            public bool FlipHead;
            public bool FlipDorsal;
            /// <summary>超出軀幹核心帶半高的這個倍數才視為鰭；鰭漏標時調小、身體被誤標時調大。</summary>
            public float FinCoreMargin;

            /// <summary>這些子網格的頂點直接標成魚鰭（null 或空 = 以幾何推估）。</summary>
            public int[] FinSubmeshes;
            /// <summary>等比縮放到這個全長（公尺，含尾鰭）；0 = 維持原尺寸。</summary>
            public float TotalLength;
            /// <summary>
            /// 來源網格座標（Unity 匯入後）中頭與背的大致方向；兩者都指定時取代主軸分析的頭尾與背腹判斷。
            /// 會對齊到最接近的主軸（夾角 25° 內），讓略為傾斜的模型仍然擺正。
            /// </summary>
            public Vector3 HeadAxis, DorsalAxis;

            public static Options Default => new Options { FinCoreMargin = 1.25f };
        }

        /// <summary>&lt;名稱&gt;.fish.json 的內容（JsonUtility）。</summary>
        [System.Serializable]
        private sealed class SidecarSettings
        {
            public int[] finSubmeshes = new int[0];
            public float totalLength;
            public bool flipHead;
            public bool flipDorsal;
            public float finCoreMargin = 1.25f;
            public Vector3 headAxis;
            public Vector3 dorsalAxis;
        }

        /// <summary>讀取 FBX 旁的 .fish.json；沒有時回傳預設值。</summary>
        public static Options OptionsFor(string fbxPath)
        {
            var options = Options.Default;
            var sidecar = Path.ChangeExtension(fbxPath, null) + ".fish.json";
            if (!File.Exists(sidecar)) return options;
            var settings = JsonUtility.FromJson<SidecarSettings>(File.ReadAllText(sidecar));
            options.FinSubmeshes = settings.finSubmeshes;
            options.TotalLength = settings.totalLength;
            options.FlipHead = settings.flipHead;
            options.FlipDorsal = settings.flipDorsal;
            options.FinCoreMargin = settings.finCoreMargin > 0f ? settings.finCoreMargin : 1.25f;
            options.HeadAxis = settings.headAxis;
            options.DorsalAxis = settings.dorsalAxis;
            return options;
        }

        public sealed class Result
        {
            public Mesh Mesh;
            public float HeadZ, TailZ, BodyLength;
            public int FinVertices;
            public bool FlippedHead, FlippedDorsal;
            /// <summary>繞向朝內而被翻轉的三角形數（鏡像建模的另一半常見）。</summary>
            public int FlippedTriangles;
            /// <summary>來源座標 → 專案座標的旋轉（不含平移）。</summary>
            public Quaternion Rotation;
        }

        [MenuItem("Aquarium/Setup/Import Fish Models")]
        public static void RunAll()
        {
            Directory.CreateDirectory(SourceFolder);
            AssetDatabase.Refresh();
            var report = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { SourceFolder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.StartsWith("Assets/") || !path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase)) continue;
                var name = Path.GetFileNameWithoutExtension(path);
                var result = Import(path, $"{MeshFolder}/Fish_{name}.asset", $"{MaterialFolder}/Fish_{name}.mat", $"{DataFolder}/FishAppearance_{name}.asset",
                    OptionsFor(path));
                if (result != null) report.Add($"　{name}：體長 {result.BodyLength * 100f:F1} cm、魚鰭 {result.FinVertices}／{result.Mesh.vertexCount} 頂點、翻正 {result.FlippedTriangles} 個朝內的三角形");
            }
            Debug.Log(report.Count == 0
                ? $"[AQ-92] {SourceFolder} 下沒有 FBX。把魚模型放進這個資料夾後再執行。"
                : "[AQ-92] 魚模型匯入完成：\n" + string.Join("\n", report));
        }

        /// <summary>匯入一個 FBX：轉換網格、建立（或更新）材質，並在沒有外觀資產時建立一份。回傳轉換結果。</summary>
        public static Result Import(string fbxPath, string meshPath, string materialPath, string appearancePath, Options? options = null)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            var filter = source != null ? source.GetComponentInChildren<MeshFilter>(true) : null;
            if (filter == null || filter.sharedMesh == null)
            {
                Debug.LogError($"[AQ-92] 找不到 {fbxPath} 的網格。");
                return null;
            }
            var result = Convert(filter.sharedMesh, options ?? Options.Default);
            result.Mesh.name = Path.GetFileNameWithoutExtension(meshPath);
            result.Mesh = SaveMesh(result.Mesh, meshPath);
            var material = SaveMaterial(materialPath, fbxPath, result);
            SaveAppearanceIfMissing(appearancePath);
            return result;
        }

        /// <summary>把來源網格轉成專案慣例的魚；不修改來源，回傳新的網格與頭尾資訊。</summary>
        public static Result Convert(Mesh source, Options options)
        {
            var vertices = source.vertices;
            var n = vertices.Length;
            var center = Vector3.zero;
            foreach (var v in vertices) center += v;
            center /= Mathf.Max(1, n);

            // 共變異矩陣的主軸（Jacobi 迭代，3×3 對稱）。
            var cov = new double[3, 3];
            foreach (var v0 in vertices)
            {
                var v = v0 - center;
                for (var a = 0; a < 3; a++)
                for (var b = 0; b < 3; b++) cov[a, b] += (double)v[a] * v[b];
            }
            var axes = PrincipalAxes(cov);
            var length = axes[0];
            var height = axes[1];
            var hinted = options.HeadAxis.sqrMagnitude > 0f && options.DorsalAxis.sqrMagnitude > 0f;
            if (hinted)
            {
                length = SnapToAxis(axes, options.HeadAxis);
                height = SnapToAxis(axes, options.DorsalAxis);
                height = (height - Vector3.Dot(height, length) * length).normalized;
            }

            // 頭尾：兩端各 15% 的高度範圍，較高的一端是尾（尾鰭）。
            var along = new float[n];
            var up = new float[n];
            float minA = float.MaxValue, maxA = float.MinValue;
            for (var i = 0; i < n; i++)
            {
                var v = vertices[i] - center;
                along[i] = Vector3.Dot(v, length);
                up[i] = Vector3.Dot(v, height);
                minA = Mathf.Min(minA, along[i]);
                maxA = Mathf.Max(maxA, along[i]);
            }
            var span = Mathf.Max(maxA - minA, 1e-6f);
            float HeightSpan(float from, float to)
            {
                float lo = float.MaxValue, hi = float.MinValue;
                for (var i = 0; i < n; i++)
                {
                    var t = (along[i] - minA) / span;
                    if (t < from || t > to) continue;
                    lo = Mathf.Min(lo, up[i]);
                    hi = Mathf.Max(hi, up[i]);
                }
                return hi > lo ? hi - lo : 0f;
            }
            var headAtMax = hinted || HeightSpan(0f, 0.15f) >= HeightSpan(0.85f, 1f);
            if (options.FlipHead) headAtMax = !headAtMax;
            if (!headAtMax) length = -length;

            // 背腹：排除尾端 25% 後，往外延伸較遠的一側是背（背鰭）。
            float positive = 0f, negative = 0f;
            for (var i = 0; i < n; i++)
            {
                var t = (Vector3.Dot(vertices[i] - center, length) - (headAtMax ? minA : -maxA)) / span; // 0 尾 ～ 1 頭
                if (t < 0.25f) continue;
                positive = Mathf.Max(positive, up[i]);
                negative = Mathf.Max(negative, -up[i]);
            }
            var dorsalPositive = hinted || positive >= negative;
            if (options.FlipDorsal) dorsalPositive = !dorsalPositive;
            if (!dorsalPositive) height = -height;
            var lateral = Vector3.Cross(height, length).normalized; // 右手座標：x = y × z

            // 來源 → 專案：列向量是新軸在來源座標的方向。
            var rotation = Quaternion.Inverse(Quaternion.LookRotation(length, height));
            var converted = new Vector3[n];
            var bounds = new Bounds(rotation * (vertices[0] - center), Vector3.zero);
            for (var i = 0; i < n; i++)
            {
                converted[i] = rotation * (vertices[i] - center);
                bounds.Encapsulate(converted[i]);
            }
            // 原點移到包圍盒中心。
            for (var i = 0; i < n; i++) converted[i] -= bounds.center;
            bounds.center = Vector3.zero;

            // 全長縮放（以包圍盒的 z 範圍為全長）。
            if (options.TotalLength > 0f && bounds.size.z > 1e-6f)
            {
                var factor = options.TotalLength / bounds.size.z;
                for (var i = 0; i < n; i++) converted[i] *= factor;
                bounds = new Bounds(Vector3.zero, bounds.size * factor);
            }

            var mesh = Object.Instantiate(source);
            // 子網格合併成一個；指定為魚鰭的子網格，其頂點直接標成魚鰭。
            var submeshFin = new bool[n];
            var useSubmeshFins = options.FinSubmeshes != null && options.FinSubmeshes.Length > 0;
            var triangles = new List<int>();
            for (var sub = 0; sub < source.subMeshCount; sub++)
            {
                var indices = source.GetTriangles(sub);
                triangles.AddRange(indices);
                if (useSubmeshFins && System.Array.IndexOf(options.FinSubmeshes, sub) >= 0)
                    foreach (var index in indices) submeshFin[index] = true;
            }
            var flippedTriangles = FixInvertedComponents(converted, triangles);
            mesh.vertices = converted;
            mesh.subMeshCount = 1;
            mesh.SetTriangles(triangles, 0);
            // 法線與切線直接重算（與原本的 Import Guppy Fish 相同的取捨：有機造型的全平滑可接受，也避開舊檔法線方向不一致）。
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();

            List<Vector2> masks;
            int finCount;
            if (useSubmeshFins)
            {
                masks = new List<Vector2>(n);
                finCount = 0;
                for (var i = 0; i < n; i++)
                {
                    masks.Add(new Vector2(submeshFin[i] ? 1f : 0f, 0f));
                    if (submeshFin[i]) finCount++;
                }
            }
            else masks = FinMask(converted, bounds, options.FinCoreMargin, out finCount);
            mesh.SetUVs(1, masks);
            return new Result
            {
                Mesh = mesh,
                HeadZ = bounds.max.z,
                TailZ = bounds.min.z,
                BodyLength = bounds.size.z,
                FinVertices = finCount,
                FlippedTriangles = flippedTriangles,
                FlippedHead = !headAtMax,
                FlippedDorsal = !dorsalPositive,
                Rotation = rotation,
            };
        }

        /// <summary>
        /// 魚鰭遮罩（沿身長 24 段 × 高度 24 格）：尾柄（後半段高度最窄處）之後全部是尾鰭；其餘各段超出軀幹核心帶
        /// 半高 margin 倍的頂點視為鰭。
        /// </summary>
        private static List<Vector2> FinMask(Vector3[] vertices, Bounds bounds, float margin, out int finCount)
        {
            const int Slices = 24;
            const int Rows = 24;
            var n = vertices.Length;
            var zMin = bounds.min.z;
            var zSpan = Mathf.Max(bounds.size.z, 1e-6f);
            var yMin = bounds.min.y;
            var ySpan = Mathf.Max(bounds.size.y, 1e-6f);
            int SliceOf(Vector3 v) => Mathf.Clamp((int)((v.z - zMin) / zSpan * Slices), 0, Slices - 1);
            int RowOf(Vector3 v) => Mathf.Clamp((int)((v.y - yMin) / ySpan * Rows), 0, Rows - 1);

            var sliceLo = new float[Slices];
            var sliceHi = new float[Slices];
            var sliceThickness = new float[Slices];
            var sliceCount = new int[Slices];
            var cellThickness = new float[Slices, Rows];
            for (var s = 0; s < Slices; s++) { sliceLo[s] = float.MaxValue; sliceHi[s] = float.MinValue; }
            foreach (var v in vertices)
            {
                var s = SliceOf(v);
                sliceCount[s]++;
                sliceLo[s] = Mathf.Min(sliceLo[s], v.y);
                sliceHi[s] = Mathf.Max(sliceHi[s], v.y);
                sliceThickness[s] = Mathf.Max(sliceThickness[s], Mathf.Abs(v.x));
                cellThickness[s, RowOf(v)] = Mathf.Max(cellThickness[s, RowOf(v)], Mathf.Abs(v.x));
            }
            // 尾柄：後半段（z 較小的一半）中高度最窄的段。只有一兩個頂點的段（例如叉尾的分叉點）高度失真，不列入。
            var peduncle = 0;
            var narrowest = float.MaxValue;
            for (var s = 1; s < Slices / 2; s++)
            {
                var h = sliceCount[s] >= 3 && sliceHi[s] > sliceLo[s] ? sliceHi[s] - sliceLo[s] : float.MaxValue;
                if (h < narrowest) { narrowest = h; peduncle = s; }
            }
            // 全身的最大厚度（頭與軀幹），當作判斷鰭的基準之一：避免細長的段落把整段都當成鰭。
            var bodyThickness = 0f;
            for (var s = peduncle; s < Slices; s++) bodyThickness = Mathf.Max(bodyThickness, sliceThickness[s]);

            // 每段的「軀幹核心帶」：厚度達該段最大厚度一半以上的高度範圍。橢圓截面在核心帶外 15% 內就收完，
            // 超出核心帶半高 1.25 倍的頂點才是往外延伸的鰭（身體本身的上下緣雖然薄，但仍在範圍內）。
            var coreLo = new float[Slices];
            var coreHi = new float[Slices];
            for (var s = 0; s < Slices; s++)
            {
                coreLo[s] = float.MaxValue;
                coreHi[s] = float.MinValue;
                var threshold = 0.5f * Mathf.Max(sliceThickness[s], 0.5f * bodyThickness);
                for (var r = 0; r < Rows; r++)
                {
                    if (cellThickness[s, r] < threshold) continue;
                    coreLo[s] = Mathf.Min(coreLo[s], yMin + r * ySpan / Rows);
                    coreHi[s] = Mathf.Max(coreHi[s], yMin + (r + 1) * ySpan / Rows);
                }
            }

            var masks = new List<Vector2>(n);
            finCount = 0;
            foreach (var v in vertices)
            {
                var s = SliceOf(v);
                bool fin;
                if (s < peduncle) fin = true;
                // 尾柄之前卻沒有核心帶：身體收尖的吻端，全部算身體。
                else if (coreHi[s] < coreLo[s]) fin = false;
                else
                {
                    var mid = 0.5f * (coreLo[s] + coreHi[s]);
                    var half = 0.5f * (coreHi[s] - coreLo[s]);
                    fin = Mathf.Abs(v.y - mid) > margin * half + 0.5f * ySpan / Rows;
                }
                masks.Add(new Vector2(fin ? 1f : 0f, 0f));
                if (fin) finCount++;
            }
            return masks;
        }

        /// <summary>3×3 對稱矩陣的特徵向量，依特徵值由大到小排序（Jacobi 旋轉）。</summary>
        /// <summary>
        /// 修正繞向（AQ-97）：鏡像建模時，鏡像那一半的三角形繞向常是反的，重算法線後整半邊朝內；
        /// FishSwim 為 Cull Off 且背面翻轉法線，那半邊的打光會整個反過來。
        /// 1. 以位置焊接頂點（UV 接縫、FBX 匯入焊接後兩半在中線相連），沿著「恰好兩個三角形共用」的邊擴散，
        ///    讓每個相連區塊內的繞向一致（相鄰三角形共用邊的方向相反）。
        /// 2. 每個區塊計算面積加權的「面法線 · 離開區塊質心的方向」，明顯為負（平均 &lt; -0.2）的整塊翻轉；
        ///    平片（魚鰭）的平均接近 0，維持原樣。
        /// 回傳被翻轉的三角形數。
        /// </summary>
        private static int FixInvertedComponents(Vector3[] vertices, List<int> triangles)
        {
            var triangleCount = triangles.Count / 3;
            // 位置焊接：1 µm 格。
            var weld = new int[vertices.Length];
            var ids = new Dictionary<Vector3Int, int>();
            for (var i = 0; i < vertices.Length; i++)
            {
                var key = Vector3Int.RoundToInt(vertices[i] * 1e6f);
                if (!ids.TryGetValue(key, out var id)) ids[key] = id = ids.Count;
                weld[i] = id;
            }
            int Corner(int t, int k) => weld[triangles[t * 3 + k]];
            long EdgeKey(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;

            var edges = new Dictionary<long, List<int>>();
            for (var t = 0; t < triangleCount; t++)
            for (var k = 0; k < 3; k++)
            {
                var a = Corner(t, k);
                var b = Corner(t, (k + 1) % 3);
                if (a == b) continue;
                var key = EdgeKey(a, b);
                if (!edges.TryGetValue(key, out var list)) edges[key] = list = new List<int>(2);
                list.Add(t);
            }
            // 三角形 t 是否含有 a→b 方向的邊（原始繞向）。
            bool HasDirected(int t, int a, int b)
            {
                for (var k = 0; k < 3; k++)
                    if (Corner(t, k) == a && Corner(t, (k + 1) % 3) == b) return true;
                return false;
            }

            var flip = new bool[triangleCount];
            var patch = new int[triangleCount];
            for (var t = 0; t < triangleCount; t++) patch[t] = -1;
            var patches = 0;
            var flipped = 0;
            var queue = new Queue<int>();
            var members = new List<int>();
            for (var seed = 0; seed < triangleCount; seed++)
            {
                if (patch[seed] >= 0) continue;
                members.Clear();
                patch[seed] = patches;
                queue.Enqueue(seed);
                while (queue.Count > 0)
                {
                    var t = queue.Dequeue();
                    members.Add(t);
                    for (var k = 0; k < 3; k++)
                    {
                        var a = Corner(t, k);
                        var b = Corner(t, (k + 1) % 3);
                        if (a == b || !edges.TryGetValue(EdgeKey(a, b), out var shared) || shared.Count != 2) continue;
                        var other = shared[0] == t ? shared[1] : shared[0];
                        if (other == t || patch[other] >= 0) continue;
                        // t 的實際繞向含 a→b（未翻）或 b→a（已翻）；鄰居的實際繞向必須是相反方向。
                        var tForward = !flip[t];
                        var otherHasSame = HasDirected(other, a, b);
                        flip[other] = tForward ? otherHasSame : !otherHasSame;
                        patch[other] = patches;
                        queue.Enqueue(other);
                    }
                }

                // 區塊的朝向：面積加權的面法線 · 離開質心的方向。
                var centroid = Vector3.zero;
                var totalArea = 0f;
                foreach (var t in members)
                {
                    var p0 = vertices[triangles[t * 3]];
                    var p1 = vertices[triangles[t * 3 + 1]];
                    var p2 = vertices[triangles[t * 3 + 2]];
                    var area = Vector3.Cross(p1 - p0, p2 - p0).magnitude * 0.5f;
                    centroid += (p0 + p1 + p2) / 3f * area;
                    totalArea += area;
                }
                centroid /= Mathf.Max(totalArea, 1e-12f);
                var score = 0f;
                foreach (var t in members)
                {
                    var p0 = vertices[triangles[t * 3]];
                    var p1 = vertices[triangles[t * 3 + 1]];
                    var p2 = vertices[triangles[t * 3 + 2]];
                    var halfCross = Vector3.Cross(p1 - p0, p2 - p0) * 0.5f; // 長度 = 面積
                    if (flip[t]) halfCross = -halfCross;
                    score += Vector3.Dot(halfCross, ((p0 + p1 + p2) / 3f - centroid).normalized);
                }
                if (score < -0.2f * totalArea)
                    foreach (var t in members) flip[t] = !flip[t];
                patches++;
            }

            for (var t = 0; t < triangleCount; t++)
            {
                if (!flip[t]) continue;
                (triangles[t * 3 + 1], triangles[t * 3 + 2]) = (triangles[t * 3 + 2], triangles[t * 3 + 1]);
                flipped++;
            }
            return flipped;
        }

        /// <summary>方向提示對齊到最接近的主軸（同號）；夾角超過 25° 時直接用提示方向。</summary>
        private static Vector3 SnapToAxis(Vector3[] axes, Vector3 hint)
        {
            hint = hint.normalized;
            var best = hint;
            var bestDot = Mathf.Cos(25f * Mathf.Deg2Rad);
            foreach (var axis in axes)
            {
                var d = Vector3.Dot(axis, hint);
                if (Mathf.Abs(d) < bestDot) continue;
                bestDot = Mathf.Abs(d);
                best = d > 0f ? axis : -axis;
            }
            return best;
        }

        private static Vector3[] PrincipalAxes(double[,] m)
        {
            var a = (double[,])m.Clone();
            var v = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            for (var sweep = 0; sweep < 50; sweep++)
            {
                var off = a[0, 1] * a[0, 1] + a[0, 2] * a[0, 2] + a[1, 2] * a[1, 2];
                if (off < 1e-30) break;
                for (var p = 0; p < 2; p++)
                for (var q = p + 1; q < 3; q++)
                {
                    if (System.Math.Abs(a[p, q]) < 1e-30) continue;
                    var theta = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                    var t = System.Math.Sign(theta) / (System.Math.Abs(theta) + System.Math.Sqrt(theta * theta + 1));
                    if (theta == 0) t = 1;
                    var c = 1 / System.Math.Sqrt(t * t + 1);
                    var s = t * c;
                    for (var k = 0; k < 3; k++)
                    {
                        var akp = a[k, p];
                        var akq = a[k, q];
                        a[k, p] = c * akp - s * akq;
                        a[k, q] = s * akp + c * akq;
                    }
                    for (var k = 0; k < 3; k++)
                    {
                        var apk = a[p, k];
                        var aqk = a[q, k];
                        a[p, k] = c * apk - s * aqk;
                        a[q, k] = s * apk + c * aqk;
                    }
                    for (var k = 0; k < 3; k++)
                    {
                        var vkp = v[k, p];
                        var vkq = v[k, q];
                        v[k, p] = c * vkp - s * vkq;
                        v[k, q] = s * vkp + c * vkq;
                    }
                }
            }
            var order = new List<int> { 0, 1, 2 };
            order.Sort((i, j) => a[j, j].CompareTo(a[i, i]));
            var axes = new Vector3[3];
            for (var i = 0; i < 3; i++)
            {
                var col = order[i];
                axes[i] = new Vector3((float)v[0, col], (float)v[1, col], (float)v[2, col]).normalized;
            }
            return axes;
        }

        private static Mesh SaveMesh(Mesh mesh, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                // CopySerialized 不會重新上傳 GPU 端的頂點與索引（見 GenerateFishMesh）：重新指定所有用到的頂點通道與三角形，
                // 網格才會重建並上傳（AQ-97：只重設 UV2 時，繞向修正後的法線與索引仍是舊的，鏡像那半邊整個變暗）。
                existing.SetVertices(mesh.vertices);
                existing.SetNormals(mesh.normals);
                existing.SetTangents(mesh.tangents);
                var channel = new List<Vector2>();
                for (var uv = 0; uv < 2; uv++)
                {
                    mesh.GetUVs(uv, channel);
                    if (channel.Count == mesh.vertexCount) existing.SetUVs(uv, channel);
                }
                if (mesh.colors.Length == mesh.vertexCount) existing.SetColors(mesh.colors);
                for (var sub = 0; sub < mesh.subMeshCount; sub++) existing.SetTriangles(mesh.GetTriangles(sub), sub, false);
                existing.RecalculateBounds();
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(mesh);
                mesh = existing;
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, path);
            }
            AssetDatabase.SaveAssets();
            return mesh;
        }

        /// <summary>
        /// FishSwim 材質：頭尾範圍取自轉換後的網格（擺動包絡依此計算）；FBX 旁有 &lt;名稱&gt;_Albedo／_Normal／_AO／_Gloss.png
        /// 時一併套用並設定匯入格式。材質上其他參數保留（重跑只更新頭尾與貼圖）。
        /// </summary>
        private static Material SaveMaterial(string path, string fbxPath, Result result)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find("Aquarium/Fish Swim")) { name = Path.GetFileNameWithoutExtension(path), enableInstancing = true };
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetFloat("_HeadZ", result.HeadZ);
            material.SetFloat("_TailZ", result.TailZ);
            var folder = Path.GetDirectoryName(fbxPath);
            var name = Path.GetFileNameWithoutExtension(fbxPath);
            void Texture(string suffix, string property, bool normal, bool srgb)
            {
                foreach (var candidate in new[] { $"{folder}/{name}_{suffix}.png", $"Assets/_Project/Art/Textures/{name}_{suffix}.png" })
                {
                    var importer = AssetImporter.GetAtPath(candidate) as TextureImporter;
                    if (importer == null) continue;
                    var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                    if (importer.textureType != type || importer.sRGBTexture != srgb)
                    {
                        importer.textureType = type;
                        importer.sRGBTexture = srgb;
                        importer.mipmapEnabled = true;
                        importer.SaveAndReimport();
                    }
                    material.SetTexture(property, AssetDatabase.LoadAssetAtPath<Texture2D>(candidate));
                    return;
                }
            }
            Texture("Albedo", "_BaseMap", false, true);
            Texture("Normal", "_NormalMap", true, false);
            Texture("AO", "_AOMap", false, false);
            Texture("Gloss", "_GlossMap", false, false);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            return material;
        }

        /// <summary>沒有外觀資產時建立一份預設值（已存在就不動，保留使用者調的數值）。</summary>
        private static void SaveAppearanceIfMissing(string path)
        {
            if (AssetDatabase.LoadAssetAtPath<FishAppearance>(path) != null) return;
            var appearance = ScriptableObject.CreateInstance<FishAppearance>();
            var serialized = new SerializedObject(appearance);
            serialized.FindProperty("tint").colorValue = Color.white;
            // 外部模型通常自帶眼睛，預設不畫程序化眼睛。
            serialized.FindProperty("eyeRadius").floatValue = 0f;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(appearance, path);
        }
    }
}

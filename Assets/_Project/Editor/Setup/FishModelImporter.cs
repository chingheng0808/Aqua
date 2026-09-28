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
    /// 判斷錯時可用 <see cref="Options"/> 的 FlipHead／FlipDorsal 手動翻轉。
    ///
    /// 魚鰭遮罩：尾柄（後半段高度最窄處）之後全部是尾鰭；其餘各段先找出「軀幹核心帶」
    /// （左右厚度達該段最大厚度一半以上的高度範圍），超出核心帶半高 1.25 倍的頂點視為背鰭、臀鰭等。
    ///
    /// 選單 Aquarium/Setup/Import Fish Models 處理 Art/Models/Fish/ 下所有 FBX；重跑結果一致，覆寫網格並保留 GUID。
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

            public static Options Default => new Options { FinCoreMargin = 1.25f };
        }

        public sealed class Result
        {
            public Mesh Mesh;
            public float HeadZ, TailZ, BodyLength;
            public int FinVertices;
            public bool FlippedHead, FlippedDorsal;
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
                var result = Import(path, $"{MeshFolder}/Fish_{name}.asset", $"{MaterialFolder}/Fish_{name}.mat", $"{DataFolder}/FishAppearance_{name}.asset");
                if (result != null) report.Add($"　{name}：體長 {result.BodyLength * 100f:F1} cm、魚鰭 {result.FinVertices}／{result.Mesh.vertexCount} 頂點");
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
            var headAtMax = HeightSpan(0f, 0.15f) >= HeightSpan(0.85f, 1f);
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
            var dorsalPositive = positive >= negative;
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

            var mesh = Object.Instantiate(source);
            mesh.vertices = converted;
            // 法線與切線直接重算（與原本的 Import Guppy Fish 相同的取捨：有機造型的全平滑可接受，也避開舊檔法線方向不一致）。
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();

            var masks = FinMask(converted, bounds, options.FinCoreMargin, out var finCount);
            mesh.SetUVs(1, masks);
            return new Result
            {
                Mesh = mesh,
                HeadZ = bounds.max.z,
                TailZ = bounds.min.z,
                BodyLength = bounds.size.z,
                FinVertices = finCount,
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
                // CopySerialized 不會重新上傳 GPU 端的頂點配置（見 GenerateFishMesh）：重設 UV2 讓網格重建並上傳。
                var masks = new List<Vector2>();
                mesh.GetUVs(1, masks);
                existing.SetUVs(1, masks);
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

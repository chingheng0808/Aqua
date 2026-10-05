using System.Collections.Generic;
using System.IO;
using Aquarium.Aquascape;
using Aquarium.Plants;
using Aquarium.Recognition;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 造景物的佔位模型與資料（AQ-63）：青龍石 4 顆、杜鵑根 3 根，以及調色盤 AquascapeCatalog。
    /// 固定亂數種子；網格覆寫既有資產保留 GUID，Profile 每次重設所有欄位，重跑結果一致。
    /// 網格原點在底部中心，頂點色烘進紋路與埋入部分的深色。
    /// </summary>
    public static class BuildAquascapeAssets
    {
        private const string MeshFolder = "Assets/_Project/Art/Meshes/Hardscape";
        private const string MaterialFolder = "Assets/_Project/Art/Materials";
        internal const string DataFolder = "Assets/_Project/Data/Aquascape";
        internal const string CatalogPath = DataFolder + "/AquascapeCatalog.asset";
        internal const string UIFolder = "Assets/_Project/Art/UI";
        internal const string PanelSettingsPath = UIFolder + "/AquascapePanelSettings.asset";
        internal const string VisualTreePath = UIFolder + "/AquascapeUI.uxml";
        internal const string ThemePath = UIFolder + "/AquariumRuntimeTheme.tss";
        internal const string InputActionsPath = "Assets/_Project/Data/Input/AquariumControls.inputactions";
        internal const string SelectionRingPath = MaterialFolder + "/Aquascape_SelectionRing.mat";
        internal const int RockCount = 4;
        internal const int WoodCount = 3;

        // 照片重建的辨識資料（AQ-154）：同一種材料的所有變體共用 catalogId（與商品 id 相同）。
        internal const string RockCatalogId = "hardscape.seiryu_stone";
        internal const string WoodCatalogId = "hardscape.spider_wood";
        private const string RockDescription = "Grey to blue-grey angular limestone rocks with sharp edges, rough faces and thin white veins (seiryu stone), often arranged in Iwagumi groups.";
        private const string WoodDescription = "Light-brown driftwood with many thin twisting branches that spread upward and outward like roots (spider wood).";

        internal static string RockProfilePath(int i) => $"{DataFolder}/Hardscape_SeiryuStone_{i}.asset";
        internal static string WoodProfilePath(int i) => $"{DataFolder}/Hardscape_SpiderWood_{i}.asset";

        [MenuItem("Aquarium/Setup/Build Aquascape Assets")]
        public static void Run()
        {
            Directory.CreateDirectory(MeshFolder);
            Directory.CreateDirectory(DataFolder);
            AssetDatabase.Refresh();
            foreach (var path in BuildPlantSpecies.PalettePaths())
                if (AssetDatabase.LoadAssetAtPath<PlantProfile>(path) == null)
                {
                    BuildPlantSpecies.Run();
                    break;
                }

            // 頂點色是符合實物的反照率；目前場景的燈光在沒有色調映射時偏亮（中灰就會過曝成白），
            // 先以材質底色壓暗，與底砂的亮度一致。階段 6 加入色調映射後再調回。
            var rockMaterial = SaveMaterial("Hardscape_SeiryuStone", new Color(0.3f, 0.3f, 0.3f), 0.25f);
            var woodMaterial = SaveMaterial("Hardscape_SpiderWood", new Color(0.35f, 0.35f, 0.35f), 0.15f);
            var report = new List<string>();
            var hardscape = new List<HardscapeProfile>();

            for (var i = 0; i < RockCount; i++)
            {
                var mesh = SaveMesh(BuildRock(i), $"{MeshFolder}/SeiryuStone_{i}.asset");
                var bounds = mesh.bounds;
                var box = new HardscapeObstacleBox { center = bounds.center, rotation = Quaternion.identity, halfSize = bounds.extents };
                hardscape.Add(SaveProfile(RockProfilePath(i), $"青龍石 {i + 1}", HardscapeKind.Rock, mesh, rockMaterial, 0.15f, new[] { box }));
                report.Add($"　青龍石 {i + 1}：{bounds.size.x * 100f:F1}×{bounds.size.y * 100f:F1}×{bounds.size.z * 100f:F1} cm，{mesh.triangles.Length / 3} 三角形");
            }
            for (var i = 0; i < WoodCount; i++)
            {
                var boxes = new List<HardscapeObstacleBox>();
                var mesh = SaveMesh(BuildWood(i, boxes), $"{MeshFolder}/SpiderWood_{i}.asset");
                var bounds = mesh.bounds;
                hardscape.Add(SaveProfile(WoodProfilePath(i), $"杜鵑根 {i + 1}", HardscapeKind.Wood, mesh, woodMaterial, 0.1f, boxes.ToArray()));
                report.Add($"　杜鵑根 {i + 1}：{bounds.size.x * 100f:F1}×{bounds.size.y * 100f:F1}×{bounds.size.z * 100f:F1} cm，{mesh.triangles.Length / 3} 三角形，{boxes.Count} 個枝段避障盒");
            }

            var catalog = AssetDatabase.LoadAssetAtPath<AquascapeCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<AquascapeCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            var serialized = new SerializedObject(catalog);
            SetList(serialized.FindProperty("hardscape"), hardscape);
            // 調色盤的水草依 Build Plant Species 規格表的順序（AQ-137）。
            SetList(serialized.FindProperty("plants"), BuildPlantSpecies.PalettePaths().ConvertAll(path => (Object)AssetDatabase.LoadAssetAtPath<PlantProfile>(path)));
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(catalog);
            SavePanelSettings();
            SaveSelectionRingMaterial();
            AssetDatabase.SaveAssets();
            Debug.Log("[Aquarium] 造景資產已產生（" + CatalogPath + "）：\n" + string.Join("\n", report));
        }

        // ------------------------------------------------------------------
        // 青龍石：稜角分明、縱向紋路、灰色帶白紋
        // ------------------------------------------------------------------

        private static Mesh BuildRock(int variant)
        {
            var random = new System.Random(6300 + variant * 13);
            float R(float a, float b) => a + (float)random.NextDouble() * (b - a);
            var sphere = Icosphere(3, out var triangles);
            var size = new float3(R(0.06f, 0.1f), R(0.07f, 0.12f), R(0.05f, 0.08f)) * 0.5f;
            var offset = new float3(R(0f, 100f), R(0f, 100f), R(0f, 100f));
            // 3～5 個隨機平面切出稜角：平面外側的頂點壓回平面上。
            var cuts = new List<float4>();
            var cutCount = 3 + variant % 3;
            for (var c = 0; c < cutCount; c++)
            {
                var normal = math.normalize(new float3(R(-1f, 1f), R(-0.4f, 1f), R(-1f, 1f)));
                cuts.Add(new float4(normal, R(0.62f, 0.8f)));
            }
            var positions = new Vector3[sphere.Length];
            var colors = new Color[sphere.Length];
            for (var i = 0; i < sphere.Length; i++)
            {
                var p = sphere[i];
                var n = 0.18f * noise.snoise(p * 2.1f + offset) + 0.07f * noise.snoise(p * 5.3f + offset);
                p *= 1f + n;
                foreach (var cut in cuts)
                {
                    var distance = math.dot(p, cut.xyz) - cut.w;
                    if (distance > 0f) p -= cut.xyz * distance;
                }
                positions[i] = p * size;
                // 縱向白紋：沿水平方向變化快、垂直方向變化慢的 noise。
                var streak = noise.snoise(new float3(p.x * 9f, p.y * 1.2f, p.z * 9f) + offset);
                // 頂點色是線性空間：青龍石的深灰約 sRGB 0.45，白紋約 sRGB 0.7。
                var gray = math.lerp(0.12f, 0.2f, noise.snoise(p * 3f + offset) * 0.5f + 0.5f);
                var color = Color.Lerp(new Color(gray, gray * 1.01f, gray * 1.04f), new Color(0.42f, 0.42f, 0.41f), math.smoothstep(0.55f, 0.8f, streak));
                colors[i] = color;
            }
            // 石頭大致是凸的：每個三角形的正面（Unity 為 cross(b - a, c - a) 方向）都要朝外，朝內就翻轉。
            for (var i = 0; i < triangles.Count; i += 3)
            {
                var a = positions[triangles[i]];
                var b = positions[triangles[i + 1]];
                var c = positions[triangles[i + 2]];
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), a + b + c) < 0f)
                    (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);
            }
            // 原點移到底部中心；底部 20% 高度（埋入的部分）顏色較深。
            var minY = float.MaxValue;
            var maxY = float.MinValue;
            foreach (var p in positions) { minY = math.min(minY, p.y); maxY = math.max(maxY, p.y); }
            for (var i = 0; i < positions.Length; i++)
            {
                positions[i].y -= minY;
                var t = positions[i].y / (maxY - minY);
                colors[i] *= math.lerp(0.55f, 1f, math.smoothstep(0f, 0.2f, t));
                colors[i].a = 1f;
            }
            return Finish($"SeiryuStone_{variant}", positions, colors, triangles);
        }

        private static float3[] Icosphere(int subdivisions, out List<int> triangles)
        {
            var t = (1f + math.sqrt(5f)) / 2f;
            var vertices = new List<float3>
            {
                new float3(-1, t, 0), new float3(1, t, 0), new float3(-1, -t, 0), new float3(1, -t, 0),
                new float3(0, -1, t), new float3(0, 1, t), new float3(0, -1, -t), new float3(0, 1, -t),
                new float3(t, 0, -1), new float3(t, 0, 1), new float3(-t, 0, -1), new float3(-t, 0, 1),
            };
            for (var i = 0; i < vertices.Count; i++) vertices[i] = math.normalize(vertices[i]);
            triangles = new List<int>
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
            };
            var midpoints = new Dictionary<long, int>();
            for (var s = 0; s < subdivisions; s++)
            {
                var next = new List<int>(triangles.Count * 4);
                for (var i = 0; i < triangles.Count; i += 3)
                {
                    int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                    int ab = Midpoint(a, b), bc = Midpoint(b, c), ca = Midpoint(c, a);
                    next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                triangles = next;
            }
            return vertices.ToArray();

            int Midpoint(int a, int b)
            {
                var key = ((long)math.min(a, b) << 32) | (uint)math.max(a, b);
                if (midpoints.TryGetValue(key, out var index)) return index;
                vertices.Add(math.normalize((vertices[a] + vertices[b]) * 0.5f));
                midpoints[key] = vertices.Count - 1;
                return vertices.Count - 1;
            }
        }

        // ------------------------------------------------------------------
        // 杜鵑根：從底部分岔、細枝往上伸展的錐形管
        // ------------------------------------------------------------------

        private static Mesh BuildWood(int variant, List<HardscapeObstacleBox> boxes)
        {
            var random = new System.Random(6400 + variant * 17);
            var positions = new List<Vector3>();
            var colors = new List<Color>();
            var triangles = new List<int>();
            var trunkLength = 0.08f + variant * 0.02f;
            var lean = math.normalize(new float3((float)random.NextDouble() - 0.5f, 0f, (float)random.NextDouble() - 0.5f));
            var direction = math.normalize(new float3(0f, 1f, 0f) + lean * 0.5f);
            Branch(random, new float3(0f, 0.012f, 0f), direction, trunkLength, 0.011f, 0, positions, colors, triangles, boxes);
            // 根部往兩側攤開的粗根，讓沉木站得穩、看起來埋在底砂裡。
            for (var k = 0; k < 2; k++)
            {
                var angle = (float)random.NextDouble() * math.PI * 2f;
                var root = math.normalize(new float3(math.cos(angle), 0.15f, math.sin(angle)));
                Branch(random, new float3(0f, 0.012f, 0f), root, 0.05f, 0.008f, 2, positions, colors, triangles, boxes);
            }
            var minY = float.MaxValue;
            var maxY = float.MinValue;
            foreach (var p in positions) { minY = math.min(minY, p.y); maxY = math.max(maxY, p.y); }
            for (var i = 0; i < positions.Count; i++)
            {
                var p = positions[i];
                p.y -= minY;
                positions[i] = p;
                var t = p.y / (maxY - minY);
                var c = colors[i] * math.lerp(0.6f, 1f, math.smoothstep(0f, 0.15f, t));
                c.a = 1f;
                colors[i] = c;
            }
            for (var i = 0; i < boxes.Count; i++)
            {
                var box = boxes[i];
                box.center.y -= minY;
                boxes[i] = box;
            }
            return Finish($"SpiderWood_{variant}", positions.ToArray(), colors.ToArray(), triangles);
        }

        private static void Branch(System.Random random, float3 start, float3 direction, float length, float radius, int depth,
            List<Vector3> positions, List<Color> colors, List<int> triangles, List<HardscapeObstacleBox> boxes)
        {
            const int Segments = 6;
            const int Radial = 6;
            var spine = new float3[Segments + 1];
            spine[0] = start;
            var bend = math.normalize(new float3((float)random.NextDouble() - 0.5f, 0.2f, (float)random.NextDouble() - 0.5f));
            for (var i = 1; i <= Segments; i++)
            {
                // 往上彎：杜鵑根的細枝向上伸展。
                var t = i / (float)Segments;
                var d = math.normalize(direction + bend * (0.25f * t) + new float3(0f, 0.35f * t * (depth + 1) * 0.5f, 0f));
                spine[i] = spine[i - 1] + d * (length / Segments);
            }
            var tipRadius = radius * 0.45f;
            // 線性空間：深棕樹皮，枝梢略淺。
            var bark = new Color(0.07f, 0.045f, 0.03f);
            var light = new Color(0.15f, 0.1f, 0.065f);
            var baseIndex = positions.Count;
            for (var i = 0; i <= Segments; i++)
            {
                var t = i / (float)Segments;
                var forward = math.normalize(spine[math.min(i + 1, Segments)] - spine[math.max(i - 1, 0)]);
                var side = math.normalize(math.cross(forward, math.abs(forward.y) < 0.95f ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f)));
                var up = math.cross(side, forward);
                var r = math.lerp(radius, tipRadius, t);
                for (var k = 0; k <= Radial; k++)
                {
                    var a = k / (float)Radial * math.PI * 2f;
                    var bump = 1f + 0.12f * noise.snoise(spine[i] * 60f + new float3(a, 0f, depth));
                    positions.Add(spine[i] + (side * math.cos(a) + up * math.sin(a)) * r * bump);
                    colors.Add(Color.Lerp(bark, light, t * 0.6f + 0.2f * noise.snoise(spine[i] * 40f)));
                }
            }
            for (var i = 0; i < Segments; i++)
            for (var k = 0; k < Radial; k++)
            {
                var a = baseIndex + i * (Radial + 1) + k;
                var b = a + Radial + 1;
                triangles.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
            }
            // 每個枝段一個細長旋轉盒。
            var end = spine[Segments];
            var axis = end - start;
            boxes.Add(new HardscapeObstacleBox
            {
                center = (start + end) * 0.5f,
                rotation = Quaternion.LookRotation(math.normalize(axis), math.abs(math.normalize(axis).y) < 0.95f ? Vector3.up : Vector3.right),
                halfSize = new Vector3(radius, radius, math.length(axis) * 0.5f),
            });

            if (depth >= 2) return;
            var children = depth == 0 ? 3 : 2;
            for (var c = 0; c < children; c++)
            {
                var at = spine[Segments - (c % 2 == 0 ? 0 : 2)];
                var angle = (c / (float)children + (float)random.NextDouble() * 0.2f) * math.PI * 2f;
                var spread = new float3(math.cos(angle), 0f, math.sin(angle));
                var childDirection = math.normalize(direction * 0.7f + spread * 0.55f + new float3(0f, 0.3f, 0f));
                Branch(random, at, childDirection, length * (0.7f + 0.15f * (float)random.NextDouble()), tipRadius * 1.05f, depth + 1,
                    positions, colors, triangles, boxes);
            }
        }

        // ------------------------------------------------------------------

        private static Mesh Finish(string name, Vector3[] positions, Color[] colors, List<int> triangles)
        {
            var mesh = new Mesh { name = name };
            mesh.vertices = positions;
            mesh.colors = colors;
            mesh.uv = new Vector2[positions.Length];
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh SaveMesh(Mesh mesh, string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            EditorUtility.CopySerialized(mesh, existing);
            // CopySerialized 只更新 CPU 端資料，GPU 上仍是舊網格；重新上傳，畫面才會立即反映。
            existing.UploadMeshData(false);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }

        /// <summary>造景 UI 的 PanelSettings（AQ-66）：以 1920×1080 為參考解析度縮放，使用專案的執行期主題。</summary>
        internal static PanelSettings SavePanelSettings()
        {
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(settings, PanelSettingsPath);
            }
            settings.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1920, 1080);
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 0.5f;
            EditorUtility.SetDirty(settings);
            return settings;
        }

        /// <summary>選取物件在底砂上的投影圈（AQ-68）：不受光的淡綠色線。</summary>
        internal static Material SaveSelectionRingMaterial()
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            var material = AssetDatabase.LoadAssetAtPath<Material>(SelectionRingPath);
            if (material == null)
            {
                material = new Material(shader) { name = "Aquascape_SelectionRing" };
                AssetDatabase.CreateAsset(material, SelectionRingPath);
            }
            material.shader = shader;
            material.SetColor("_BaseColor", new Color(0.55f, 1f, 0.8f));
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material SaveMaterial(string name, Color color, float smoothness)
        {
            var path = $"{MaterialFolder}/{name}.mat";
            var shader = Shader.Find("Aquarium/Hardscape");
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static HardscapeProfile SaveProfile(string path, string displayName, HardscapeKind kind, Mesh mesh, Material material,
            float bury, HardscapeObstacleBox[] boxes)
        {
            var profile = AssetDatabase.LoadAssetAtPath<HardscapeProfile>(path);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<HardscapeProfile>();
                AssetDatabase.CreateAsset(profile, path);
            }
            var serialized = new SerializedObject(profile);
            serialized.FindProperty("displayName").stringValue = displayName;
            serialized.FindProperty("kind").enumValueIndex = (int)kind;
            if (kind == HardscapeKind.Wood)
                Recognition.RecognitionAuthoring.Write(serialized, WoodCatalogId, "hardscape.wood.branch", WoodDescription, RecognitionLayer.MidBack);
            else
                Recognition.RecognitionAuthoring.Write(serialized, RockCatalogId, "hardscape.rock", RockDescription, RecognitionLayer.MidBack);
            serialized.FindProperty("mesh").objectReferenceValue = mesh;
            serialized.FindProperty("material").objectReferenceValue = material;
            serialized.FindProperty("buryFraction").floatValue = bury;
            // 照片重建的 sizeScale 以實際尺寸為基準（AQ-157）。
            serialized.FindProperty("nominalSizeM").vector3Value = mesh != null ? mesh.bounds.size : Vector3.zero;
            serialized.FindProperty("scaleRange").vector2Value = new Vector2(0.5f, 2f);
            serialized.FindProperty("maxTilt").floatValue = 35f;
            var list = serialized.FindProperty("obstacleBoxes");
            list.arraySize = boxes.Length;
            for (var i = 0; i < boxes.Length; i++)
            {
                var element = list.GetArrayElementAtIndex(i);
                element.FindPropertyRelative("center").vector3Value = boxes[i].center;
                element.FindPropertyRelative("rotation").quaternionValue = boxes[i].rotation;
                element.FindPropertyRelative("halfSize").vector3Value = boxes[i].halfSize;
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(profile);
            return profile;
        }

        private static void SetList<T>(SerializedProperty property, List<T> items) where T : Object
        {
            property.arraySize = items.Count;
            for (var i = 0; i < items.Count; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }
    }
}

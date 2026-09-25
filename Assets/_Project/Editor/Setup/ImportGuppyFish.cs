using Aquarium.Fish;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 將 Blender 匯出的孔雀魚 FBX 轉成專案的 +Z 魚體網格，並套用 FishSwim 貼圖材質。
    /// FBX 只作為來源資產；場景使用轉換後的 Mesh，執行時不依賴 Blender。
    /// </summary>
    public static class ImportGuppyFish
    {
        private const string ModelPath = "Assets/_Project/Art/Models/Guppy.fbx";
        private const string MeshPath = "Assets/_Project/Art/Models/Guppy_Mesh.asset";
        private const string MaterialPath = "Assets/_Project/Art/Materials/Guppy.mat";
        private const string AlbedoPath = "Assets/_Project/Art/Textures/Guppy_Albedo.png";
        private const string NormalPath = "Assets/_Project/Art/Textures/Guppy_Normal.png";
        private const string AoPath = "Assets/_Project/Art/Textures/Guppy_AO.png";
        private const string GlossPath = "Assets/_Project/Art/Textures/Guppy_Gloss.png";

        [MenuItem("Aquarium/Setup/Import Guppy Fish")]
        public static void Run()
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var sourceFilter = source != null ? source.GetComponentInChildren<MeshFilter>(true) : null;
            if (sourceFilter == null || sourceFilter.sharedMesh == null)
            {
                Debug.LogError($"[Aquarium] 找不到 {ModelPath} 的 Mesh。請先放入 Guppy.fbx。");
                return;
            }

            var mesh = BuildProjectMesh(sourceFilter.sharedMesh);
            mesh = SaveMesh(mesh);
            ConfigureTexture(AlbedoPath, false);
            ConfigureTexture(NormalPath, true);
            ConfigureTexture(AoPath, false);
            ConfigureTexture(GlossPath, false);
            var material = BuildMaterial(mesh);
            ApplyToScene(mesh, material);

            Debug.Log($"[Aquarium] 孔雀魚匯入完成：{MeshPath}\n材質：{MaterialPath}\n三條魚已改用 FishSwim 貼圖材質。");
        }

        private static Mesh BuildProjectMesh(Mesh source)
        {
            var mesh = Object.Instantiate(source);
            mesh.name = "Guppy_Mesh";

            // Blender 來源模型的魚身長軸在 +Y；繞 X 軸 90° 將 +Y 對齊專案慣例的 +Z。
            var axisRotation = Quaternion.Euler(90f, 0f, 0f);
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var tangents = mesh.tangents;
            for (var i = 0; i < vertices.Length; i++)
            {
                vertices[i] = axisRotation * vertices[i];
                if (normals.Length == vertices.Length) normals[i] = axisRotation * normals[i];
                if (tangents.Length == vertices.Length)
                {
                    var tangent = axisRotation * new Vector3(tangents[i].x, tangents[i].y, tangents[i].z);
                    tangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, tangents[i].w);
                }
            }
            mesh.vertices = vertices;
            // Blender 舊檔案的法線方向不一定能直接沿用；重算後可確保 URP 正面剔除與法線貼圖一致。
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh SaveMesh(Mesh mesh)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(mesh);
                mesh = existing;
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, MeshPath);
            }
            AssetDatabase.SaveAssets();
            return mesh;
        }

        private static Material BuildMaterial(Mesh mesh)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(Shader.Find("Aquarium/Fish Swim")) { name = "Guppy" };
                AssetDatabase.CreateAsset(material, MaterialPath);
            }

            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_Smoothness", 0.58f);
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_NormalScale", 0.85f);
            material.SetFloat("_AOStrength", 0.8f);
            material.SetFloat("_GlossStrength", 0.9f);
            material.SetFloat("_WaveLength", 1f);

            // 從網格實測取值，不可寫死：BuildProjectMesh 會旋轉軸向並重算 bounds，
            // 範圍由網格決定。兩者對不上時 shader 的 t 會偏移，頭部就不是零振幅。
            var bounds = mesh.bounds;
            material.SetFloat("_HeadZ", bounds.max.z);
            material.SetFloat("_TailZ", bounds.min.z);
            material.SetFloat("_TailStart", 0.72f);
            material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(AlbedoPath));
            material.SetTexture("_NormalMap", AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath));
            material.SetTexture("_AOMap", AssetDatabase.LoadAssetAtPath<Texture2D>(AoPath));
            material.SetTexture("_GlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(GlossPath));
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            return material;
        }

        private static void ConfigureTexture(string path, bool normal)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !normal && path != AoPath && path != GlossPath;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
        }

        private static void ApplyToScene(Mesh mesh, Material material)
        {
            var motors = Object.FindObjectsByType<FishMotor>(FindObjectsInactive.Include);
            foreach (var motor in motors)
            {
                if (!motor.gameObject.name.StartsWith("Fish_")) continue;
                var filter = motor.GetComponent<MeshFilter>();
                if (filter == null) continue;
                filter.sharedMesh = mesh;
                var renderer = filter.GetComponent<MeshRenderer>();
                if (renderer != null) renderer.sharedMaterial = material;
                motor.enabled = true;
                EditorUtility.SetDirty(filter.gameObject);
            }
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (scene.IsValid()) UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
        }
    }
}

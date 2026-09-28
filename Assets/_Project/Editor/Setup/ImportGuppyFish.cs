using Aquarium.Fish;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 將 Blender 匯出的孔雀魚 FBX 轉成專案的 +Z 魚體網格，並套用 FishSwim 貼圖材質。
    /// FBX 只作為來源資產；場景使用轉換後的 Mesh，執行時不依賴 Blender。
    /// 方向、頭尾範圍與魚鰭遮罩改由通用的 <see cref="FishModelImporter"/> 自動判斷（AQ-92）；
    /// 這裡保留孔雀魚專用的貼圖與材質設定，以及把開啟中場景的 Fish_* 換成孔雀魚。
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
            // 通用的魚模型轉換（AQ-92）：主軸分析決定頭朝 +Z、背朝 +Y，推估魚鰭遮罩（UV2.x），原點移到包圍盒中心。
            // 法線與切線重算（丟棄 FBX 的作者法線：孔雀魚是有機造型，全平滑可接受；Blender 2.79 舊檔的法線方向也不可靠）。
            var mesh = FishModelImporter.Convert(source, FishModelImporter.Options.Default).Mesh;
            mesh.name = "Guppy_Mesh";
            return mesh;
        }

        private static Mesh SaveMesh(Mesh mesh)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                // CopySerialized 不會重新上傳 GPU 端的頂點配置：重設 UV2（魚鰭遮罩）讓網格重建並上傳。
                var masks = new System.Collections.Generic.List<Vector2>();
                mesh.GetUVs(1, masks);
                existing.SetUVs(1, masks);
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

using System;
using System.Collections.Generic;
using Aquarium.Fish;
using Aquarium.Shop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>正三角燈專用匯入與遊戲預覽，保留其他物種及原始遊戲場景。</summary>
    public static class ImportHarlequinRasbora
    {
        public const string Source = "Assets/_Project/Art/Models/Fish/HarlequinRasbora/HarlequinRasbora.fbx";
        public const string TexturePath = "Assets/_Project/Art/Models/Fish/HarlequinRasbora/HarlequinRasbora_Albedo.png";
        public const string ProfilePath = "Assets/_Project/Data/FishProfile_HarlequinRasbora.asset";
        public const string MeshPath = "Assets/_Project/Art/Meshes/Fish_HarlequinRasbora.asset";
        public const string MaterialPath = "Assets/_Project/Art/Materials/Fish_HarlequinRasbora.mat";
        public const string AppearancePath = "Assets/_Project/Data/FishAppearance_HarlequinRasbora.asset";
        public const string PreviewPath = "Assets/_Project/Scenes/HarlequinRasboraPreview.unity";
        private const float BodyAtlasStart = 240f / 640f;

        [MenuItem("Aquarium/Setup/Import Harlequin Rasbora")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("請先離開 Play Mode 再匯入。");
            AssetDatabase.ImportAsset(Source, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(Source) as ModelImporter;
            if (importer == null) throw new InvalidOperationException("找不到正三角燈 FBX。");
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importCameras = false;
            importer.importLights = false;
            importer.isReadable = true;
            importer.SaveAndReimport();
            var textureImporter = AssetImporter.GetAtPath(TexturePath) as TextureImporter;
            textureImporter.sRGBTexture = true;
            textureImporter.alphaSource = TextureImporterAlphaSource.FromInput;
            textureImporter.alphaIsTransparency = true;
            textureImporter.mipmapEnabled = true;
            textureImporter.textureCompression = TextureImporterCompression.Uncompressed;
            textureImporter.wrapMode = TextureWrapMode.Clamp;
            textureImporter.SaveAndReimport();

            var source = AssetDatabase.LoadAssetAtPath<GameObject>(Source).GetComponentInChildren<MeshFilter>().sharedMesh;
            // 圖集的上方是身體；u=0 靠頭、u=1 靠尾，v 較低是背。從 UV 推回 FBX 實際軸向，避免座標系轉換猜測。
            var head = Vector3.zero; var tail = Vector3.zero; var back = Vector3.zero; var belly = Vector3.zero;
            int hc = 0, tc = 0, bc = 0, vc = 0;
            var vertices = source.vertices; var uv = source.uv;
            for (var i = 0; i < vertices.Length; i++)
            {
                if (uv[i].y < BodyAtlasStart) continue;
                if (uv[i].x < 0.15f) { head += vertices[i]; hc++; }
                if (uv[i].x > 0.85f) { tail += vertices[i]; tc++; }
                if (uv[i].y < 0.43f) { back += vertices[i]; bc++; }
                if (uv[i].y > 0.94f) { belly += vertices[i]; vc++; }
            }
            if (hc == 0 || tc == 0 || bc == 0 || vc == 0) throw new InvalidOperationException("來源圖集不符合魚身／魚鰭配置。");
            var options = FishModelImporter.Options.Default;
            options.HeadAxis = (head / hc - tail / tc).normalized;
            options.DorsalAxis = (back / bc - belly / vc).normalized;
            options.TotalLength = 0.04f;
            var result = FishModelImporter.Import(Source, MeshPath, MaterialPath, AppearancePath, options);
            if (result == null) throw new InvalidOperationException("魚模型轉換失敗。");
            // 同一張圖集的魚鰭區是獨立 UV 島，可精確標記，包含身體輪廓內的胸鰭。
            var mesh = result.Mesh;
            var masks = new List<Vector2>(mesh.vertexCount);
            foreach (var p in mesh.uv) masks.Add(new Vector2(p.y < BodyAtlasStart - 0.00001f ? 1f : 0f, 0f));
            mesh.SetUVs(1, masks);
            EditorUtility.SetDirty(mesh);
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            material.SetTexture("_BaseMap", texture);
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_BaseAlphaCutoff", 0.08f);
            material.SetFloat("_WaveLength", 1f);
            material.SetFloat("_TailStart", 0.78f);
            material.SetFloat("_Smoothness", 0.45f);
            material.SetFloat("_Metallic", 0.05f);
            FishKitMotionImporter.Apply(mesh, material);
            EditorUtility.SetDirty(material);
            var appearance = AssetDatabase.LoadAssetAtPath<FishAppearance>(AppearancePath);
            var look = new SerializedObject(appearance);
            look.FindProperty("tint").colorValue = Color.white;
            look.FindProperty("baseMap").objectReferenceValue = texture;
            Float(look, "smoothness", 0.45f);
            Float(look, "metallic", 0.05f);
            Float(look, "scaleNormalStrength", 0f);
            Float(look, "iridescenceStrength", 0f);
            Float(look, "eyeRadius", 0f);
            Float(look, "finOpacity", 0.7f);
            Float(look, "finTransmissionStrength", 0.45f);
            look.FindProperty("finTransmission").colorValue = Color.white;
            look.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(appearance);
            var profile = AssetDatabase.LoadAssetAtPath<FishProfile>(ProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<FishProfile>();
                var template = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_NeonTetra.asset");
                if (template != null) EditorUtility.CopySerialized(template, profile);
                AssetDatabase.CreateAsset(profile, ProfilePath);
            }
            var settings = new SerializedObject(profile);
            Recognition.RecognitionAuthoring.Write(settings, "fish.harlequin_rasbora", "fish.rasbora.small",
                "Trigonostigma heteromorpha: copper-orange deep-bodied 4 cm schooling rasbora with a broad black triangular wedge tapering to the tail.", Aquarium.Recognition.RecognitionLayer.Mid);
            settings.FindProperty("appearance").objectReferenceValue = appearance;
            settings.FindProperty("mesh").objectReferenceValue = mesh;
            settings.FindProperty("material").objectReferenceValue = material;
            Float(settings, "bodyLength", 0.04f); Float(settings, "meshScale", 1f);
            Float(settings, "strideLength", 0.65f); Float(settings, "waveAmplitude", 0.0014f);
            Float(settings, "minSpeed", 0.012f); Float(settings, "cruiseSpeed", 0.04f);
            Float(settings, "burstSpeed", 0.105f); Float(settings, "burstAcceleration", 0.4f);
            Float(settings, "maxTurnBend", 0.0025f); Float(settings, "rigidFront", 0.28f);
            Float(settings, "preferredDepthMin", 0.4f); Float(settings, "preferredDepthMax", 0.8f);
            Float(settings, "minTankLiters", 54f);
            Float(settings, "bodyHalfHeight", 0.26f); Float(settings, "tailReach", 0.55f);
            settings.FindProperty("minGroupSize").intValue = 6;
            settings.FindProperty("activityZone").enumValueIndex = (int)FishZone.Middle;
            Float(settings, "variation.fin", 0.02f); Float(settings, "variation.size", 0.15f);
            Float(settings, "variation.hue", 2f);
            settings.FindProperty("bottomBehavior").boolValue = false;
            settings.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(profile);
            BuildFishAnimationAssets.Attach(profile);
            AssetDatabase.SaveAssets();
            Validate();
            Debug.Log("[正三角燈] 匯入完成，使用 Build Harlequin Rasbora Preview 建立遊戲預覽。");
        }

        private static void Float(SerializedObject target, string name, float value) => target.FindProperty(name).floatValue = value;

        [MenuItem("Aquarium/Setup/Build Harlequin Rasbora Preview")]
        public static void BuildPreview()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("請先離開 Play Mode。");
            var active = EditorSceneManager.GetActiveScene();
            if (active.isDirty) throw new InvalidOperationException("請先儲存目前場景，再建立預覽。");
            Run();
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(PreviewPath) == null && !AssetDatabase.CopyAsset(BuildGameScene.ScenePath, PreviewPath))
                throw new InvalidOperationException("無法複製遊戲場景。");
            var scene = EditorSceneManager.OpenScene(PreviewPath, OpenSceneMode.Single);
            // 預覽不載入或自動寫回玩家存檔，避免新魚被讀檔替換。
            foreach (var save in UnityEngine.Object.FindObjectsByType<GameSave>(FindObjectsInactive.Include))
                save.enabled = false;
            var school = UnityEngine.Object.FindAnyObjectByType<FishSchool>();
            if (school == null) throw new InvalidOperationException("遊戲場景找不到 FishSchool。");
            foreach (var motor in UnityEngine.Object.FindObjectsByType<FishMotor>(FindObjectsInactive.Include))
                UnityEngine.Object.DestroyImmediate(motor.gameObject);
            BuildTestFish.AddSpecies(school, AssetDatabase.LoadAssetAtPath<FishProfile>(ProfilePath), 12, 161126, "HarlequinRasbora");
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[正三角燈] 預覽已建立：12 隻正三角燈，沿用遊戲水體、燈光和導航。按 Play 觀察。");
        }

        [MenuItem("Aquarium/Validate/Harlequin Rasbora Import")]
        public static void Validate()
        {
            var profile = AssetDatabase.LoadAssetAtPath<FishProfile>(ProfilePath);
            if (profile == null || profile.Mesh == null || profile.Material == null || profile.Appearance == null)
                throw new InvalidOperationException("正三角燈缺少物種、網格、材質或外觀。");
            var mesh = profile.Mesh;
            if (Mathf.Abs(mesh.bounds.size.z - 0.04f) > 0.0001f || mesh.bounds.size.x < 0.002f)
                throw new InvalidOperationException("正三角燈的尺寸或方向不正確。");
            var uv = mesh.uv; var masks = mesh.uv2;
            if (masks.Length != mesh.vertexCount) throw new InvalidOperationException("魚鰭遮罩不存在。");
            int finCount = 0;
            for (var i = 0; i < masks.Length; i++)
            {
                var fin = uv[i].y < BodyAtlasStart - 0.00001f;
                if ((masks[i].x > 0.5f) != fin) throw new InvalidOperationException("圖集與魚鰭遮罩不一致。");
                if (fin) finCount++;
            }
            if (finCount == 0 || finCount == masks.Length || profile.Material.GetFloat("_BaseAlphaCutoff") <= 0f)
                throw new InvalidOperationException("魚鰭或透明裁切未設定。");
            if (profile.Material.shader.name != "Aquarium/Fish Swim" || profile.Appearance.BaseMap == null)
                throw new InvalidOperationException("魚 Shader 或貼圖未設定。");
            Debug.Log($"[正三角燈驗證通過] 全長 {mesh.bounds.size.z * 100f:F2} cm、{mesh.triangles.Length / 3} 三角形、{finCount} 魚鰭頂點。");
        }
    }
}

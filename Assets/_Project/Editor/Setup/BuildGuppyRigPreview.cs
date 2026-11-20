using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Aquarium.Editor.Setup
{
    /// <summary>獨立呈現原作者骨架動畫，不更動正式魚群或原有孔雀魚資產。</summary>
    public static class BuildGuppyRigPreview
    {
        public const string ModelPath = "Assets/_Project/Art/Models/Fish/GuppyRigged/Guppy_Rigged.fbx";
        public const string ScenePath = "Assets/_Project/Scenes/GuppyRigPreview.unity";
        private const string Folder = "Assets/_Project/Art/Models/Fish/GuppyRigged";
        private const string PrefabPath = Folder + "/Guppy_Rigged.prefab";
        private const string ControllerPath = Folder + "/Guppy_Native.controller";
        private const string MaterialPath = "Assets/_Project/Art/Materials/Guppy_Rigged.mat";

        public static AnimationClip Clip => AssetDatabase.LoadAllAssetsAtPath(ModelPath)
            .OfType<AnimationClip>().First(c => !c.name.StartsWith("__preview__"));

        [MenuItem("Aquarium/Setup/Build Guppy Rig Preview")]
        public static void Build()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("請先離開 Play Mode。");
            if (SceneManager.GetActiveScene().isDirty)
                throw new InvalidOperationException("目前場景有未儲存修改，請先儲存後再建立預覽。");
            ConfigureImport();
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            var original = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Materials/Guppy.mat");
            if (material == null)
            {
                material = new Material(original) { name = "Guppy_Rigged" };
                AssetDatabase.CreateAsset(material, MaterialPath);
            }
            // 動作完全交給蒙皮，避免 shader 再次彎曲。共用原有四張貼圖。
            material.SetFloat("_Amplitude", 0f);
            material.SetFloat("_TurnBend", 0f);
            material.SetFloat("_FishKitDeform", 0f);
            material.SetVector("_CurrentPose", Vector4.zero);
            material.SetVector("_ScaleParams", Vector4.zero);
            material.SetVector("_FinParams", new Vector4(1f, 0f, 0f, 0f));
            EditorUtility.SetDirty(material);
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null) controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            var stateMachine = controller.layers[0].stateMachine;
            var state = stateMachine.states.Length == 0 ? stateMachine.AddState("Native Swim") : stateMachine.states[0].state;
            state.motion = Clip;
            stateMachine.defaultState = state;
            EditorUtility.SetDirty(controller);

            // 先關閉乾淨的原場景，讓同一路徑的預覽可以安全重建。
            for (var i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                    throw new InvalidOperationException("有開啟中的場景尚未儲存。");
            var previousPath = SceneManager.GetActiveScene().path;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            try
            {
                var root = new GameObject("Guppy Rigged");
                var source = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath), root.transform);
                source.name = "Native Model";
                source.transform.localRotation = Quaternion.Euler(0f, 180f, 0f); // 原檔頭朝 Blender +Y，轉為 Unity +Z。
                var animator = source.GetComponent<Animator>();
                if (animator == null) animator = source.AddComponent<Animator>();
                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.enabled = false;
                Clip.SampleAnimation(source, 0f);
                foreach (var renderer in source.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    renderer.sharedMaterials = Enumerable.Repeat(material, renderer.sharedMaterials.Length).ToArray();
                    renderer.updateWhenOffscreen = true;
                    renderer.quality = SkinQuality.Auto;
                }
                var bounds = VertexBounds(source);
                var scale = 0.06f / bounds.size.z;
                source.transform.localScale = Vector3.one * scale;
                source.transform.localPosition = -bounds.center * scale;
                animator.enabled = true;
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                UnityEngine.Object.DestroyImmediate(root);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
                var frozen = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                frozen.name = "Static Reference";
                frozen.transform.position = new Vector3(0f, 0f, -0.043f);
                var frozenAnimator = frozen.GetComponentInChildren<Animator>();
                frozenAnimator.enabled = false;
                Clip.SampleAnimation(frozenAnimator.gameObject, 0f);
                var animated = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                animated.name = "Native Animation";
                animated.transform.position = new Vector3(0f, 0f, 0.043f);
                var camera = new GameObject("Main Camera", typeof(Camera)).GetComponent<Camera>();
                camera.tag = "MainCamera";
                camera.transform.SetPositionAndRotation(new Vector3(0.2f, 0.002f, 0f), Quaternion.LookRotation(Vector3.left));
                camera.orthographic = true;
                camera.orthographicSize = 0.048f;
                camera.nearClipPlane = 0.001f;
                camera.farClipPlane = 2f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.025f, 0.045f, 0.06f);
                var data = camera.GetUniversalAdditionalCameraData();
                data.renderPostProcessing = false;
                data.antialiasing = AntialiasingMode.None;
                var light = new GameObject("Key Light", typeof(Light)).GetComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.8f;
                light.transform.rotation = Quaternion.Euler(35f, -60f, 0f);
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.4f, 0.45f, 0.5f);
                Label("STATIC / FRAME 0", -0.043f, camera);
                Label("NATIVE RIG / 4 s LOOP", 0.043f, camera);
                if (!EditorSceneManager.SaveScene(scene, ScenePath))
                    throw new InvalidOperationException("無法儲存孔雀魚預覽場景。");
                AssetDatabase.SaveAssets();
                Selection.activeGameObject = animated;
                Debug.Log("[GuppyRig] 已建立 6 公分孔雀魚對照場景：左為靜態，右為原始骨架動畫；按 Play 播放。");
            }
            catch
            {
                if (!string.IsNullOrEmpty(previousPath))
                    EditorSceneManager.OpenScene(previousPath, OpenSceneMode.Single);
                throw;
            }
        }

        private static void ConfigureImport()
        {
            var importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
            if (importer == null) throw new InvalidOperationException("請先執行 ExportGuppyRig.py 匯出骨架 FBX。");
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.importAnimation = true;
            importer.isReadable = true;
            importer.optimizeGameObjects = false;
            importer.optimizeBones = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.animationCompression = ModelImporterAnimationCompression.Off;
            var clips = importer.defaultClipAnimations;
            if (clips.Length != 1) throw new InvalidOperationException("預期 FBX 包含一段原始動畫。");
            clips[0].name = "Guppy_NativeSwim";
            clips[0].firstFrame = 0f;
            clips[0].lastFrame = 96f;
            clips[0].loopTime = true;
            clips[0].loopPose = false;
            importer.clipAnimations = clips;
            importer.SaveAndReimport();
        }

        private static Bounds VertexBounds(GameObject source)
        {
            var points = Vertices(source);
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (var p in points) bounds.Encapsulate(p);
            return bounds;
        }

        private static Vector3[] Vertices(GameObject source)
        {
            var points = new System.Collections.Generic.List<Vector3>();
            foreach (var renderer in source.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                var mesh = new Mesh();
                try
                {
                    // 明確取得可再套用 renderer 矩陣的頂點，避免重複計入縮放。
                    renderer.BakeMesh(mesh, true);
                    points.AddRange(mesh.vertices.Select(v => renderer.transform.TransformPoint(v)));
                }
                finally { UnityEngine.Object.DestroyImmediate(mesh); }
            }
            return points.ToArray();
        }

        private static void Label(string title, float z, Camera camera)
        {
            var text = new GameObject(title, typeof(TextMesh)).GetComponent<TextMesh>();
            text.text = title;
            text.anchor = TextAnchor.MiddleCenter;
            text.fontSize = 64;
            text.characterSize = 0.00055f;
            text.color = new Color(0.8f, 0.9f, 0.94f);
            text.transform.SetPositionAndRotation(new Vector3(0f, -0.031f, z), camera.transform.rotation);
        }

        [MenuItem("Aquarium/Validation/Validate Guppy Rig")]
        public static void Validate()
        {
            var root = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath));
            try
            {
                var animator = root.GetComponentInChildren<Animator>();
                animator.enabled = false;
                var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>();
                if (renderers.Length != 4 || renderers.Any(r => r.bones.Length != 43 || r.sharedMesh.bindposes.Length != 43))
                    throw new InvalidOperationException("骨架或蒙皮資料不完整。");
                if (Mathf.Abs(Clip.length - 4f) > 0.01f || !Clip.isLooping)
                    throw new InvalidOperationException("動畫長度或循環設定不正確。");
                Clip.SampleAnimation(animator.gameObject, 0f);
                var first = Vertices(root);
                var bounds = VertexBounds(root);
                if (Mathf.Abs(bounds.size.z - 0.06f) > 0.0001f)
                    throw new InvalidOperationException($"魚體全長不是 6 公分：{bounds.size.z}");
                var maxMove = 0f;
                foreach (var time in new[] { 0.5f, 1f, 1.5f, 2f, 2.5f, 3f, 3.5f })
                {
                    Clip.SampleAnimation(animator.gameObject, time);
                    var points = Vertices(root);
                    for (var i = 0; i < points.Length; i++) maxMove = Mathf.Max(maxMove, Vector3.Distance(first[i], points[i]));
                }
                Clip.SampleAnimation(animator.gameObject, 4f);
                var last = Vertices(root);
                var seam = first.Select((v, i) => Vector3.Distance(v, last[i])).Max();
                if (maxMove < 0.0001f || seam > 0.0001f)
                    throw new InvalidOperationException($"形變或循環銜接異常：move={maxMove}, seam={seam}");
                var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
                if (material.GetFloat("_Amplitude") != 0f || material.GetFloat("_FishKitDeform") != 0f)
                    throw new InvalidOperationException("材質仍啟用額外 shader 變形。");
                Debug.Log($"[GuppyRig] PASS：4 個蒙皮網格、43 根骨頭、4 秒循環；最大形變 {maxMove * 1000f:F2} mm，接縫 {seam * 1000f:F4} mm。");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [MenuItem("Aquarium/Capture Guppy Rig Preview")]
        public static void Capture()
        {
            if (SceneManager.GetActiveScene().path != ScenePath)
                throw new InvalidOperationException("請先開啟 GuppyRigPreview 場景。");
            var animator = GameObject.Find("Native Animation").GetComponentInChildren<Animator>();
            var enabled = animator.enabled;
            var paused = EditorApplication.isPaused;
            const string folder = "Screenshots/GuppyRigPreviewFrames";
            Directory.CreateDirectory(folder);
            try
            {
                if (EditorApplication.isPlaying) EditorApplication.isPaused = true;
                animator.enabled = false;
                for (var i = 0; i < 48; i++)
                {
                    Clip.SampleAnimation(animator.gameObject, i / 12f);
                    Aquarium.Editor.CaptureScreenshot.Capture();
                    File.Copy("Screenshots/latest.png", $"{folder}/frame_{i:D3}.png", true);
                }
            }
            finally
            {
                Clip.SampleAnimation(animator.gameObject, 0f);
                animator.enabled = enabled;
                if (EditorApplication.isPlaying) EditorApplication.isPaused = paused;
            }
        }
    }
}

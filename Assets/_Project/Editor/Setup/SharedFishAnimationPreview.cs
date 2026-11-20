using System;
using System.IO;
using Aquarium.Fish;
using Aquarium.Shop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Aquarium.Editor.Setup
{
    public static class SharedFishAnimationPreview
    {
        public const string ScenePath = "Assets/_Project/Scenes/SharedFishAnimationPreview.unity";
        private static FishProfile Fish(string name) => AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_" + name + ".asset");
        private static void Guard()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("請先離開 Play Mode。");
            for (var i = 0; i < SceneManager.sceneCount; i++) if (SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("請先儲存目前場景。");
        }
        [MenuItem("Aquarium/Setup/Build Shared Fish Animation Preview")]
        public static void Build()
        {
            Guard(); SharedFishAnimationAssets.Build();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camera = new GameObject("Main Camera", typeof(Camera)).GetComponent<Camera>(); camera.tag = "MainCamera";
            camera.transform.SetPositionAndRotation(new Vector3(.2f, 0, 0), Quaternion.LookRotation(Vector3.left));
            camera.orthographic = true; camera.orthographicSize = .046f; camera.nearClipPlane = .001f; camera.farClipPlane = 2;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.025f, .045f, .06f);
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            var light = new GameObject("Key Light", typeof(Light)).GetComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.8f;
            light.transform.rotation = Quaternion.Euler(35, -60, 0);
            RenderSettings.ambientMode = AmbientMode.Flat; RenderSettings.ambientLight = new Color(.4f, .45f, .5f);
            Add(Fish("HarlequinRasbora"), -.04f); Add(Fish("Guppy"), .04f);
            if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new InvalidOperationException("無法儲存預覽。");
            Debug.Log("[SharedFish] 左側正三角燈、右側孔雀魚；同一控制器展示 14 秒動作序列。");
        }
        private static void Add(FishProfile profile, float z)
        {
            var go = new GameObject(profile.name); go.transform.position = new Vector3(0, .003f, z);
            go.AddComponent<MeshFilter>().sharedMesh = profile.Mesh; go.AddComponent<MeshRenderer>().sharedMaterial = profile.Material;
            var demo = go.AddComponent<FishAnimationDemonstration>(); demo.profile = profile;
            var label = new GameObject("Label", typeof(TextMesh)).GetComponent<TextMesh>();
            label.text = profile.name.Replace("FishProfile_", ""); label.fontSize = 64; label.characterSize = .0005f; label.anchor = TextAnchor.MiddleCenter;
            demo.statusLabel = label;
            label.transform.SetPositionAndRotation(new Vector3(0, -.031f, z), Quaternion.LookRotation(Vector3.left));
        }
        [MenuItem("Aquarium/Setup/Build Shared Fish Aquarium Preview")]
        public static void AquariumPreview()
        {
            Guard(); SharedFishAnimationAssets.Build();
            const string path = "Assets/_Project/Scenes/SharedFishAquariumPreview.unity";
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null && !AssetDatabase.CopyAsset(ImportHarlequinRasbora.PreviewPath, path))
                throw new InvalidOperationException("請先建立正三角燈魚缸預覽。");
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            foreach (var save in UnityEngine.Object.FindObjectsByType<GameSave>(FindObjectsInactive.Include)) save.enabled = false;
            foreach (var motor in UnityEngine.Object.FindObjectsByType<FishMotor>(FindObjectsInactive.Include)) UnityEngine.Object.DestroyImmediate(motor.gameObject);
            var school = UnityEngine.Object.FindAnyObjectByType<FishSchool>();
            if (school == null) throw new InvalidOperationException("缺少 FishSchool。");
            BuildTestFish.AddSpecies(school, Fish("HarlequinRasbora"), 6, 178, "Rasbora");
            BuildTestFish.AddSpecies(school, Fish("Guppy"), 6, 179, "Guppy");
            EditorSceneManager.SaveScene(scene);
        }
        [MenuItem("Aquarium/Capture Shared Fish Animation Preview")]
        public static void Capture()
        {
            if (SceneManager.GetActiveScene().path != ScenePath) throw new InvalidOperationException("請開啟共用動作對照場景。");
            var demos = UnityEngine.Object.FindObjectsByType<FishAnimationDemonstration>();
            var paused = EditorApplication.isPaused;
            var states = Array.ConvertAll(demos, d => d.State);
            foreach (var demo in demos) demo.State = default;
            const string folder = "Screenshots/SharedFishAnimationFrames"; Directory.CreateDirectory(folder);
            try
            {
                if (EditorApplication.isPlaying) EditorApplication.isPaused = true;
                for (var frame = 0; frame < 168; frame++)
                {
                    foreach (var demo in demos) demo.Step(frame / 12f, 1f / 12f);
                    Aquarium.Editor.CaptureScreenshot.Capture(); File.Copy("Screenshots/latest.png", $"{folder}/frame_{frame:D3}.png", true);
                }
            }
            finally
            {
                for (var i = 0; i < demos.Length; i++) { demos[i].State = states[i]; demos[i].Step(0, 0); }
                if (EditorApplication.isPlaying) EditorApplication.isPaused = paused;
            }
        }
        [MenuItem("Aquarium/Validation/Validate Shared Fish Animation")]
        public static void Validate()
        {
            foreach (var name in new[] { "HarlequinRasbora", "Guppy" })
            {
                var f = Fish(name);
                if (f == null || f.Mesh == null || f.Animation == null || f.Material.GetFloat("_FishKitDeform") != 1) throw new InvalidOperationException(name + " 未接入共用動畫。");
                var rig = new System.Collections.Generic.List<Vector4>(); f.Mesh.GetUVs(2, rig);
                if (rig.Count != f.Mesh.vertexCount || ShaderUtil.ShaderHasError(f.Material.shader)) throw new InvalidOperationException(name + " 缺少部位資料或 Shader 無效。");
                var state = new FishAnimationState();
                var modes = new System.Collections.Generic.HashSet<FishAnimationMode>();
                for (var i = 0; i < 840; i++)
                {
                    float t = i / 60f;
                    var input = new FishAnimationInput { BodyLength = f.BodyLength, CruiseSpeed = f.CruiseSpeed, BurstSpeed = f.BurstSpeed, Health = 1,
                        Speed = t < 2 ? 0 : t < 5 ? f.CruiseSpeed : t < 6 ? Mathf.Lerp(f.CruiseSpeed, 0, (t-5)/.6f) : t < 8 ? 0 : t < 12 ? f.CruiseSpeed : f.BurstSpeed,
                        TurnRateDegrees = t >= 8 && t < 12 ? (t < 10 ? 75 : -75) : 0, Bursting = t >= 12 };
                    var p = FishAnimation.Tick(ref state, input, f.Animation, 1f / 60f, 17);
                    if (!float.IsFinite(p.Phase + p.Amplitude + p.FinPose.x + p.Motion.w)) throw new InvalidOperationException(name + " 產生非有限姿態。");
                    modes.Add(p.Mode);
                }
                foreach (FishAnimationMode mode in Enum.GetValues(typeof(FishAnimationMode))) if (!modes.Contains(mode)) throw new InvalidOperationException(name + " 未涵蓋動作 " + mode);
                Debug.Log($"[SharedFish] {name} PASS：{f.Mesh.vertexCount} 頂點、5 種動作，共用 FishAnimation/Fish Swim。");
            }
            // 缺部位／未來格式必須在寫入前被拒絕。
            foreach (var json in new[] { "{}", "{\"schemaVersion\":99}" })
            {
                var text = new TextAsset(json); bool rejected = false;
                try { FishMotionImporter.Read(text); } catch (InvalidOperationException) { rejected = true; }
                finally { UnityEngine.Object.DestroyImmediate(text); }
                if (!rejected) throw new InvalidOperationException("錯誤資料未被拒絕。");
            }
            ValidateFishAnimation.Run(); FishKitMotionImporter.Validate();
        }
    }
}

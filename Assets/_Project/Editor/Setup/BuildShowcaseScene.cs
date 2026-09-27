using System.IO;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Tank;
using Aquarium.Viewing;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 階段 6 的驗收場景（AQ-77）：以 Build Aquascape Scene 的流程重建 AquariumShowcase.unity，
    /// 再加入觀賞攝影機（Cinemachine：正面觀賞、微距、跟拍）。內容與既有檔案只差 fileID 時保留原檔。
    /// 後製、日夜週期在後續 issue 加進 <see cref="Build"/>。
    /// </summary>
    public static class BuildShowcaseScene
    {
        internal const string ScenePath = "Assets/_Project/Scenes/AquariumShowcase.unity";
        internal const string NoisePath = "Assets/_Project/Data/Camera/CameraNoise_Breathing.asset";
        private const string RootName = "Showcase";
        private const int FishCount = 14;

        [MenuItem("Aquarium/Setup/Build Showcase Scene")]
        public static void Run()
        {
            var tetra = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_NeonTetra.asset");
            BuildTestScene.Run(FishCount, tetra, scenePath: ScenePath, afterBuild: scene =>
            {
                if (SetupStage4Atmosphere.Build(scene) != null) SetupLightShafts.Build(scene);
                BuildAquascapeScene.Build(scene);
                Build(scene);
            });
        }

        /// <summary>在場景中加入階段 6 的內容。</summary>
        internal static GameObject Build(Scene scene)
        {
            var camera = Camera.main;
            var swim = Object.FindAnyObjectByType<SwimBounds>();
            if (camera == null || swim == null)
            {
                Debug.LogError("[Aquarium] Build Showcase Scene：場景中沒有 Main Camera 或 SwimBounds。");
                return null;
            }
            var root = new GameObject(RootName);
            SceneManager.MoveGameObjectToScene(root, scene);

            // Brain 掛在主攝影機上；造景模式時由 AquariumCameraRig 暫停，交給 AquascapeCamera。
            var brain = camera.gameObject.AddComponent<CinemachineBrain>();
            var cameras = new GameObject("Cameras").transform;
            cameras.SetParent(root.transform, false);

            // 正面觀賞：與原本的觀賞視角相同，加上極輕微的呼吸感晃動。
            var front = CreateCamera("CM_Front", cameras, camera.transform.position, camera.transform.rotation, camera.fieldOfView, camera);
            var noise = front.gameObject.AddComponent<CinemachineBasicMultiChannelPerlin>();
            noise.NoiseProfile = SaveBreathingNoise();
            noise.AmplitudeGain = 1f;
            noise.FrequencyGain = 1f;

            // 微距與跟拍：先放佔位構圖，AQ-79／AQ-80 換成追蹤目標魚。
            var tank = swim.WorldBounds;
            var frontGlassZ = tank.min.z;
            var macroPosition = new Vector3(tank.center.x, tank.center.y, frontGlassZ - 0.3f);
            var macro = CreateCamera("CM_Macro", cameras, macroPosition, Quaternion.LookRotation(tank.center - macroPosition), 18f, camera);
            var followPosition = new Vector3(tank.center.x + 0.2f, tank.center.y + 0.05f, frontGlassZ - 0.55f);
            var follow = CreateCamera("CM_Follow", cameras, followPosition, Quaternion.LookRotation(tank.center - followPosition), 30f, camera);

            var rig = root.AddComponent<AquariumCameraRig>();
            rig.Configure(brain, front, macro, follow,
                AssetDatabase.LoadAssetAtPath<UnityEngine.InputSystem.InputActionAsset>(BuildAquascapeAssets.InputActionsPath),
                Object.FindAnyObjectByType<AquascapeMode>());
            rig.SetMode(ViewMode.Front);

            Debug.Log("[Aquarium] Build Showcase Scene：觀賞攝影機（正面觀賞、微距、跟拍）已建立；按 1／2／3／C 切換。");
            return root;
        }

        private static CinemachineCamera CreateCamera(string name, Transform parent, Vector3 position, Quaternion rotation, float fieldOfView, Camera reference)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, rotation);
            var camera = go.AddComponent<CinemachineCamera>();
            var lens = LensSettings.Default;
            lens.FieldOfView = fieldOfView;
            lens.NearClipPlane = reference.nearClipPlane;
            lens.FarClipPlane = reference.farClipPlane;
            camera.Lens = lens;
            camera.Priority.Enabled = true;
            camera.Priority.Value = AquariumCameraRig.InactivePriority;
            return camera;
        }

        /// <summary>
        /// 呼吸感晃動：只有旋轉，0.1～0.3 Hz、振幅 0.05～0.12 度，像手持相機架在三腳架上的細微漂移。
        /// 覆寫既有資產並保留 GUID。
        /// </summary>
        private static NoiseSettings SaveBreathingNoise()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(NoisePath));
            var noise = AssetDatabase.LoadAssetAtPath<NoiseSettings>(NoisePath);
            if (noise == null)
            {
                noise = ScriptableObject.CreateInstance<NoiseSettings>();
                AssetDatabase.CreateAsset(noise, NoisePath);
            }
            NoiseSettings.NoiseParams Wave(float frequency, float amplitude) =>
                new NoiseSettings.NoiseParams { Frequency = frequency, Amplitude = amplitude, Constant = false };
            noise.PositionNoise = new NoiseSettings.TransformNoiseParams[0];
            noise.OrientationNoise = new[]
            {
                new NoiseSettings.TransformNoiseParams { X = Wave(0.13f, 0.08f), Y = Wave(0.11f, 0.12f), Z = Wave(0.07f, 0.03f) },
                new NoiseSettings.TransformNoiseParams { X = Wave(0.29f, 0.03f), Y = Wave(0.23f, 0.05f), Z = Wave(0.19f, 0.01f) },
            };
            EditorUtility.SetDirty(noise);
            AssetDatabase.SaveAssets();
            return noise;
        }
    }
}

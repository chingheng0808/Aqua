using System.IO;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Lighting;
using Aquarium.Plants;
using Aquarium.Tank;
using Aquarium.Viewing;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 階段 6 的驗收場景（AQ-77）：以 Build Aquascape Scene 的流程重建 AquariumShowcase.unity，
    /// 再加入觀賞攝影機（Cinemachine：正面觀賞、微距、跟拍）與後製（AQ-78）。內容與既有檔案只差 fileID 時保留原檔。
    /// 以及燈具日夜週期（AQ-81）。
    /// </summary>
    public static class BuildShowcaseScene
    {
        internal const string ScenePath = "Assets/_Project/Scenes/AquariumShowcase.unity";
        internal const string NoisePath = "Assets/_Project/Data/Camera/CameraNoise_Breathing.asset";
        internal const string ProfilePath = "Assets/_Project/Data/Rendering/Showcase_VolumeProfile.asset";
        internal const string DayCyclePath = "Assets/_Project/Data/Lighting/DayCycle_Default.asset";
        /// <summary>
        /// 觀賞場景的水體散射倍率（AQ-82）：水草缸作品的水清澈見底，原本的霧化讓上半部蒙上一層灰藍色，
        /// 在 Showcase 以日夜週期的散射覆寫減半（其他場景的 UnderwaterVolume 不變）。
        /// </summary>
        private const float WaterClarity = 0.5f;
        private const string RootName = "Showcase";
        private const int FishCount = 14;
        /// <summary>底層的鼠魚（AQ-97）：與燈科魚同一個 FishSchool，各自依物種參數導航。</summary>
        private const int CorydorasCount = 5;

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

            // 微距（AQ-79）：長焦、窄視角；位置由 FishShotController 追蹤目標魚，對準交給 RotationComposer。
            var tank = swim.WorldBounds;
            var frontGlassZ = tank.min.z;
            var macroPosition = new Vector3(tank.center.x, tank.center.y, frontGlassZ - 0.3f);
            var macro = CreateCamera("CM_Macro", cameras, macroPosition, Quaternion.LookRotation(tank.center - macroPosition), 16f, camera);
            var macroAim = macro.gameObject.AddComponent<CinemachineRotationComposer>();
            var composition = ScreenComposerSettings.Default;
            // 魚略偏左、略偏上（接近三分線），前方留出游動的空間；小死區避免魚擺尾時鏡頭跟著抖。
            composition.ScreenPosition = new Vector2(-0.08f, 0.04f);
            composition.DeadZone.Enabled = true;
            composition.DeadZone.Size = new Vector2(0.06f, 0.05f);
            macroAim.Composition = composition;
            macroAim.Damping = new Vector2(0.6f, 0.6f);
            macroAim.CenterOnActivate = true;
            // 跟拍（AQ-80）：中景 30°，位置由 FishShotController 沿玻璃跟著目標魚；
            // RotationComposer 把魚放在畫面中央附近，較大的死區與阻尼讓鏡頭有自然的延遲，並依魚的速度前導構圖。
            var followPosition = new Vector3(tank.center.x, tank.center.y, frontGlassZ - 0.4f);
            var follow = CreateCamera("CM_Follow", cameras, followPosition, Quaternion.LookRotation(tank.center - followPosition), 30f, camera);
            var followAim = follow.gameObject.AddComponent<CinemachineRotationComposer>();
            var followComposition = ScreenComposerSettings.Default;
            followComposition.ScreenPosition = Vector2.zero;
            followComposition.DeadZone.Enabled = true;
            followComposition.DeadZone.Size = new Vector2(0.14f, 0.1f);
            followAim.Composition = followComposition;
            followAim.Damping = new Vector2(1f, 1f);
            followAim.Lookahead = new LookaheadSettings { Enabled = true, Time = 0.35f, Smoothing = 8f };
            followAim.CenterOnActivate = true;

            var rig = root.AddComponent<AquariumCameraRig>();
            rig.Configure(brain, front, macro, follow,
                AssetDatabase.LoadAssetAtPath<UnityEngine.InputSystem.InputActionAsset>(BuildAquascapeAssets.InputActionsPath),
                Object.FindAnyObjectByType<AquascapeMode>());
            rig.SetMode(ViewMode.Front);
            var portrait = CreateCamera("CM_Portrait", cameras, camera.transform.position, camera.transform.rotation, 30f, camera);
            rig.ConfigurePortrait(portrait, swim);
            rig.SetMode(ViewMode.Front);

            var school = Object.FindAnyObjectByType<FishSchool>();
            var corydoras = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_Corydoras.asset");
            if (school != null && corydoras != null) BuildTestFish.AddSpecies(school, corydoras, CorydorasCount, 9701, "Corydoras");

            var grading = BuildPostProcessing(root.transform, camera);
            root.AddComponent<FishShotController>().Configure(rig, school, swim, grading,
                Object.FindAnyObjectByType<PlantField>(),
                AssetDatabase.LoadAssetAtPath<UnityEngine.InputSystem.InputActionAsset>(BuildAquascapeAssets.InputActionsPath));

            BuildDayCycle(root.transform, grading);
            BuildBackdrop(root.transform, swim);
            // 換缸體尺寸時觀賞攝影機的取景與背板跟著缸（AQ-160）。
            var dimensions = Object.FindAnyObjectByType<Aquarium.Tank.TankDimensions>();
            if (dimensions != null)
            {
                foreach (var cm in root.GetComponentsInChildren<CinemachineCamera>(true)) dimensions.AddFramed(cm.transform);
                var backdrop = root.transform.Find("Backdrop");
                if (backdrop != null) dimensions.AddPanel(backdrop);
            }

            Debug.Log("[Aquarium] Build Showcase Scene：觀賞攝影機（正面觀賞、微距、跟拍、作品構圖）已建立；按 1／2／3／4／C 切換，F 換目標魚。");
            return root;
        }

        private static void BuildBackdrop(Transform root, SwimBounds swim)
        {
            const string path = "Assets/_Project/Art/Materials/Showcase_Backdrop.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find("Aquarium/Backdrop"));
                AssetDatabase.CreateAsset(material, path);
            }
            var bounds = swim.WorldBounds;
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "Backdrop";
            go.transform.SetParent(root, false);
            // 內壁之外再留出玻璃厚度與三公分間隙。
            go.transform.position = new Vector3(bounds.center.x, bounds.center.y - 0.01f, bounds.max.z + 0.038f);
            go.transform.localScale = new Vector3(bounds.size.x + 0.016f, bounds.size.y + 0.09f, 1f);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            var panel = go.AddComponent<AquariumBackdrop>();
            root.GetComponentInChildren<AquariumDayCycle>().ConfigureBackdrop(panel);
        }

        /// <summary>
        /// 燈具日夜週期（AQ-81）：驅動兩盞水族燈（KeyLight_L／R）、燈具外殼的 emissive、環境光與白平衡。
        /// 場景存成白天 10:00 的狀態，Play 後才推進時間。
        /// </summary>
        private static void BuildDayCycle(Transform root, ShowcaseGrading grading)
        {
            var lamps = new System.Collections.Generic.List<Light>();
            foreach (var name in new[] { "Lighting/KeyLight_L", "Lighting/KeyLight_R" })
            {
                var lamp = GameObject.Find(name);
                if (lamp != null && lamp.TryGetComponent<Light>(out var light)) lamps.Add(light);
            }
            var fixture = GameObject.Find("Lighting/Fixture");
            if (lamps.Count == 0 || fixture == null)
            {
                Debug.LogError("[Aquarium] Build Showcase Scene：找不到水族燈（Lighting/KeyLight_L、KeyLight_R）或燈具外殼（Lighting/Fixture）。");
                return;
            }
            var renderer = fixture.GetComponent<Renderer>();
            var emission = renderer.sharedMaterial != null && renderer.sharedMaterial.HasProperty("_EmissionColor")
                ? renderer.sharedMaterial.GetColor("_EmissionColor")
                : new Color(1.35f, 1.44f, 1.5f);
            // 水體散射色的基準：場景 Global Volume 上的 UnderwaterVolume（全亮時的值）。
            var scatter = new Color(0.03f, 0.042f, 0.03f);
            foreach (var volume in Object.FindObjectsByType<Volume>())
                if (volume.sharedProfile != null && volume.sharedProfile.TryGet<Aquarium.Water.UnderwaterVolume>(out var water) && water.scatterColor.overrideState)
                    scatter = water.scatterColor.value;
            var go = new GameObject("DayCycle");
            go.transform.SetParent(root, false);
            var cycleVolume = go.AddComponent<Volume>();
            cycleVolume.isGlobal = true;
            cycleVolume.priority = 12f;
            var cycle = go.AddComponent<AquariumDayCycle>();
            cycle.Configure(SaveDayCycle(), lamps.ToArray(), lamps[0].intensity, renderer, emission, grading,
                AssetDatabase.LoadAssetAtPath<UnityEngine.InputSystem.InputActionAsset>(BuildAquascapeAssets.InputActionsPath),
                BuildAquascapeAssets.SavePanelSettings(), scatter * WaterClarity);
            // 房間的牆與地板以 emissive 模擬室內照明，跟著燈具一起變暗。
            var roomRenderers = new System.Collections.Generic.List<Renderer>();
            var roomEmission = new System.Collections.Generic.List<Color>();
            var roomRoot = GameObject.Find("Room");
            if (roomRoot != null)
                foreach (var r in roomRoot.GetComponentsInChildren<Renderer>())
                    if (r.sharedMaterial != null && r.sharedMaterial.IsKeywordEnabled("_EMISSION"))
                    {
                        roomRenderers.Add(r);
                        roomEmission.Add(r.sharedMaterial.GetColor("_EmissionColor"));
                    }
            cycle.ConfigureRoom(roomRenderers.ToArray(), roomEmission.ToArray());
            cycle.Hour = 10f;
            cycle.Apply();
        }

        /// <summary>
        /// 預設的日夜週期（覆寫既有資產並保留 GUID）：
        /// 05:30 前月光（藍色低亮度）→ 06:30 日出（3200 K 暖色、三成亮）→ 08:00 全亮 → 17:00 → 18:30 日落（3000 K、三成亮）→ 19:30 月光。
        /// 白平衡校正白天 0.8～0.85（接近中性），日出日落 0.45（保留暖色），夜間 0.15（保留藍色）。
        /// </summary>
        private static DayCycleProfile SaveDayCycle()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DayCyclePath));
            var profile = AssetDatabase.LoadAssetAtPath<DayCycleProfile>(DayCyclePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<DayCycleProfile>();
                AssetDatabase.CreateAsset(profile, DayCyclePath);
            }
            var moon = new Color(0.3f, 0.5f, 1f);
            profile.SetKeys(new[]
            {
                new DayCycleKey(0f, 0.07f, 12000f, moon, 0.15f),
                new DayCycleKey(5.5f, 0.07f, 12000f, moon, 0.15f),
                new DayCycleKey(6.5f, 0.3f, 3200f, Color.white, 0.45f),
                new DayCycleKey(8f, 1f, 6000f, Color.white, 0.8f),
                new DayCycleKey(12f, 1f, 7000f, Color.white, 0.85f),
                new DayCycleKey(17f, 1f, 6500f, Color.white, 0.85f),
                new DayCycleKey(18.5f, 0.3f, 3000f, Color.white, 0.45f),
                new DayCycleKey(19.5f, 0.07f, 12000f, moon, 0.15f),
            }, new Color(0.04f, 0.045f, 0.055f), new Color(0.006f, 0.008f, 0.014f));
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }

        /// <summary>
        /// 後製（AQ-78）：主攝影機開啟 Post Processing；兩個全域 Volume ——
        /// 「Showcase Volume」是固定的後製資產，「Showcase Grading」由 ShowcaseGrading 在執行期建立白平衡與景深（不存檔）。
        /// </summary>
        private static ShowcaseGrading BuildPostProcessing(Transform root, Camera camera)
        {
            var cameraData = camera.GetUniversalAdditionalCameraData();
            cameraData.renderPostProcessing = true;

            var volumes = new GameObject("PostProcessing").transform;
            volumes.SetParent(root, false);
            var fixedVolume = new GameObject("Showcase Volume").AddComponent<Volume>();
            fixedVolume.transform.SetParent(volumes, false);
            fixedVolume.isGlobal = true;
            fixedVolume.priority = 10f;
            fixedVolume.sharedProfile = SaveProfile();
            var grading = new GameObject("Showcase Grading").AddComponent<Volume>();
            grading.transform.SetParent(volumes, false);
            grading.isGlobal = true;
            grading.priority = 11f;
            return grading.gameObject.AddComponent<ShowcaseGrading>();
        }

        /// <summary>
        /// 固定的後製參數，覆寫既有資產並保留 GUID：
        /// ACES Tonemapping（高光柔和地收進白色，燈具與水面反光不會硬切；中間調較暗，以曝光補償 +0.15 EV）、
        /// 清晰畫面預設關閉 Bloom、底片顆粒與鏡頭色差，保留調色與暗角。
        /// </summary>
        private static VolumeProfile SaveProfile()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ProfilePath));
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, ProfilePath);
            }
            T Get<T>() where T : VolumeComponent
            {
                if (profile.TryGet<T>(out var component)) return component;
                component = profile.Add<T>(true);
                component.name = typeof(T).Name;
                AssetDatabase.AddObjectToAsset(component, profile);
                return component;
            }

            var tonemapping = Get<Tonemapping>();
            tonemapping.mode.Override(TonemappingMode.ACES);

            var adjustments = Get<ColorAdjustments>();
            // HDR 調色（AQ-88）後重新檢視：+0.35 EV 會把靠近燈的水草葉尖與魚推過 ACES 的肩部，
            // 缸內上半部約 3.3% 的像素變成乳白；+0.15 EV 降到約 1.4%，燈具仍然溢光（Bloom 門檻 0.9 不變）。
            adjustments.postExposure.Override(0.15f);
            adjustments.contrast.Override(8f);
            adjustments.saturation.Override(6f);

            var bloom = Get<Bloom>();
            bloom.threshold.Override(0.9f);
            bloom.intensity.Override(0f);
            bloom.active = false;
            bloom.scatter.Override(0.7f);

            var grain = Get<FilmGrain>();
            grain.type.Override(FilmGrainLookup.Thin1);
            grain.intensity.Override(0f);
            grain.active = false;
            grain.response.Override(0.8f);

            var vignette = Get<Vignette>();
            vignette.intensity.Override(0.2f);
            vignette.smoothness.Override(0.45f);

            // 清晰優先：預設不加入鏡頭色差，避免高反差邊緣分離。
            var aberration = Get<ChromaticAberration>();
            aberration.intensity.Override(0f);
            aberration.active = false;

            foreach (var component in profile.components) EditorUtility.SetDirty(component);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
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

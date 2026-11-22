using System;
using System.Collections.Generic;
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
    /// <summary>珍珠馬甲與霓虹燈的標準部位模型匯入、近觀與遊戲驗收入口。</summary>
    public static class ImportPearlNeon
    {
        private const string Data = "Assets/_Project/Data/";
        private const string Art = "Assets/_Project/Art/";
        public const string PreviewPath = "Assets/_Project/Scenes/PearlNeonAquariumPreview.unity";
        public const string StudioPath = "Assets/_Project/Scenes/PearlNeonModelPreview.unity";
        private static readonly string[] Names = { "PearlGourami", "NeonTetra" };
        private struct RuntimeSample { public Vector3 position; public float phase; }
        private static readonly Dictionary<FishMotor, RuntimeSample> RuntimeSamples = new Dictionary<FishMotor, RuntimeSample>();
        private static float runtimeStart;
        private static FishProfile Profile(string name) => AssetDatabase.LoadAssetAtPath<FishProfile>(Data + "FishProfile_" + name + ".asset");
        private static void Guard()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("請先離開 Play Mode。");
            var game = SceneManager.GetSceneByPath(BuildGameScene.ScenePath);
            if (game.IsValid() && game.isLoaded && game.isDirty) throw new InvalidOperationException("請先儲存正式遊戲場景，再匯入模型。");
        }
        private static T Asset<T>(string path, Func<T> create) where T : UnityEngine.Object
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (a == null) { a = create(); AssetDatabase.CreateAsset(a, path); }
            return a;
        }
        private static void F(SerializedObject s, string name, float value) => s.FindProperty(name).floatValue = value;

        [MenuItem("Aquarium/Setup/Import Pearl Gourami and Neon Tetra")]
        public static void Run()
        {
            Guard();
            foreach (var name in Names) Import(name);
            EnsureShopProduct(); AssetDatabase.SaveAssets(); Validate(); ApplyToGameScene();
        }
        [MenuItem("Aquarium/Setup/Apply Pearl and Neon Models to Game Scene")]
        public static void ApplyToGameScene()
        {
            Guard(); var game = SceneManager.GetSceneByPath(BuildGameScene.ScenePath);
            var opened = !game.IsValid() || !game.isLoaded;
            if (opened) game = EditorSceneManager.OpenScene(BuildGameScene.ScenePath,OpenSceneMode.Additive);
            int changed = 0;
            try
            {
                foreach (var root in game.GetRootGameObjects())
                    foreach (var motor in root.GetComponentsInChildren<FishMotor>(true))
                        foreach (var name in Names)
                        {
                            var p = Profile(name); if (p == null || motor.Profile != p) continue;
                            var filter = motor.GetComponent<MeshFilter>(); var renderer = motor.GetComponent<MeshRenderer>();
                            if (filter == null || renderer == null) throw new InvalidOperationException("遊戲魚缺少 MeshFilter／Renderer。");
                            if (filter.sharedMesh == p.Mesh && renderer.sharedMaterial == p.Material) continue;
                            filter.sharedMesh = p.Mesh; renderer.sharedMaterial = p.Material; changed++;
                        }
                if (changed > 0)
                {
                    EditorSceneManager.MarkSceneDirty(game);
                    if (!EditorSceneManager.SaveScene(game)) throw new InvalidOperationException("無法儲存正式遊戲模型參照。");
                }
            }
            finally { if (opened) EditorSceneManager.CloseScene(game,true); }
            Debug.Log($"[PearlNeon] 正式遊戲場景更新 {changed} 隻魚的網格與材質參照。");
        }
        // Build Fish Species 重建作者值後，重新套用已匯入的外觀與共同動畫。
        internal static void RestoreAvailable()
        {
            foreach (var name in Names)
                if (AssetDatabase.LoadAssetAtPath<TextAsset>(Art + "Models/Fish/" + name + "/" + name + ".motion.json") != null) Import(name);
        }
        private static void Import(string name)
        {
            var pearl = name == "PearlGourami";
            var folder = Art + "Models/Fish/" + name + "/";
            var motion = AssetDatabase.LoadAssetAtPath<TextAsset>(folder + name + ".motion.json");
            FishMotionImporter.Read(motion);
            var texPath = folder + name + "_Albedo.png";
            var ti = AssetImporter.GetAtPath(texPath) as TextureImporter;
            if (ti == null) throw new InvalidOperationException("缺少模型貼圖：" + texPath);
            ti.sRGBTexture = true; ti.alphaSource = TextureImporterAlphaSource.FromInput; ti.alphaIsTransparency = true;
            ti.mipmapEnabled = true; ti.maxTextureSize = 2048; ti.wrapMode = TextureWrapMode.Clamp;
            ti.textureCompression = TextureImporterCompression.Uncompressed; ti.SaveAndReimport();
            var mi = AssetImporter.GetAtPath(folder + name + ".fbx") as ModelImporter;
            if (mi != null) { mi.materialImportMode = ModelImporterMaterialImportMode.None; mi.importCameras = false; mi.importLights = false; mi.animationType = ModelImporterAnimationType.None; mi.SaveAndReimport(); }
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            var mesh = Asset(Art + "Meshes/Fish_" + name + "Detailed.asset", () => new Mesh { name = name + "Detailed" });
            var mat = Asset(Art + "Materials/Fish_" + name + "Detailed.mat", () => new Material(Shader.Find("Aquarium/Fish Swim")) { name = name + "Detailed" });
            mat.enableInstancing = true; mat.SetTexture("_BaseMap", tex); mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_BaseAlphaCutoff", .06f); mat.SetFloat("_TailStart", .78f);
            var appearance = Asset(Data + "FishAppearance_" + name + "Detailed.asset", () => ScriptableObject.CreateInstance<FishAppearance>());
            var look = new SerializedObject(appearance);
            look.FindProperty("baseMap").objectReferenceValue = tex; look.FindProperty("tint").colorValue = Color.white;
            F(look, "smoothness", .46f); F(look, "metallic", .08f); F(look, "scaleNormalStrength", 0);
            F(look, "iridescenceStrength", 0); F(look, "eyeRadius", 0); F(look, "spotStrength", 0);
            F(look, "finOpacity", pearl ? .5f : .28f); F(look, "finTransmissionStrength", .35f);
            look.FindProperty("finTransmission").colorValue = Color.white; look.FindProperty("patterns").arraySize = 0;
            look.ApplyModifiedPropertiesWithoutUndo(); appearance.ApplyTo(mat);
            var profile = Profile(name);
            var fresh = profile == null;
            if (fresh)
            {
                profile = ScriptableObject.CreateInstance<FishProfile>();
                var template = Profile("NeonTetra"); if (template != null) EditorUtility.CopySerialized(template, profile);
                AssetDatabase.CreateAsset(profile, Data + "FishProfile_" + name + ".asset");
            }
            var animation = Asset(Data + "FishAnimation_" + name + ".asset", () =>
            {
                var a = UnityEngine.Object.Instantiate(SharedFishAnimationAssets.Standard()); a.name = "FishAnimation_" + name;
                if (pearl)
                {
                    a.tailFrequency = new Vector3(.25f, 1.6f, 3.5f); a.bodyAmplitude = new Vector3(.08f, .5f, .95f);
                    a.flagFlutter = .018f; a.fineFlutter = .022f; a.medianFold = new Vector2(.07f, .02f);
                    a.finTrail = 1.2f;
                    a.pectoralFrequency = new Vector2(1.1f, 2f);
                }
                return a;
            });
            var s = new SerializedObject(profile); s.FindProperty("appearance").objectReferenceValue = appearance;
            F(s, "bodyLength", pearl ? .12f : .035f); F(s, "waveAmplitude", pearl ? .009f : .0035f);
            F(s, "maxTurnBend", pearl ? .006f : .0028f); s.FindProperty("meshLod").objectReferenceValue = null;
            if (pearl && fresh)
            {
                F(s, "minSpeed", .012f); F(s, "cruiseSpeed", .055f); F(s, "burstSpeed", .16f); F(s, "burstAcceleration", .35f);
                F(s, "maxTurnRate", 65); F(s, "schoolingTightness", .15f); F(s, "alignmentWeight", .25f);
                F(s, "turnRampSeconds", .24f); F(s, "turnBendGain", .000058f);
                F(s, "bodyHalfHeight", .26f); F(s, "tailReach", .58f); F(s, "maxPitch", 10f);
                F(s, "preferredDepthMin", .45f); F(s, "preferredDepthMax", .88f); F(s, "minTankLiters", 100);
                s.FindProperty("minGroupSize").intValue = 1;
                s.FindProperty("activityZone").enumValueIndex = (int)FishZone.Top;
                s.FindProperty("temperament").intValue = (int)(FishTemperament.Peaceful | FishTemperament.LongFinned);
            }
            Recognition.RecognitionAuthoring.Write(s, pearl ? "fish.pearl_gourami" : "fish.neon_tetra", pearl ? "fish.gourami" : "fish.tetra.small",
                pearl ? "Trichopodus leerii: pearl-spotted silver olive deep body, black lateral line, orange throat and two long filamentous pelvic feelers." : "Paracheirodon innesi: electric blue stripe, red posterior half only, silver anterior belly, transparent forked tail.", Aquarium.Recognition.RecognitionLayer.Mid);
            s.ApplyModifiedPropertiesWithoutUndo();
            var binding = Asset(Data + "FishMotion_" + name + ".asset", () => ScriptableObject.CreateInstance<FishMotionBinding>());
            binding.motionData = motion; binding.targetMesh = mesh; binding.targetMaterial = mat;
            binding.fishProfile = profile; binding.animationProfile = animation;
            EditorUtility.SetDirty(binding); EditorUtility.SetDirty(appearance); EditorUtility.SetDirty(mat);
            FishMotionImporter.Import(binding);
        }
        internal static void EnsureShopProduct()
        {
            var fish = Profile("PearlGourami"); if (fish == null) return;
            var neonProduct = AssetDatabase.LoadAssetAtPath<ProductDefinition>(Data + "Shop/Product_NeonTetra.asset");
            if (neonProduct != null)
            {
                var ns = new SerializedObject(neonProduct); ns.FindProperty("displayName").stringValue = "霓虹燈";
                ns.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(neonProduct);
            }
            var p = Asset(Data + "Shop/Product_PearlGourami.asset", () => ScriptableObject.CreateInstance<ProductDefinition>());
            var s = new SerializedObject(p); s.FindProperty("id").stringValue = "fish.pearl_gourami";
            s.FindProperty("displayName").stringValue = "珍珠馬甲"; s.FindProperty("description").stringValue = "珍珠斑點、黑色側線與長絲狀腹鰭的溫和中上層魚。";
            s.FindProperty("category").enumValueIndex = (int)ProductCategory.Livestock;
            s.FindProperty("price").intValue = 180; s.FindProperty("maxOwned").intValue = 6; s.FindProperty("fish").objectReferenceValue = fish;
            s.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(p);
            var catalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
            if (catalog == null) return;
            var cs = new SerializedObject(catalog); var list = cs.FindProperty("products");
            for (var i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == p) return;
            list.InsertArrayElementAtIndex(list.arraySize); list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = p;
            cs.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(catalog);
        }
        [MenuItem("Aquarium/Setup/Build Pearl and Neon Aquarium Preview")]
        public static void BuildAquarium()
        {
            Guard(); if (SceneManager.GetActiveScene().isDirty) throw new InvalidOperationException("請先儲存目前場景。");
            Run();
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(PreviewPath) == null && !AssetDatabase.CopyAsset(BuildGameScene.ScenePath, PreviewPath)) throw new InvalidOperationException("無法複製遊戲場景。");
            var scene = EditorSceneManager.OpenScene(PreviewPath, OpenSceneMode.Single);
            foreach (var save in UnityEngine.Object.FindObjectsByType<GameSave>(FindObjectsInactive.Include)) save.enabled = false;
            foreach (var motor in UnityEngine.Object.FindObjectsByType<FishMotor>(FindObjectsInactive.Include)) UnityEngine.Object.DestroyImmediate(motor.gameObject);
            var school = UnityEngine.Object.FindAnyObjectByType<FishSchool>(); if (school == null) throw new InvalidOperationException("找不到魚群導航。");
            BuildTestFish.AddSpecies(school, Profile("PearlGourami"), 2, 181, "PearlGourami");
            BuildTestFish.AddSpecies(school, Profile("NeonTetra"), 12, 182, "NeonTetra");
            // 大魚從前景上層的開闊區出發，避免出生在過濾器與密植區之間。
            var world = school.SwimBounds.WorldBounds;
            foreach (var motor in UnityEngine.Object.FindObjectsByType<FishMotor>())
                if (motor.Profile == Profile("PearlGourami"))
                {
                    var side = motor.name.EndsWith("01") ? -1f : 1f;
                    motor.transform.position = world.center + Vector3.Scale(world.size, new Vector3(side*.16f,.23f,-.15f));
                    motor.transform.rotation = Quaternion.Euler(0,side*90,0);
                }
            EditorSceneManager.SaveScene(scene);
        }
        [MenuItem("Aquarium/Setup/Build Pearl and Neon Model Preview")]
        public static void BuildStudio()
        {
            Guard(); if (SceneManager.GetActiveScene().isDirty) throw new InvalidOperationException("請先儲存目前場景。");
            Run(); var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camera = new GameObject("Main Camera", typeof(Camera)).GetComponent<Camera>(); camera.tag = "MainCamera";
            camera.transform.SetPositionAndRotation(new Vector3(.32f,.01f,.04f),Quaternion.LookRotation(new Vector3(-1,0,-.12f)));
            camera.orthographic = true; camera.orthographicSize = .078f; camera.nearClipPlane = .001f; camera.farClipPlane = 2;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.025f,.045f,.06f);
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            var light = new GameObject("Key",typeof(Light)).GetComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.5f; light.transform.rotation = Quaternion.Euler(35,-65,0);
            RenderSettings.ambientMode = AmbientMode.Flat; RenderSettings.ambientLight = new Color(.45f,.48f,.5f);
            AddDemo("PearlGourami", new Vector3(0,.025f,.035f)); AddDemo("NeonTetra",new Vector3(0,-.035f,0));
            EditorSceneManager.SaveScene(scene,StudioPath);
        }
        private static void AddDemo(string name, Vector3 position)
        {
            var p = Profile(name); var go = new GameObject(name); go.transform.position = position;
            go.AddComponent<MeshFilter>().sharedMesh = p.Mesh; go.AddComponent<MeshRenderer>().sharedMaterial = p.Material;
            var demo = go.AddComponent<FishAnimationDemonstration>(); demo.profile = p; demo.Step(3, 1f/30);
        }
        [MenuItem("Aquarium/Capture Pearl and Neon Models")]
        public static void CaptureModels()
        {
            if (SceneManager.GetActiveScene().path != StudioPath) throw new InvalidOperationException("請先開啟 PearlNeonModelPreview。");
            var camera = Camera.main; var position = camera.transform.position; var rotation = camera.transform.rotation; var size = camera.orthographicSize;
            const string folder = "Screenshots/PearlNeon/"; System.IO.Directory.CreateDirectory(folder);
            try
            {
                foreach (var demo in UnityEngine.Object.FindObjectsByType<FishAnimationDemonstration>())
                {
                    demo.Step(3, 1f/30); var center = demo.transform.position; var length = demo.profile.BodyLength;
                    camera.orthographicSize = length * .39f;
                    foreach (var angled in new[] { false, true })
                    {
                        var offset = new Vector3(length*2.5f, angled ? length*.35f : 0, angled ? length*.9f : 0);
                        camera.transform.SetPositionAndRotation(center+offset,Quaternion.LookRotation(-offset));
                        Aquarium.Editor.CaptureScreenshot.Capture(); System.IO.File.Copy("Screenshots/latest.png",folder+demo.gameObject.name+(angled?"_angled.png":"_side.png"),true);
                    }
                }
            }
            finally { camera.transform.SetPositionAndRotation(position,rotation); camera.orthographicSize = size; }
        }
        [MenuItem("Aquarium/Capture Pearl and Neon Animation")]
        public static void CaptureAnimation()
        {
            if (SceneManager.GetActiveScene().path != StudioPath || EditorApplication.isPlaying) throw new InvalidOperationException("請在編輯模式開啟 PearlNeonModelPreview。");
            const string folder = "Screenshots/PearlNeon/AnimationFrames/"; System.IO.Directory.CreateDirectory(folder);
            var demos = UnityEngine.Object.FindObjectsByType<FishAnimationDemonstration>();
            foreach (var demo in demos) demo.State = default;
            try
            {
                for (var frame = 0; frame < 168; frame++)
                {
                    foreach (var demo in demos) demo.Step(frame / 12f, 1f / 12f);
                    Aquarium.Editor.CaptureScreenshot.Capture();
                    System.IO.File.Copy("Screenshots/latest.png",folder+$"frame_{frame:D3}.png",true);
                }
            }
            finally { foreach (var demo in demos) { demo.State = default; demo.Step(3,1f/30); } }
        }
        [MenuItem("Aquarium/Validation/Begin Pearl and Neon Runtime Check")]
        public static void BeginRuntimeCheck()
        {
            if (!EditorApplication.isPlaying || SceneManager.GetActiveScene().path != PreviewPath) throw new InvalidOperationException("請在珍珠馬甲／霓虹燈魚缸預覽中按 Play。");
            RuntimeSamples.Clear(); runtimeStart = Time.time;
            foreach (var m in UnityEngine.Object.FindObjectsByType<FishMotor>())
            {
                var block = new MaterialPropertyBlock(); m.GetComponent<Renderer>().GetPropertyBlock(block);
                RuntimeSamples[m] = new RuntimeSample { position = m.transform.position, phase = block.GetFloat("_Phase") };
            }
        }
        [MenuItem("Aquarium/Validation/Finish Pearl and Neon Runtime Check")]
        public static void FinishRuntimeCheck()
        {
            if (!EditorApplication.isPlaying || Time.time - runtimeStart < 2 || RuntimeSamples.Count != 14) throw new InvalidOperationException("請先開始量測並讓遊戲運行至少兩秒。");
            var sb = new System.Text.StringBuilder(); int moved = 0, animated = 0;
            foreach (var m in UnityEngine.Object.FindObjectsByType<FishMotor>())
            {
                RuntimeSample sample; if (!RuntimeSamples.TryGetValue(m,out sample)) throw new InvalidOperationException("量測期間魚群被替換。");
                var block = new MaterialPropertyBlock(); m.GetComponent<Renderer>().GetPropertyBlock(block);
                var distance = Vector3.Distance(sample.position,m.transform.position); var phase = block.GetFloat("_Phase");
                if (!float.IsFinite(distance+phase)) throw new InvalidOperationException("游泳產生非有限值。");
                if (distance>.001f) moved++; if (Mathf.Abs(phase-sample.phase)>.001f) animated++;
                sb.AppendLine($"{m.name}: distance={distance:F5} m, phase={phase:F4}, enabled={m.enabled}");
            }
            foreach (var save in UnityEngine.Object.FindObjectsByType<GameSave>(FindObjectsInactive.Include)) if (save.enabled) throw new InvalidOperationException("預覽存檔保護未關閉。");
            sb.AppendLine($"elapsed={Time.time-runtimeStart:F2}s; moved={moved}/14; animated={animated}/14; cap={Application.targetFrameRate}");
            System.IO.Directory.CreateDirectory("Screenshots/PearlNeon"); System.IO.File.WriteAllText("Screenshots/PearlNeon/runtime_validation.txt",sb.ToString());
            if (moved!=14 || animated!=14) throw new InvalidOperationException("部分魚未移動或動畫未更新，請查看 runtime_validation.txt。");
            Debug.Log("[PearlNeon Runtime PASS] "+sb);
        }
        [MenuItem("Aquarium/Validation/Validate Pearl and Neon Models")]
        public static void Validate()
        {
            foreach (var name in Names)
            {
                var p = Profile(name); var length = name == "PearlGourami" ? .12f : .035f;
                if (p == null || p.Mesh == null || p.Appearance == null || p.Animation == null || p.Material == null) throw new InvalidOperationException(name + " 缺少資產。");
                if (Mathf.Abs(p.Mesh.bounds.size.z - length) > .0001f || p.Mesh.bounds.size.x < length*.08f) throw new InvalidOperationException(name + " 尺寸或厚度錯誤。");
                var binding = AssetDatabase.LoadAssetAtPath<FishMotionBinding>(Data + "FishMotion_" + name + ".asset"); var d = FishMotionImporter.Read(binding.motionData);
                var parts = new HashSet<int>(); foreach(var r in d.rig) parts.Add(Mathf.RoundToInt(r.x));
                for (var i=0;i<=6;i++) if (!parts.Contains(i)) throw new InvalidOperationException(name + " 缺少部位 " + i);
                if (p.Material.shader.name != "Aquarium/Fish Swim" || !p.Material.enableInstancing || p.Material.GetFloat("_FishKitDeform") != 1 || p.Appearance.BaseMap == null) throw new InvalidOperationException(name + " 共同 Shader 設定錯誤。");
                var modes = new HashSet<FishAnimationMode>(); var state = new FishAnimationState();
                for (var f=0;f<840;f++)
                {
                    var t=f/60f; var input=new FishAnimationInput { BodyLength=p.BodyLength,CruiseSpeed=p.CruiseSpeed,BurstSpeed=p.BurstSpeed,Health=1,
                        Speed=t<2?0:t<5?p.CruiseSpeed:t<6?Mathf.Lerp(p.CruiseSpeed,0,(t-5)/.6f):t<8?0:t<12?p.CruiseSpeed:p.BurstSpeed,
                        TurnRateDegrees=t>=8&&t<12?75:0,Bursting=t>=12 };
                    var pose=FishAnimation.Tick(ref state,input,p.Animation,1f/60,17); modes.Add(pose.Mode);
                    if (!float.IsFinite(pose.Phase+pose.Amplitude+pose.FinPose.x+pose.Motion.w)) throw new InvalidOperationException(name+" 動作無效。");
                }
                if (modes.Count!=5) throw new InvalidOperationException(name+" 未涵蓋五種動作。");
                Debug.Log($"[PearlNeon PASS] {name}: {length*100:F1} cm，{p.Mesh.vertexCount} 頂點，{p.Mesh.triangles.Length/3} 三角形，7 部位、5 動作。");
            }
        }
    }
}

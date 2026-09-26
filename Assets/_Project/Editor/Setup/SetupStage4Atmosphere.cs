using Aquarium.Water;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 階段 4 氛圍：流場、過濾出水口、打氣石、氣泡、懸浮微粒（AQ-35～37），不改光束。
    ///
    /// 每次執行都刪除既有 Stage4_Atmosphere 並重建、材質重套參數，重跑結果一致（AQ-43）；
    /// 調好的數值請寫回這裡。<see cref="BuildScene"/> 以 Build Test Scene 的流程從零產生
    /// AquariumAtmosphere.unity，再加入氛圍與 AQ-39 光柱。
    /// </summary>
    public static class SetupStage4Atmosphere
    {
        private const string RootName = "Stage4_Atmosphere";
        private const string MaterialFolder = "Assets/_Project/Art/Materials/";
        internal const string AtmosphereScenePath = "Assets/_Project/Scenes/AquariumAtmosphere.unity";

        [MenuItem("Aquarium/Setup/Build Atmosphere Scene")]
        public static void BuildScene()
        {
            BuildTestScene.Run(3, null, scenePath: AtmosphereScenePath, afterBuild: scene =>
            {
                if (Build(scene) != null) SetupLightShafts.Build(scene);
            });
        }

        [MenuItem("Aquarium/Setup/Setup Stage 4 Atmosphere")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再設定氛圍。");
                return;
            }
            var scene = SceneManager.GetActiveScene();
            var root = Build(scene);
            if (root == null) return;
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = root;
            Debug.Log("[Aquarium] 已重建 20×12×12 水流網格、過濾出水口、打氣石、氣泡及 160 顆受光微粒。請儲存場景後 Play；未更動光束設定。");
        }

        /// <summary>在場景中重建氛圍；找不到 WaterBody 或 shader 時回傳 null。</summary>
        internal static GameObject Build(Scene scene)
        {
            WaterBody water = null;
            foreach (var candidate in Object.FindObjectsByType<WaterBody>())
                if (candidate.gameObject.scene == scene) { water = candidate; break; }
            if (water == null)
            {
                Debug.LogError("[Aquarium] 目前場景沒有 WaterBody，請先建立魚缸。");
                return null;
            }
            var shader = Shader.Find("Aquarium/Water Particles");
            var equipmentShader = Shader.Find("Aquarium/UnderwaterLit");
            if (shader == null || equipmentShader == null)
            {
                Debug.LogError("[Aquarium] 找不到 Water Particles／UnderwaterLit shader，請等待匯入完成。");
                return null;
            }
            var bubbles = SaveParticleMaterial("Atmosphere_Bubbles", shader, true);
            var particles = SaveParticleMaterial("Atmosphere_Particles", shader, false);
            var hardware = SaveMaterial("Atmosphere_Equipment", equipmentShader);
            hardware.SetColor("_BaseColor", new Color(0.07f, 0.09f, 0.085f));
            EditorUtility.SetDirty(hardware);
            AssetDatabase.SaveAssets();

            foreach (var existing in scene.GetRootGameObjects())
                if (existing.name == RootName) Undo.DestroyObjectImmediate(existing);
            var root = new GameObject(RootName);
            SceneManager.MoveGameObjectToScene(root, scene);
            Undo.RegisterCreatedObjectUndo(root, "設定第四階段氛圍");
            var field = root.AddComponent<WaterFlowField>();
            var bounds = water.WorldBounds;
            var outletObject = Child(root, "FilterOutlet");
            outletObject.transform.position = bounds.center + Vector3.Scale(bounds.extents, new Vector3(-0.82f, 0.72f, 0.45f));
            outletObject.transform.rotation = Quaternion.LookRotation(new Vector3(1f, -0.18f, -0.1f));
            var outlet = outletObject.AddComponent<WaterFlowSource>();
            outlet.Configure(WaterFlowSourceKind.FilterOutlet, 0.16f, 0.055f, bounds.size.x * 0.95f);
            var stoneObject = Child(root, "AirStone");
            stoneObject.transform.position = bounds.center + Vector3.Scale(bounds.extents, new Vector3(0.64f, -0.92f, 0.32f));
            var stone = stoneObject.AddComponent<WaterFlowSource>();
            stone.Configure(WaterFlowSourceKind.AirStone, 0.075f, 0.04f, bounds.size.y * 1.1f);
            field.Configure(water, new[] { outlet, stone });
            var bubbleObject = Child(root, "Bubbles");
            bubbleObject.SetActive(false);
            bubbleObject.AddComponent<BubbleEmitter>().Configure(field, stone, bubbles);
            bubbleObject.SetActive(true);
            var particleObject = Child(root, "SuspendedParticles");
            particleObject.SetActive(false);
            particleObject.AddComponent<SuspendedParticles>().Configure(field, particles);
            particleObject.SetActive(true);
            AddHardware(stoneObject, new Vector3(0.025f, 0.008f, 0.018f), hardware);
            AddHardware(outletObject, new Vector3(0.025f, 0.025f, 0.035f), hardware);
            return root;
        }

        private static GameObject Child(GameObject parent, string name)
        {
            var child = new GameObject(name); child.transform.SetParent(parent.transform, false); return child;
        }

        /// <summary>建立或覆寫材質並重設 shader；參數由呼叫端每次重套。</summary>
        private static Material SaveMaterial(string name, Shader shader)
        {
            var path = MaterialFolder + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            return material;
        }

        private static Material SaveParticleMaterial(string name, Shader shader, bool bubble)
        {
            var material = SaveMaterial(name, shader);
            material.SetFloat("_Bubble", bubble ? 1f : 0f);
            if (bubble) material.EnableKeyword("_BUBBLE"); else material.DisableKeyword("_BUBBLE");
            material.SetFloat("_LightGain", 1f);
            material.SetFloat("_SoftDistance", 0.003f);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void AddHardware(GameObject parent, Vector3 scale, Material material)
        {
            var geometry = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            geometry.name = "EquipmentVisual";
            geometry.transform.SetParent(parent.transform, false);
            geometry.transform.localScale = scale;
            Object.DestroyImmediate(geometry.GetComponent<Collider>());
            geometry.GetComponent<MeshRenderer>().sharedMaterial = material;
        }
    }
}

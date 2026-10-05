using Aquarium.Tank;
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

        /// <summary>打氣石外觀（扁橢球）的半高。</summary>
        private const float StoneHalfHeight = 0.004f;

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
            // 底砂是坡地時，打氣石放在該處的底砂表面上，避免被埋住（AQ-53）。
            var substrate = SubstrateHeightfield.Find(stoneObject.transform.position);
            if (substrate != null)
            {
                var p = stoneObject.transform.position;
                p.y = substrate.SampleSurfaceY(p) + StoneHalfHeight;
                stoneObject.transform.position = p;
            }
            var stone = stoneObject.AddComponent<WaterFlowSource>();
            stone.Configure(WaterFlowSourceKind.AirStone, 0.075f, 0.04f, bounds.size.y * 1.1f);
            field.Configure(water, new[] { outlet, stone });
            // 換缸體尺寸時出水口與打氣石依比例移動（AQ-160）。
            var dimensions = Object.FindAnyObjectByType<TankDimensions>();
            if (dimensions != null)
            {
                dimensions.AddAnchored(outletObject.transform);
                dimensions.AddAnchored(stoneObject.transform);
            }
            var bubbleObject = Child(root, "Bubbles");
            bubbleObject.SetActive(false);
            bubbleObject.AddComponent<BubbleEmitter>().Configure(field, stone, bubbles);
            bubbleObject.SetActive(true);
            var particleObject = Child(root, "SuspendedParticles");
            particleObject.SetActive(false);
            particleObject.AddComponent<SuspendedParticles>().Configure(field, particles);
            particleObject.SetActive(true);
            // 翻土揚起的細砂（AQ-98）：與懸浮微粒共用材質，由底棲魚翻土時發射。
            var puffObject = Child(root, "SandPuffs");
            puffObject.SetActive(false);
            puffObject.AddComponent<SandPuffs>().Configure(particles);
            puffObject.SetActive(true);
            AddHardware(stoneObject, new Vector3(0.025f, StoneHalfHeight * 2f, 0.018f), hardware);
            BuildOutletHardware(scene, outletObject.transform, bounds, hardware);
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

        /// <summary>
        /// 掛背式過濾器的出水管（AQ-46）：缸後方的過濾器本體 → 越過後缸緣的水平管 → 垂直入水 →
        /// 彎頭接出水嘴。出水嘴末端就是流場來源位置，方向沿來源的 +Z，不改動流場。
        /// 缸緣高度與後玻璃位置取自 Tank 物件的外框；找不到時以水面上方 3 公分估計。
        /// </summary>
        private static void BuildOutletHardware(Scene scene, Transform outlet, Bounds water, Material material)
        {
            const float PipeDiameter = 0.016f;
            var tank = new Bounds(water.center, water.size + new Vector3(0.016f, 0.06f, 0.016f));
            foreach (var go in scene.GetRootGameObjects())
            {
                if (go.name != "Tank") continue;
                var renderers = go.GetComponentsInChildren<Renderer>();
                if (renderers.Length == 0) break;
                tank = renderers[0].bounds;
                foreach (var r in renderers) tank.Encapsulate(r.bounds);
                break;
            }
            var hardware = new GameObject("OutletHardware").transform;
            hardware.SetParent(outlet, false);

            var tip = outlet.position;
            var forward = outlet.forward;
            var elbow = tip - forward * 0.035f;
            var top = new Vector3(elbow.x, tank.max.y + 0.025f, elbow.z);
            var back = new Vector3(top.x, top.y, tank.max.z + 0.035f);
            Pipe(hardware, "Nozzle", elbow, tip, PipeDiameter, material);
            Pipe(hardware, "NozzleLip", tip - forward * 0.006f, tip, PipeDiameter * 1.35f, material);
            Pipe(hardware, "Riser", elbow, top, PipeDiameter, material);
            Pipe(hardware, "OverRim", top, back, PipeDiameter, material);
            Joint(hardware, "ElbowLow", elbow, PipeDiameter * 1.15f, material);
            Joint(hardware, "ElbowHigh", top, PipeDiameter * 1.15f, material);

            // 過濾器本體掛在後玻璃外側，頂部略高於出水管。
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "FilterBody";
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(hardware, false);
            var size = new Vector3(0.11f, 0.15f, 0.065f);
            body.transform.SetPositionAndRotation(
                new Vector3(top.x, top.y + 0.015f - size.y * 0.5f, tank.max.z + size.z * 0.5f), Quaternion.identity);
            body.transform.localScale = size;
            body.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private static void Pipe(Transform parent, string name, Vector3 from, Vector3 to, float diameter, Material material)
        {
            var pipe = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pipe.name = name;
            Object.DestroyImmediate(pipe.GetComponent<Collider>());
            pipe.transform.SetParent(parent, false);
            var direction = to - from;
            // Cylinder 基本體沿本地 Y、高 2、直徑 1。父物件縮放為 1，世界旋轉下的本地縮放即為實際尺寸。
            pipe.transform.SetPositionAndRotation((from + to) * 0.5f, Quaternion.FromToRotation(Vector3.up, direction.normalized));
            pipe.transform.localScale = new Vector3(diameter, direction.magnitude * 0.5f, diameter);
            pipe.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private static void Joint(Transform parent, string name, Vector3 position, float diameter, Material material)
        {
            var joint = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            joint.name = name;
            Object.DestroyImmediate(joint.GetComponent<Collider>());
            joint.transform.SetParent(parent, false);
            joint.transform.position = position;
            joint.transform.localScale = Vector3.one * diameter;
            joint.GetComponent<MeshRenderer>().sharedMaterial = material;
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

using Aquarium.Water;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>在既有水體加上氛圍，不重建魚缸、不改光束。重跑保留使用者調整。</summary>
    public static class SetupStage4Atmosphere
    {
        private const string RootName = "Stage4_Atmosphere";
        private const string MaterialFolder = "Assets/_Project/Art/Materials/";

        [MenuItem("Aquarium/Setup/Setup Stage 4 Atmosphere")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再設定氛圍。"); return;
            }
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            WaterBody water = null;
            foreach (var candidate in Object.FindObjectsByType<WaterBody>())
                if (candidate.gameObject.scene == scene) { water = candidate; break; }
            if (water == null) { Debug.LogError("[Aquarium] 目前場景沒有 WaterBody，請先建立魚缸。"); return; }
            foreach (var existing in scene.GetRootGameObjects())
                if (existing.name == RootName)
                {
                    Selection.activeGameObject = existing;
                    Debug.Log("[Aquarium] 第四階段氛圍已存在；保留設定，不新增重複物件。"); return;
                }
            var shader = Shader.Find("Aquarium/Water Particles");
            if (shader == null) { Debug.LogError("[Aquarium] 找不到 Water Particles shader，請等待匯入完成。"); return; }
            var bubbles = LoadMaterial("Atmosphere_Bubbles", shader, true);
            var particles = LoadMaterial("Atmosphere_Particles", shader, false);
            var root = new GameObject(RootName);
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
            var hardware = AssetDatabase.LoadAssetAtPath<Material>(MaterialFolder + "Atmosphere_Equipment.mat");
            if (hardware == null)
            {
                hardware = new Material(Shader.Find("Aquarium/UnderwaterLit"));
                hardware.SetColor("_BaseColor", new Color(0.07f, 0.09f, 0.085f));
                AssetDatabase.CreateAsset(hardware, MaterialFolder + "Atmosphere_Equipment.mat");
            }
            AddHardware(stoneObject, new Vector3(0.025f, 0.008f, 0.018f), hardware);
            AddHardware(outletObject, new Vector3(0.025f, 0.025f, 0.035f), hardware);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Selection.activeGameObject = root;
            Debug.Log("[Aquarium] 已加入 20×12×12 水流網格、過濾出水口、打氣石、氣泡及 160 顆受光微粒。請儲存場景後 Play；未更動光束設定。");
        }

        private static GameObject Child(GameObject parent, string name)
        {
            var child = new GameObject(name); child.transform.SetParent(parent.transform, false); return child;
        }

        private static Material LoadMaterial(string name, Shader shader, bool bubble)
        {
            var path = MaterialFolder + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = new Material(shader) { name = name };
            material.SetFloat("_Bubble", bubble ? 1f : 0f);
            if (bubble) material.EnableKeyword("_BUBBLE");
            AssetDatabase.CreateAsset(material, path);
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

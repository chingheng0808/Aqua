using System;
using Aquarium.Lighting;
using Aquarium.Shop;
using Aquarium.Tank;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 在正式遊戲場景的缸櫃正面加入定時燈具開關（AquariumLightSwitch）；可重複執行，重建自己的開關物件，不累積重複物件。
    /// Build Game Scene 也呼叫同一個 Install。
    /// </summary>
    public static class AddLightSwitch
    {
        public const string LayoutPath = "Assets/_Project/Art/UI/LightSwitchUI.uxml";
        private const string MaterialFolder = "Assets/_Project/Art/Materials/";
        private const string ObjectName = "AquariumLightSwitch";

        [MenuItem("Aquarium/Setup/Add Light Switch to Game Scene")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("請先離開 Play Mode。");
            var scene = SceneManager.GetSceneByPath(BuildGameScene.ScenePath);
            if (scene.IsValid() && scene.isLoaded && scene.isDirty) throw new InvalidOperationException("請先儲存正式遊戲場景。");
            var opened = !scene.IsValid() || !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(BuildGameScene.ScenePath, OpenSceneMode.Additive);
            try
            {
                AquariumDayCycle cycle = null; TankDimensions tank = null; ShopUI shop = null;
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (cycle == null) cycle = root.GetComponentInChildren<AquariumDayCycle>(true);
                    if (tank == null) tank = root.GetComponentInChildren<TankDimensions>(true);
                    if (shop == null) shop = root.GetComponentInChildren<ShopUI>(true);
                }
                var document = shop != null ? shop.GetComponent<UIDocument>() : null;
                Install(scene, cycle, tank, document != null ? document.panelSettings : null);
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("無法儲存遊戲場景。");
            }
            finally
            {
                if (opened) EditorSceneManager.CloseScene(scene, true);
            }
            Debug.Log("[LightSwitch] 缸櫃正面已加入定時燈具開關；Play 後點開關開啟「魚缸燈光」面板。");
        }

        internal static void Install(Scene scene, AquariumDayCycle cycle, TankDimensions tank, PanelSettings panelSettings)
        {
            if (cycle == null || tank == null || panelSettings == null) throw new InvalidOperationException("遊戲場景缺少日夜週期、缸體或 PanelSettings。");
            var layout = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(LayoutPath);
            if (layout == null) throw new InvalidOperationException("缺少 " + LayoutPath);
            foreach (var root in scene.GetRootGameObjects())
                foreach (var old in root.GetComponentsInChildren<AquariumLightSwitch>(true))
                    UnityEngine.Object.DestroyImmediate(old.gameObject);

            var go = new GameObject(ObjectName);
            SceneManager.MoveGameObjectToScene(go, scene);
            Part(go.transform, "Plate", PrimitiveType.Cube, new Vector3(0f, 0f, -0.004f), new Vector3(0.05f, 0.075f, 0.008f),
                Material("LightSwitch_Plate", new Color(0.86f, 0.87f, 0.85f), 0.45f, 0.35f));
            var pivot = new GameObject("RockerPivot").transform;
            pivot.SetParent(go.transform, false);
            pivot.localPosition = new Vector3(0f, -0.006f, -0.008f);
            Part(pivot, "Rocker", PrimitiveType.Cube, new Vector3(0f, 0f, -0.003f), new Vector3(0.024f, 0.036f, 0.007f),
                Material("LightSwitch_Rocker", new Color(0.96f, 0.96f, 0.94f), 0.55f, 0.5f));
            var led = Part(go.transform, "Led", PrimitiveType.Sphere, new Vector3(0f, 0.024f, -0.009f), Vector3.one * 0.006f,
                Material("LightSwitch_Led", new Color(0.15f, 0.95f, 0.35f), 0.9f, 8f));
            var area = go.AddComponent<BoxCollider>();
            area.center = new Vector3(0f, 0f, -0.006f);
            area.size = new Vector3(0.05f, 0.075f, 0.012f);
            area.isTrigger = true; // 只供點擊射線，不參與碰撞

            var light = go.AddComponent<AquariumLightSwitch>();
            light.Configure(cycle, tank, Camera.main, AssetDatabase.LoadAssetAtPath<InputActionAsset>(BuildAquascapeAssets.InputActionsPath),
                panelSettings, layout, pivot, led.GetComponent<Renderer>(), area);
            // 先擺到缸櫃正面，場景中就看得到位置（執行期會跟著缸體尺寸重新擺放）。
            var outer = tank.OuterSize; var origin = tank.transform.position;
            go.transform.position = new Vector3(origin.x + (outer.x + 0.06f) * 0.5f - 0.07f, origin.y - 0.05f, origin.z - (outer.z + 0.04f) * 0.5f);
            EditorUtility.SetDirty(light);
        }

        private static Transform Part(Transform parent, string name, PrimitiveType type, Vector3 position, Vector3 scale, Material material)
        {
            var part = GameObject.CreatePrimitive(type);
            part.name = name;
            UnityEngine.Object.DestroyImmediate(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
            var renderer = part.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return part.transform;
        }

        /// <summary>emission：自發光倍率（0 = 無）。房間夜間很暗，開關面板保留微弱自發光，熄燈時仍看得到位置。</summary>
        private static Material Material(string name, Color color, float smoothness, float emission)
        {
            var path = MaterialFolder + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            if (emission > 0f)
            {
                material.EnableKeyword("_EMISSION");
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive; // 與 BuildTestScene 的燈具相同；None 會被 URP 的材質驗證關掉 _EMISSION
                material.SetColor("_EmissionColor", color.linear * emission);
            }
            EditorUtility.SetDirty(material);
            // 場景存檔不會一起存材質；不立即存檔的話，重新載入後會回到建立當下（沒有自發光）的版本。
            AssetDatabase.SaveAssetIfDirty(material);
            return material;
        }
    }
}

using System;
using Aquarium.Fish;
using Aquarium.Shop;
using Aquarium.Water;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 在正式遊戲場景加入倒飼料的飼料罐（FishFoodPourer），並讓維護面板的「餵食」改用倒飼料動作。
    /// 可重複執行：重建自己的飼料罐物件，不累積重複物件。Build Game Scene 也呼叫同一個 Install。
    /// </summary>
    public static class AddFoodPourer
    {
        private const string MaterialFolder = "Assets/_Project/Art/Materials/";
        private const string ObjectName = "FishFoodPourer";
        private const string FlakeMaterialPath = MaterialFolder + "FoodFlakes.mat";

        [MenuItem("Aquarium/Setup/Add Food Pourer to Game Scene")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("請先離開 Play Mode。");
            var scene = SceneManager.GetSceneByPath(BuildGameScene.ScenePath);
            if (scene.IsValid() && scene.isLoaded && scene.isDirty) throw new InvalidOperationException("請先儲存正式遊戲場景。");
            var opened = !scene.IsValid() || !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(BuildGameScene.ScenePath, OpenSceneMode.Additive);
            try
            {
                FoodFlakes flakes = null; FishSchool school = null; MaintenanceActions maintenance = null;
                Aquarium.Tank.TankDimensions tank = null;
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (tank == null) tank = root.GetComponentInChildren<Aquarium.Tank.TankDimensions>(true);
                    if (flakes == null) flakes = root.GetComponentInChildren<FoodFlakes>(true);
                    if (school == null) school = root.GetComponentInChildren<FishSchool>(true);
                    if (maintenance == null) maintenance = root.GetComponentInChildren<MaintenanceActions>(true);
                }
                Install(scene, flakes, school, maintenance, tank);
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("無法儲存遊戲場景。");
            }
            finally
            {
                if (opened) EditorSceneManager.CloseScene(scene, true);
            }
            Debug.Log("[Feeding] 遊戲場景已加入飼料罐；Play 後按 M 開維護面板，按「餵食」會看到倒飼料的動作。");
        }

        internal static void Install(Scene scene, FoodFlakes flakes, FishSchool school, MaintenanceActions maintenance, Aquarium.Tank.TankDimensions tank)
        {
            if (flakes == null || maintenance == null) throw new InvalidOperationException("遊戲場景缺少 FoodFlakes 或 MaintenanceActions。");
            foreach (var root in scene.GetRootGameObjects())
                foreach (var old in root.GetComponentsInChildren<FishFoodPourer>(true))
                    UnityEngine.Object.DestroyImmediate(old.gameObject);

            var go = new GameObject(ObjectName);
            SceneManager.MoveGameObjectToScene(go, scene);
            // 罐子的原點在罐口，罐身沿本地 −Y：傾斜時繞罐口轉，飼料落點不變。
            var can = new GameObject("Can").transform;
            can.SetParent(go.transform, false);
            var lid = Material("FoodCan_Lid", new Color(0.93f, 0.93f, 0.9f), 0.5f);
            Part(can, "Body", new Vector3(0f, -0.047f, 0f), new Vector3(0.044f, 0.035f, 0.044f), Material("FoodCan_Body", new Color(0.12f, 0.42f, 0.3f), 0.55f));
            Part(can, "Label", new Vector3(0f, -0.05f, 0f), new Vector3(0.0446f, 0.017f, 0.0446f), Material("FoodCan_Label", new Color(0.95f, 0.5f, 0.12f), 0.35f));
            Part(can, "Lid", new Vector3(0f, -0.007f, 0f), new Vector3(0.047f, 0.007f, 0.047f), lid);
            Part(can, "Bottom", new Vector3(0f, -0.083f, 0f), new Vector3(0.046f, 0.002f, 0.046f), lid);
            Part(can, "Opening", new Vector3(0f, 0.0003f, 0f), new Vector3(0.026f, 0.0006f, 0.026f), Material("FoodCan_Opening", new Color(0.05f, 0.04f, 0.03f), 0.2f, 0f));
            can.gameObject.SetActive(false);

            // 飼料片改用專用材質（在水面之後繪製，否則漂在水面的飼料會被水面蓋掉），並設定看得出來的大小。
            var flakeMaterial = AssetDatabase.LoadAssetAtPath<Material>(FlakeMaterialPath);
            if (flakeMaterial == null)
            {
                flakeMaterial = new Material(Shader.Find("Aquarium/Food Flakes")) { name = "FoodFlakes" };
                AssetDatabase.CreateAsset(flakeMaterial, FlakeMaterialPath);
                AssetDatabase.SaveAssetIfDirty(flakeMaterial);
            }
            flakes.SetMaterial(flakeMaterial);
            var flakeSettings = new SerializedObject(flakes);
            flakeSettings.FindProperty("diameterRange").vector2Value = new Vector2(0.004f, 0.007f);
            flakeSettings.FindProperty("floatTime").vector2Value = new Vector2(20f, 40f);
            flakeSettings.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(flakes);

            var pourer = go.AddComponent<FishFoodPourer>();
            pourer.Configure(flakes, school, can, tank);
            maintenance.SetPourer(pourer);
            EditorUtility.SetDirty(pourer);
            EditorUtility.SetDirty(maintenance);
        }

        private static void Part(Transform parent, string name, Vector3 position, Vector3 scale, Material material)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            part.name = name;
            UnityEngine.Object.DestroyImmediate(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
            part.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        /// <summary>URP Lit 材質；emission 為自發光倍率（夜間關燈時仍看得到罐子）。設定 RealtimeEmissive，否則 URP 驗證會關掉 _EMISSION。</summary>
        private static Material Material(string name, Color color, float smoothness, float emission = 0.12f)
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
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                material.SetColor("_EmissionColor", color.linear * emission);
            }
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material); // 場景存檔不會一起存材質
            return material;
        }
    }
}

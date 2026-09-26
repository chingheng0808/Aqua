using System.Collections.Generic;
using Aquarium.Water;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 在目前場景加入 AQ-39 噪點光柱。每次執行都刪除舊的 LightShafts 並重建、重套材質參數，
    /// 重跑結果一致；調整後的理想數值請寫回這裡。不改動 AQ-34 體積光。
    /// </summary>
    public static class SetupLightShafts
    {
        private const string RootName = "LightShafts";
        internal const string MaterialPath = "Assets/_Project/Art/Materials/Atmosphere_LightShafts.mat";

        [MenuItem("Aquarium/Setup/Setup Light Shafts")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再設定光柱。");
                return;
            }
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var root = Build(scene);
            if (root == null) return;
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = root;
            Debug.Log($"[Aquarium] 已重建光柱，材質 {MaterialPath}。請儲存場景。");
        }

        /// <summary>在場景中重建光柱；找不到水體、燈或 shader 時回傳 null。Build Atmosphere Scene 也呼叫這裡。</summary>
        internal static GameObject Build(UnityEngine.SceneManagement.Scene scene)
        {
            WaterBody water = null;
            foreach (var candidate in Object.FindObjectsByType<WaterBody>())
                if (candidate.gameObject.scene == scene) { water = candidate; break; }
            if (water == null)
            {
                Debug.LogError("[Aquarium] 目前場景沒有 WaterBody，請先建立魚缸。");
                return null;
            }

            // 水面上方、往下照的 Spot Light 才會產生光柱。
            var top = water.WorldBounds.max.y;
            var lights = new List<Light>();
            foreach (var light in Object.FindObjectsByType<Light>())
                if (light.gameObject.scene == scene && light.type == LightType.Spot &&
                    light.transform.position.y > top && light.transform.forward.y < -0.5f)
                    lights.Add(light);
            lights.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            if (lights.Count == 0)
            {
                Debug.LogError("[Aquarium] 找不到水面上方往下照的 Spot Light。");
                return null;
            }

            var material = SaveMaterial();
            if (material == null) return null;

            foreach (var existing in scene.GetRootGameObjects())
                if (existing.name == RootName) Undo.DestroyObjectImmediate(existing);
            var root = new GameObject(RootName);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
            Undo.RegisterCreatedObjectUndo(root, "設定光柱");
            root.AddComponent<MeshFilter>();
            root.AddComponent<MeshRenderer>();
            root.AddComponent<LightShafts>().Configure(water, lights.ToArray(), material);
            return root;
        }

        /// <summary>建立或覆寫材質，每次都重套參數。</summary>
        internal static Material SaveMaterial()
        {
            var shader = Shader.Find("Aquarium/Light Shafts");
            if (shader == null)
            {
                Debug.LogError("[Aquarium] 找不到 Light Shafts shader，請等待匯入完成。");
                return null;
            }
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, MaterialPath);
            }
            material.shader = shader;
            material.SetFloat("_Intensity", 0.03f);
            material.SetVector("_NoiseScale", new Vector4(2.5f, 3f, 0f, 0f));
            material.SetFloat("_NoiseSpeed", 0.04f);
            material.SetFloat("_NoiseStrength", 0.7f);
            material.SetFloat("_EdgeSoftness", 2.5f);
            material.SetFloat("_DepthFalloff", 2.2f);
            material.SetFloat("_TopFade", 0.015f);
            material.SetFloat("_EndFade", 0.08f);
            material.SetFloat("_SoftDistance", 0.04f);
            material.SetFloat("_RippleContrast", 0.6f);
            material.SetFloat("_RippleScale", 3f);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            return material;
        }
    }
}

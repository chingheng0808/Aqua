using System;
using Aquarium.Settings;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aquarium.Editor.Setup
{
    public static class ConfigureCoolingDefaults
    {
        [MenuItem("Aquarium/Setup/Apply Cooling Defaults")]
        public static void Run()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("請先離開 Play。");
            for (var i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("請先儲存開啟中的場景。");
            var setup = EditorSceneManager.GetSceneManagerSetup();
            int changed = 0;
            try
            {
                foreach (var guid in AssetDatabase.FindAssets("t:Scene", new[] { "Assets/_Project/Scenes" }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    var scene = SceneManager.GetSceneByPath(path);
                    var opened = !scene.isLoaded;
                    if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                    bool dirty = false;
                    foreach (var root in scene.GetRootGameObjects())
                    foreach (var settings in root.GetComponentsInChildren<PlayerGraphicsSettings>(true))
                    {
                        var s = new SerializedObject(settings);
                        if (s.FindProperty("defaultFrameRate").intValue == 30 && s.FindProperty("backgroundFrameRate").intValue == 10) continue;
                        s.FindProperty("defaultFrameRate").intValue = 30; s.FindProperty("backgroundFrameRate").intValue = 10;
                        s.ApplyModifiedPropertiesWithoutUndo(); dirty = true;
                    }
                    if (dirty) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); changed++; }
                    if (opened) EditorSceneManager.CloseScene(scene, true);
                }
            }
            finally { EditorSceneManager.RestoreSceneManagerSetup(setup); }
            // 使用者明確選擇降溫優先：同步目前偏好，沒有改動畫質。
            PlayerPrefs.SetInt(PlayerGraphicsSettings.FrameRateKey, 30); PlayerPrefs.Save();
            EditorPrefs.SetInt("Aquarium.EditorFrameLimit", 30);
            Debug.Log($"[Cooling] {changed} 個場景預設更新；目前玩家與Editor均30FPS，失焦10FPS。畫質保留。");
        }
    }
}

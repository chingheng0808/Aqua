using Aquarium.Fish;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aquarium.Editor.Setup
{
    /// <summary>在既有測試場景加入一條可重複設定的測試魚，不重建魚缸環境。</summary>
    public static class SetupFishMotorTest
    {
        internal const string ProfilePath = "Assets/_Project/Data/FishProfile_Default.asset";
        internal const string MeshPath = "Assets/_Project/Art/Meshes/Fish_Basic.asset";
        internal const string MaterialPath = "Assets/_Project/Art/Materials/Fish_Basic.mat";
        private const string FishName = "__FishMotorTest";

        [MenuItem("Aquarium/Setup/Setup Fish Motor Test")]
        public static void Run()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                scene.path != "Assets/_Project/Scenes/AquariumTest.unity")
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play，並開啟 AquariumTest 場景。");
                return;
            }

            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (mesh == null || material == null)
            {
                Debug.LogError("[Aquarium] 缺少 Fish_Basic 網格或材質，請先完成 Generate Fish Mesh 與魚體材質設定。");
                return;
            }

            var profile = AssetDatabase.LoadAssetAtPath<FishProfile>(ProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<FishProfile>();
                AssetDatabase.CreateAsset(profile, ProfilePath);
                AssetDatabase.SaveAssets();
            }

            GameObject fish = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == FishName)
                {
                    fish = root;
                    break;
                }
            }

            Undo.IncrementCurrentGroup();
            var undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("設定 FishMotor 測試魚");
            if (fish == null)
            {
                fish = new GameObject(FishName);
                Undo.RegisterCreatedObjectUndo(fish, "建立測試魚");
            }

            var filter = fish.GetComponent<MeshFilter>() ?? Undo.AddComponent<MeshFilter>(fish);
            var renderer = fish.GetComponent<MeshRenderer>() ?? Undo.AddComponent<MeshRenderer>(fish);
            var motor = fish.GetComponent<FishMotor>() ?? Undo.AddComponent<FishMotor>(fish);
            Undo.RecordObjects(new Object[] { fish, fish.transform, filter, renderer, motor }, "設定測試魚");
            fish.SetActive(true);
            fish.transform.SetPositionAndRotation(new Vector3(-0.25f, 0.95f, 0f), Quaternion.Euler(0f, 90f, 0f));
            fish.transform.localScale = Vector3.one;
            filter.sharedMesh = mesh;
            renderer.sharedMaterial = material;
            renderer.enabled = true;
            motor.enabled = true;
            var serialized = new SerializedObject(motor);
            serialized.FindProperty("profile").objectReferenceValue = profile;
            serialized.FindProperty("wanderWhenUnsteered").boolValue = true;
            serialized.ApplyModifiedProperties();
            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = fish;
            Debug.Log("[Aquarium] FishMotor 測試魚已就緒。進入 Play 觀察衝刺、滑行與擺尾；可即時調整 FishProfile_Default。場景尚未儲存，未加入缸壁導航。");
        }
    }
}

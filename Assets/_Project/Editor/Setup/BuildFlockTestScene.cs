using Aquarium.Fish;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 以指定魚數與物種重建測試場景。
    /// 設定存在 EditorPrefs，同樣的設定重跑會得到完全一樣的場景（站位用固定亂數種子）。
    /// </summary>
    public sealed class BuildFlockTestScene : EditorWindow
    {
        private const string CountKey = "Aquarium.FlockTest.FishCount";
        private const string SpeciesKey = "Aquarium.FlockTest.SpeciesPath";
        private const int MaxFishCount = 300;

        private int fishCount;
        private FishProfile species;
        private bool includeObstacle = true;
        private SwimObstacleShape obstacleShape;

        [MenuItem("Aquarium/Setup/Build Flock Test Scene")]
        private static void Open()
        {
            var window = GetWindow<BuildFlockTestScene>(true, "Build Flock Test Scene");
            window.minSize = new Vector2(360f, 205f);
            window.maxSize = new Vector2(600f, 205f);
            window.Show();
        }

        private void OnEnable()
        {
            fishCount = EditorPrefs.GetInt(CountKey, 30);
            var path = EditorPrefs.GetString(SpeciesKey, string.Empty);
            species = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<FishProfile>(path);
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "重建 AquariumTest 場景並放入指定數量的魚。\n" +
                "物種留空時循環套用 FishProfile_Test_01～03（階段 1 的三條測試魚）。",
                MessageType.None);

            EditorGUI.BeginChangeCheck();
            fishCount = EditorGUILayout.IntSlider("魚數", fishCount, 1, MaxFishCount);
            species = (FishProfile)EditorGUILayout.ObjectField("物種", species, typeof(FishProfile), false);
            if (EditorGUI.EndChangeCheck())
            {
                EditorPrefs.SetInt(CountKey, fishCount);
                EditorPrefs.SetString(SpeciesKey, species != null ? AssetDatabase.GetAssetPath(species) : string.Empty);
            }

            includeObstacle = EditorGUILayout.Toggle("加入中央障礙物", includeObstacle);
            obstacleShape = (SwimObstacleShape)EditorGUILayout.EnumPopup("障礙物形狀", obstacleShape);
            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("重建場景", GUILayout.Height(28f)))
                {
                    Build(fishCount, species, includeObstacle, obstacleShape);
                    Close();
                }
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("請先停止 Play 再重建場景。", MessageType.Warning);
            }
        }

        /// <summary>供選單與驗證腳本直接呼叫，不經過視窗。</summary>
        public static void Build(int fishCount, FishProfile species, bool includeObstacle = false, SwimObstacleShape shape = SwimObstacleShape.Sphere)
        {
            BuildTestScene.Run(Mathf.Clamp(fishCount, 1, MaxFishCount), species, includeObstacle, shape);
        }
    }
}

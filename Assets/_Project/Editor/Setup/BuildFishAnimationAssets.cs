using Aquarium.Fish;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    public static class BuildFishAnimationAssets
    {
        public const string Path = "Assets/_Project/Data/FishAnimation_HarlequinRasbora.asset";
        [MenuItem("Aquarium/Setup/Configure Fish Animation")]
        public static void Run()
        {
            var fish = AssetDatabase.LoadAssetAtPath<FishProfile>(ImportHarlequinRasbora.ProfilePath);
            if (fish == null) { Debug.LogError("請先匯入正三角燈。"); return; }
            Attach(fish);
            AssetDatabase.SaveAssets();
            ValidateFishAnimation.Run();
            FishKitMotionImporter.Validate();
            Debug.Log("[FishAnimation] 正三角燈已使用共用動畫層；既有動畫設定值保留。");
        }
        internal static void Attach(FishProfile fish)
        {
            var animation = AssetDatabase.LoadAssetAtPath<FishAnimationProfile>(Path);
            if (animation == null)
            {
                animation = ScriptableObject.CreateInstance<FishAnimationProfile>();
                AssetDatabase.CreateAsset(animation, Path);
            }
            if (fish.Animation == null)
            {
                var serialized = new SerializedObject(fish);
                serialized.FindProperty("animation").objectReferenceValue = animation;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(fish);
            }
        }
    }
}

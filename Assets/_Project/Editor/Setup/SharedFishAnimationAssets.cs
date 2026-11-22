using System;
using Aquarium.Fish;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    public static class SharedFishAnimationAssets
    {
        private const string Data = "Assets/_Project/Data/";
        public static FishAnimationProfile Standard() => Preset("FishAnimation_Standard", false);
        private static FishAnimationProfile Preset(string name, bool longFins)
        {
            var p = Data + name + ".asset";
            var a = AssetDatabase.LoadAssetAtPath<FishAnimationProfile>(p);
            if (a != null) return a; // 重建不覆蓋使用者的調校。
            a = ScriptableObject.CreateInstance<FishAnimationProfile>();
            if (longFins)
            {
                a.tailFrequency = new Vector3(.3f, 1.8f, 3.8f);
                a.bodyAmplitude = new Vector3(.10f, .65f, 1.1f);
                a.flagFlutter = .025f; a.fineFlutter = .03f; a.medianFold = new Vector2(.07f, .02f);
                a.finTrail = 1.4f;
            }
            AssetDatabase.CreateAsset(a, p); return a;
        }
        [MenuItem("Aquarium/Setup/Configure Shared Fish Animation")]
        public static void Build()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("請先離開 Play Mode。");
            Standard(); var longFins = Preset("FishAnimation_LongFins", true);
            var meshPath = "Assets/_Project/Art/Meshes/Fish_GuppyShared.asset";
            var matPath = "Assets/_Project/Art/Materials/Guppy_Shared.mat";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (mesh == null) { mesh = new Mesh { name = "Fish_GuppyShared" }; AssetDatabase.CreateAsset(mesh, meshPath); }
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Materials/Guppy.mat")) { name = "Guppy_Shared" };
                AssetDatabase.CreateAsset(mat, matPath);
            }
            Binding("Guppy", "Assets/_Project/Art/Models/Fish/GuppyRigged/Guppy.motion.json", mesh, mat,
                AssetDatabase.LoadAssetAtPath<FishProfile>(Data + "FishProfile_Guppy.asset"), longFins);
            Binding("HarlequinRasbora", "Assets/_Project/Art/Models/Fish/HarlequinRasbora/HarlequinRasbora.motion.json",
                AssetDatabase.LoadAssetAtPath<Mesh>(ImportHarlequinRasbora.MeshPath), AssetDatabase.LoadAssetAtPath<Material>(ImportHarlequinRasbora.MaterialPath),
                AssetDatabase.LoadAssetAtPath<FishProfile>(ImportHarlequinRasbora.ProfilePath), AssetDatabase.LoadAssetAtPath<FishAnimationProfile>(BuildFishAnimationAssets.Path));
            var fish = AssetDatabase.LoadAssetAtPath<FishProfile>(Data + "FishProfile_Guppy.asset");
            var originalLook = AssetDatabase.LoadAssetAtPath<FishAppearance>(Data + "FishAppearance_Guppy.asset");
            if (fish.Appearance == originalLook)
            {
                var lookPath = Data + "FishAppearance_GuppyShared.asset";
                var look = AssetDatabase.LoadAssetAtPath<FishAppearance>(lookPath);
                if (look == null)
                {
                    look = UnityEngine.Object.Instantiate(originalLook);
                    look.name = "FishAppearance_GuppyShared";
                    var settings = new SerializedObject(look);
                    settings.FindProperty("scaleNormalStrength").floatValue = 0;
                    settings.FindProperty("iridescenceStrength").floatValue = 0;
                    settings.FindProperty("finOpacity").floatValue = .7f;
                    settings.FindProperty("finTransmissionStrength").floatValue = .45f;
                    settings.FindProperty("finTransmission").colorValue = Color.white;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.CreateAsset(look, lookPath);
                }
                var profileSettings = new SerializedObject(fish);
                profileSettings.FindProperty("appearance").objectReferenceValue = look;
                profileSettings.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }
        private static void Binding(string name, string source, Mesh mesh, Material mat, FishProfile fish, FishAnimationProfile animation)
        {
            var path = Data + "FishMotion_" + name + ".asset";
            var b = AssetDatabase.LoadAssetAtPath<FishMotionBinding>(path);
            if (b == null)
            {
                b = ScriptableObject.CreateInstance<FishMotionBinding>();
                b.motionData = AssetDatabase.LoadAssetAtPath<TextAsset>(source); b.targetMesh = mesh; b.targetMaterial = mat;
                b.fishProfile = fish; b.animationProfile = animation; AssetDatabase.CreateAsset(b, path);
            }
            FishMotionImporter.Import(b);
        }
    }
}

using System;
using System.Collections.Generic;
using Aquarium.Fish;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>所有魚共用的部位資料入口，舊 fish-kit 資料亦使用同一驗證與網格寫入。</summary>
    public static class FishMotionImporter
    {
        /// <summary>規則實作在 Runtime 的 FishMotionData（執行期自訂魚共用）；此處保留 Editor 端的資產入口。</summary>
        internal static FishMotionData.MotionMesh Read(TextAsset source)
        {
            if (source == null) throw new InvalidOperationException("缺少動作資料。");
            return FishMotionData.Parse(source.text);
        }
        internal static void Apply(TextAsset source, Mesh mesh, Material material)
        {
            var d = Read(source); // 完整驗證後才更新資產。
            FishMotionData.Apply(d, mesh, material);
            EditorUtility.SetDirty(mesh); EditorUtility.SetDirty(material);
        }
        [MenuItem("Aquarium/Setup/Create Fish Motion Template")]
        public static void CreateTemplate()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("請先離開 Play Mode。");
            var source = Selection.activeObject as TextAsset;
            Read(source);
            var name = System.IO.Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(source)).Replace(".motion", "");
            var path = AssetDatabase.GenerateUniqueAssetPath("Assets/_Project/Data/FishMotion_" + name + ".asset");
            var stem = path.Substring(0, path.Length - 6);
            var mesh = new Mesh { name = name };
            var material = new Material(Shader.Find("Aquarium/Fish Swim")) { name = name };
            material.SetColor("_BaseColor", Color.white);
            var profile = ScriptableObject.CreateInstance<FishProfile>();
            var b = ScriptableObject.CreateInstance<FishMotionBinding>();
            AssetDatabase.CreateAsset(mesh, stem + "_Mesh.asset");
            AssetDatabase.CreateAsset(material, stem + ".mat");
            AssetDatabase.CreateAsset(profile, stem + "_Profile.asset");
            b.motionData = source; b.targetMesh = mesh; b.targetMaterial = material; b.fishProfile = profile; b.animationProfile = SharedFishAnimationAssets.Standard();
            AssetDatabase.CreateAsset(b, path); Import(b); Selection.activeObject = b;
            Debug.Log("[FishMotion] 範本已建立；請為材質指定貼圖，再調整 FishProfile 尺寸與速度。");
        }
        [MenuItem("Aquarium/Setup/Import Selected Fish Motion Binding")]
        public static void ImportSelected()
        {
            var b = Selection.activeObject as FishMotionBinding;
            if (b == null) throw new InvalidOperationException("請在 Project 選取 FishMotionBinding。");
            Import(b);
        }
        public static void Import(FishMotionBinding b)
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("請先離開 Play Mode。");
            if (b == null || b.fishProfile == null) throw new InvalidOperationException("Binding 缺少 FishProfile。");
            Apply(b.motionData, b.targetMesh, b.targetMaterial);
            var s = new SerializedObject(b.fishProfile);
            s.FindProperty("mesh").objectReferenceValue = b.targetMesh;
            s.FindProperty("material").objectReferenceValue = b.targetMaterial;
            s.FindProperty("meshScale").floatValue = 1;
            s.FindProperty("animation").objectReferenceValue = b.animationProfile != null ? b.animationProfile : SharedFishAnimationAssets.Standard();
            s.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(b.fishProfile); AssetDatabase.SaveAssets();
            Debug.Log($"[FishMotion] 已匯入 {b.name}；共用 FishAnimation 控制器。");
        }
    }
}

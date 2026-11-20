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
        [Serializable] internal sealed class MotionMesh
        {
            public int schemaVersion;
            public Vector3[] vertices, normals;
            public Vector2[] uv, flutter;
            public Vector4[] rig, pivots;
            public int[] triangles;
        }
        internal static MotionMesh Read(TextAsset source)
        {
            if (source == null) throw new InvalidOperationException("缺少動作資料。");
            var d = JsonUtility.FromJson<MotionMesh>(source.text);
            if (d == null || d.schemaVersion < 0 || d.schemaVersion > 1) throw new InvalidOperationException("不支援的魚部位資料版本。");
            int n = d.vertices == null ? 0 : d.vertices.Length;
            if (n < 3 || d.normals?.Length != n || d.uv?.Length != n || d.rig?.Length != n || d.pivots?.Length != n || d.flutter?.Length != n || d.triangles == null || d.triangles.Length == 0 || d.triangles.Length % 3 != 0)
                throw new InvalidOperationException("部位資料長度不一致或缺少三角形。");
            bool body = false;
            for (var i = 0; i < n; i++)
            {
                var v = d.vertices[i]; var r = d.rig[i]; var p = d.pivots[i]; var normal = d.normals[i];
                if (!Finite(v) || !Finite(normal) || !Finite(r) || !Finite(p) || !float.IsFinite(d.uv[i].x) || !float.IsFinite(d.uv[i].y) || !float.IsFinite(d.flutter[i].x) || !float.IsFinite(d.flutter[i].y))
                    throw new InvalidOperationException($"頂點 {i} 有非有限值。");
                if (r.x < 0 || r.x > 6 || Mathf.Abs(r.x - Mathf.Round(r.x)) > .001f || r.y < 0 || r.y > 1 || p.w < 0 || p.w > 1 || normal.sqrMagnitude < .1f)
                    throw new InvalidOperationException($"頂點 {i} 的部位、權重或法線無效。");
                body |= r.x == 0;
            }
            foreach (var i in d.triangles) if (i < 0 || i >= n) throw new InvalidOperationException("三角形索引超出範圍。");
            if (!body) throw new InvalidOperationException("至少需要魚身部位。");
            return d;
        }
        private static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
        private static bool Finite(Vector4 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z) && float.IsFinite(v.w);
        internal static void Apply(TextAsset source, Mesh mesh, Material material)
        {
            var d = Read(source); // 完整驗證後才更新資產。
            if (mesh == null || material == null || material.shader.name != "Aquarium/Fish Swim") throw new InvalidOperationException("請指定網格與 Fish Swim 材質。");
            mesh.Clear(); mesh.indexFormat = d.vertices.Length > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.vertices = d.vertices; mesh.normals = d.normals; mesh.uv = d.uv; mesh.triangles = d.triangles;
            var masks = new List<Vector2>(d.rig.Length);
            foreach (var r in d.rig) masks.Add(new Vector2(r.x > .5f && r.x < 5.5f ? 1 : 0, 0));
            mesh.SetUVs(1, masks); mesh.SetUVs(2, new List<Vector4>(d.rig)); mesh.SetUVs(3, new List<Vector4>(d.pivots)); mesh.SetUVs(4, new List<Vector2>(d.flutter));
            mesh.RecalculateTangents(); mesh.RecalculateBounds();
            material.SetFloat("_FishKitDeform", 1);
            material.SetFloat("_HeadZ", mesh.bounds.max.z); material.SetFloat("_TailZ", mesh.bounds.min.z);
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

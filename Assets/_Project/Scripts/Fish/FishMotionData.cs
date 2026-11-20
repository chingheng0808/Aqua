using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 魚部位資料（motion.json，schemaVersion 0–1）的解析、驗證與網格寫入；Editor 匯入與執行期自訂魚共用同一份規則。
    /// 部位：0 魚身、1 背鰭、2 臀鰭、3 尾鰭、4 胸鰭、5 腹鰭、6 眼睛；座標為公尺、頭朝 +Z、背朝 +Y。
    /// </summary>
    public static class FishMotionData
    {
        [Serializable]
        public sealed class MotionMesh
        {
            public int schemaVersion;
            public Vector3[] vertices, normals;
            public Vector2[] uv, flutter;
            public Vector4[] rig, pivots;
            public int[] triangles;
        }

        /// <summary>解析並完整驗證；任何不一致都拋出 InvalidOperationException。</summary>
        public static MotionMesh Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) throw new InvalidOperationException("缺少動作資料。");
            MotionMesh d;
            try { d = JsonUtility.FromJson<MotionMesh>(json); }
            catch (ArgumentException) { throw new InvalidOperationException("動作資料不是合法的 JSON。"); }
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

        /// <summary>寫入網格（UV1 鰭遮罩、UV2 部位、UV3 樞紐、UV4 flutter）並設定 Fish Swim 材質的 fish-kit 變形參數。</summary>
        public static void Apply(MotionMesh d, Mesh mesh, Material material)
        {
            if (d == null) throw new ArgumentNullException(nameof(d));
            if (mesh == null || material == null || material.shader.name != "Aquarium/Fish Swim") throw new InvalidOperationException("請指定網格與 Fish Swim 材質。");
            mesh.Clear(); mesh.indexFormat = d.vertices.Length > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.vertices = d.vertices; mesh.normals = d.normals; mesh.uv = d.uv; mesh.triangles = d.triangles;
            var masks = new List<Vector2>(d.rig.Length);
            foreach (var r in d.rig) masks.Add(new Vector2(r.x > .5f && r.x < 5.5f ? 1 : 0, 0));
            mesh.SetUVs(1, masks); mesh.SetUVs(2, new List<Vector4>(d.rig)); mesh.SetUVs(3, new List<Vector4>(d.pivots)); mesh.SetUVs(4, new List<Vector2>(d.flutter));
            mesh.RecalculateTangents(); mesh.RecalculateBounds();
            material.SetFloat("_FishKitDeform", 1);
            material.SetFloat("_HeadZ", mesh.bounds.max.z); material.SetFloat("_TailZ", mesh.bounds.min.z);
        }
    }
}

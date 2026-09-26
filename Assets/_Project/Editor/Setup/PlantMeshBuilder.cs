using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 水草網格的組裝工具（AQ-57）：莖（管狀）與葉片（彎曲的網格片），輸出 PlantProfile 說明的頂點格式。
    /// uv1.x 先存絕對高度，<see cref="Build"/> 時除以最高點換成 0～1 的相對高度。
    /// </summary>
    internal sealed class PlantMeshBuilder
    {
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector2> uv0 = new List<Vector2>();
        private readonly List<Vector4> uv1 = new List<Vector4>();
        private readonly List<Color> colors = new List<Color>();
        private readonly List<int> triangles = new List<int>();

        public int TriangleCount => triangles.Count / 3;

        /// <summary>沿脊線的管狀莖。每個環用對應的半徑與顏色；隨機值寫進 uv1.y。</summary>
        public void AddTube(IList<Vector3> spine, IList<float> radii, IList<Color> ringColors, int radialSegments, float random)
        {
            var start = vertices.Count;
            var count = spine.Count;
            for (var i = 0; i < count; i++)
            {
                var forward = (spine[Mathf.Min(i + 1, count - 1)] - spine[Mathf.Max(i - 1, 0)]).normalized;
                var side = Vector3.Cross(forward, Vector3.forward).sqrMagnitude > 1e-6f
                    ? Vector3.Cross(forward, Vector3.forward).normalized
                    : Vector3.right;
                var up = Vector3.Cross(side, forward);
                for (var r = 0; r <= radialSegments; r++)
                {
                    var angle = r / (float)radialSegments * Mathf.PI * 2f;
                    var offset = (side * Mathf.Cos(angle) + up * Mathf.Sin(angle)) * radii[i];
                    vertices.Add(spine[i] + offset);
                    uv0.Add(new Vector2(r / (float)radialSegments, i / (float)(count - 1)));
                    uv1.Add(new Vector4(spine[i].y, random, 0f, 0f));
                    colors.Add(ringColors[i]);
                }
            }
            var stride = radialSegments + 1;
            for (var i = 0; i < count - 1; i++)
            for (var r = 0; r < radialSegments; r++)
            {
                var a = start + i * stride + r;
                var b = a + stride;
                triangles.Add(a); triangles.Add(b); triangles.Add(a + 1);
                triangles.Add(a + 1); triangles.Add(b); triangles.Add(b + 1);
            }
        }

        /// <summary>
        /// 一片葉子：從 origin 沿 direction 長出去，寬度方向為 side。
        /// widthProfile(t) 回傳沿葉長 t（0 基部～1 葉尖）處的半寬比例；cup 讓葉緣往葉面法線翹、droop 讓葉尖下垂。
        /// 顏色由基部到葉尖內插；厚度（color.a）中肋最厚、葉緣最薄。
        /// </summary>
        public void AddLeaf(Vector3 origin, Vector3 direction, Vector3 side, float length, float halfWidth,
            System.Func<float, float> widthProfile, float cup, float droop, Color baseColor, Color tipColor,
            float random, int lengthSegments, int widthSegments, float thickness = 1f)
        {
            direction.Normalize();
            side = Vector3.ProjectOnPlane(side, direction).normalized;
            var normal = Vector3.Cross(direction, side).normalized;
            var start = vertices.Count;
            var columns = widthSegments + 1;
            for (var i = 0; i <= lengthSegments; i++)
            {
                var t = i / (float)lengthSegments;
                var half = halfWidth * widthProfile(t);
                for (var j = 0; j < columns; j++)
                {
                    var s = j / (float)widthSegments * 2f - 1f;
                    var position = origin + direction * (length * t) + side * (half * s)
                                   + normal * (cup * half * s * s) - Vector3.up * (droop * length * t * t);
                    vertices.Add(position);
                    uv0.Add(new Vector2(s * 0.5f + 0.5f, t));
                    uv1.Add(new Vector4(position.y, random, 1f, t));
                    var color = Color.Lerp(baseColor, tipColor, t);
                    color.a = thickness * Mathf.Lerp(1f, 0.35f, Mathf.Abs(s)) * Mathf.Lerp(1f, 0.6f, t);
                    colors.Add(color);
                }
            }
            for (var i = 0; i < lengthSegments; i++)
            for (var j = 0; j < widthSegments; j++)
            {
                var a = start + i * columns + j;
                var b = a + columns;
                triangles.Add(a); triangles.Add(b); triangles.Add(a + 1);
                triangles.Add(a + 1); triangles.Add(b); triangles.Add(b + 1);
            }
        }

        public Mesh Build(string name)
        {
            var maxHeight = 1e-4f;
            foreach (var v in vertices) maxHeight = Mathf.Max(maxHeight, v.y);
            for (var i = 0; i < uv1.Count; i++)
            {
                var data = uv1[i];
                data.x = Mathf.Clamp01(data.x / maxHeight);
                uv1[i] = data;
            }

            var mesh = new Mesh { name = name };
            mesh.indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}

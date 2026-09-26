using UnityEngine;
using UnityEngine.Rendering;

namespace Aquarium.Water
{
    /// <summary>固定容量的面向攝影機四邊形；共用一個網格，不為每顆粒子建立 GameObject。</summary>
    internal sealed class WaterParticleBatch
    {
        private readonly Mesh mesh;
        private readonly Vector3[] vertices;
        private readonly Color[] colors;
        private readonly Vector2[] sizes;
        private readonly Transform owner;
        private readonly MeshFilter filter;
        private readonly MeshRenderer renderer;

        public WaterParticleBatch(GameObject target, int capacity, Material material)
        {
            owner = target.transform;
            filter = target.GetComponent<MeshFilter>();
            renderer = target.GetComponent<MeshRenderer>();
            vertices = new Vector3[capacity * 4];
            colors = new Color[capacity * 4];
            sizes = new Vector2[capacity * 4];
            var uv = new Vector2[capacity * 4];
            var indices = new int[capacity * 6];
            for (var i = 0; i < capacity; i++)
            {
                var v = i * 4; var t = i * 6;
                uv[v] = new Vector2(0, 0); uv[v + 1] = new Vector2(0, 1);
                uv[v + 2] = new Vector2(1, 1); uv[v + 3] = new Vector2(1, 0);
                indices[t] = v; indices[t + 1] = v + 1; indices[t + 2] = v + 2;
                indices[t + 3] = v; indices[t + 4] = v + 2; indices[t + 5] = v + 3;
            }
            mesh = new Mesh { name = "Atmosphere Particle Batch", hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            mesh.vertices = vertices; mesh.uv = uv; mesh.triangles = indices;
            filter.sharedMesh = mesh;
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.enabled = true;
        }

        public void Set(int index, Vector3 position, float diameter, Color color, bool surfaceRing = false)
        {
            var local = owner.InverseTransformPoint(position);
            for (var j = 0; j < 4; j++)
            {
                var v = index * 4 + j;
                vertices[v] = local; colors[v] = color;
                sizes[v] = new Vector2(diameter, surfaceRing ? 1f : 0f);
            }
        }

        public void Upload(Bounds worldBounds)
        {
            mesh.vertices = vertices; mesh.colors = colors; mesh.uv2 = sizes;
            // 轉回本地 AABB，支援氛圍父物件旋轉／縮放。實際粒徑始終以世界公尺表示。
            var localBounds = new Bounds(owner.InverseTransformPoint(worldBounds.center), Vector3.zero);
            var margin = worldBounds.extents + Vector3.one * 0.025f;
            for (var i = 0; i < 8; i++)
                localBounds.Encapsulate(owner.InverseTransformPoint(worldBounds.center + Vector3.Scale(margin,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
            mesh.bounds = localBounds;
        }

        public void Dispose()
        {
            if (filter != null && filter.sharedMesh == mesh) filter.sharedMesh = null;
            if (renderer != null) renderer.enabled = false;
            if (Application.isPlaying) Object.Destroy(mesh); else Object.DestroyImmediate(mesh);
        }
    }
}

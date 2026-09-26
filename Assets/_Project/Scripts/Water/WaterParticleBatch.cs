using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aquarium.Water
{
    /// <summary>
    /// 固定容量的面向攝影機四邊形；共用一個網格，不為每顆粒子建立 GameObject。
    ///
    /// 頂點分兩個 stream（AQ-42）：stream 0 每幀更新（位置、Color32、尺寸，交錯 24 B），
    /// stream 1 是固定的 UV，索引緩衝也只在建立時寫一次。上傳以 SetVertexBufferData 並略過
    /// bounds 重算與索引檢查；bounds 只在水體範圍或物件 Transform 改變時重設。
    /// </summary>
    internal sealed class WaterParticleBatch
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct DynamicVertex
        {
            public Vector3 Position;
            public Color32 Color;
            public Vector2 Size; // x 直徑（世界公尺）、y 水面圓環旗標
        }

        internal const string MeshName = "Atmosphere Particle Batch";

        private const MeshUpdateFlags UploadFlags = MeshUpdateFlags.DontRecalculateBounds |
            MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers;

        private readonly Mesh mesh;
        private readonly DynamicVertex[] vertices;
        private readonly Transform owner;
        private readonly MeshFilter filter;
        private readonly MeshRenderer renderer;
        private Matrix4x4 worldToLocal;
        private Matrix4x4 boundsMatrix;
        private Bounds boundsSource;
        private bool hasBounds;

        public WaterParticleBatch(GameObject target, int capacity, Material material)
        {
            owner = target.transform;
            filter = target.GetComponent<MeshFilter>();
            renderer = target.GetComponent<MeshRenderer>();
            ReleaseOrphanMesh(filter, MeshName);
            vertices = new DynamicVertex[capacity * 4];
            var uv = new Vector2[capacity * 4];
            var use32 = capacity * 4 > ushort.MaxValue;
            var indices = new int[capacity * 6];
            for (var i = 0; i < capacity; i++)
            {
                var v = i * 4; var t = i * 6;
                uv[v] = new Vector2(0, 0); uv[v + 1] = new Vector2(0, 1);
                uv[v + 2] = new Vector2(1, 1); uv[v + 3] = new Vector2(1, 0);
                indices[t] = v; indices[t + 1] = v + 1; indices[t + 2] = v + 2;
                indices[t + 3] = v; indices[t + 4] = v + 2; indices[t + 5] = v + 3;
            }
            mesh = new Mesh { name = MeshName, hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            // 描述必須依 Unity 的標準順序（Position、Color、TexCoord0、TexCoord1）；
            // 各 stream 內的排列同樣照此順序，因此 stream 0 為 位置、顏色、尺寸。
            mesh.SetVertexBufferParams(capacity * 4,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3, 0),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4, 0),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2, 1),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 2, 0));
            mesh.SetVertexBufferData(uv, 0, 0, uv.Length, 1, UploadFlags);
            mesh.SetIndexBufferParams(indices.Length, use32 ? IndexFormat.UInt32 : IndexFormat.UInt16);
            if (use32)
            {
                mesh.SetIndexBufferData(indices, 0, 0, indices.Length, UploadFlags);
            }
            else
            {
                var shortIndices = new ushort[indices.Length];
                for (var i = 0; i < indices.Length; i++) shortIndices[i] = (ushort)indices[i];
                mesh.SetIndexBufferData(shortIndices, 0, 0, shortIndices.Length, UploadFlags);
            }
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, indices.Length), UploadFlags);
            mesh.SetVertexBufferData(vertices, 0, 0, vertices.Length, 0, UploadFlags);
            filter.sharedMesh = mesh;
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.enabled = true;
            Begin();
        }

        /// <summary>每幀寫入粒子前呼叫一次：讀取物件的 world→local 矩陣，之後 Set 不再逐顆呼叫 Transform。</summary>
        public void Begin() => worldToLocal = owner.worldToLocalMatrix;

        public void Set(int index, Vector3 position, float diameter, Color color, bool surfaceRing = false)
        {
            var vertex = new DynamicVertex
            {
                Position = worldToLocal.MultiplyPoint3x4(position),
                Color = color,
                Size = new Vector2(diameter, surfaceRing ? 1f : 0f),
            };
            var v = index * 4;
            vertices[v] = vertex; vertices[v + 1] = vertex; vertices[v + 2] = vertex; vertices[v + 3] = vertex;
        }

        public void Upload(Bounds worldBounds)
        {
            mesh.SetVertexBufferData(vertices, 0, 0, vertices.Length, 0, UploadFlags);
            if (hasBounds && worldBounds == boundsSource && worldToLocal == boundsMatrix) return;
            // 轉回本地 AABB，支援氛圍父物件旋轉／縮放。實際粒徑始終以世界公尺表示。
            hasBounds = true;
            boundsSource = worldBounds;
            boundsMatrix = worldToLocal;
            var localBounds = new Bounds(worldToLocal.MultiplyPoint3x4(worldBounds.center), Vector3.zero);
            var margin = worldBounds.extents + Vector3.one * 0.025f;
            for (var i = 0; i < 8; i++)
                localBounds.Encapsulate(worldToLocal.MultiplyPoint3x4(worldBounds.center + Vector3.Scale(margin,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
            mesh.bounds = localBounds;
        }

        /// <summary>
        /// Play 中 domain reload 後，元件的非序列化參照（batch、mesh）會遺失，但 MeshFilter 上的
        /// 原生 mesh 仍然存在（AQ-44）。建立新 mesh 前先釋放本系統建立過的舊 mesh（以名稱與
        /// DontSave 辨識），不論 OnDisable 是否在 reload 前執行過，都不會累積。
        /// </summary>
        internal static void ReleaseOrphanMesh(MeshFilter meshFilter, string meshName)
        {
            if (meshFilter == null) return;
            var old = meshFilter.sharedMesh;
            if (old == null || old.name != meshName || (old.hideFlags & HideFlags.DontSave) == 0) return;
            meshFilter.sharedMesh = null;
            if (Application.isPlaying) Object.Destroy(old); else Object.DestroyImmediate(old);
        }

        public void Dispose()
        {
            if (filter != null && filter.sharedMesh == mesh) filter.sharedMesh = null;
            if (renderer != null) renderer.enabled = false;
            if (Application.isPlaying) Object.Destroy(mesh); else Object.DestroyImmediate(mesh);
        }
    }
}

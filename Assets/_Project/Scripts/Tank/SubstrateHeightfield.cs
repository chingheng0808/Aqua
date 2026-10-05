using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aquarium.Tank
{
    /// <summary>
    /// 底砂高度場：前低後高的坡地加上低頻起伏（AQ-53）。
    ///
    /// 高度只由參數決定（固定種子），啟用時重建網格、碰撞與 NativeArray；場景只存參數，
    /// 重建場景時內容穩定。物件原點為缸底玻璃上緣的中心，高度相對原點；Tank 不應旋轉或縮放。
    /// 同一份高度以 <see cref="HeightfieldSampler"/> 提供給 Burst Job；讀取端以 <see cref="AddReader"/> 登記。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class SubstrateHeightfield : MonoBehaviour
    {
        [Tooltip("底砂範圍（X 寬、Y 深），通常為缸內淨寬與淨深。")]
        [SerializeField] private Vector2 size = new Vector2(0.884f, 0.434f);
        [Tooltip("網格間距（公尺）。")]
        [Range(0.004f, 0.05f)] [SerializeField] private float cellSize = 0.01f;

        [Header("坡度")]
        [Tooltip("前緣（-Z，靠攝影機）的底砂厚度。")]
        [Min(0.005f)] [SerializeField] private float frontHeight = 0.03f;
        [Tooltip("後緣（+Z）的底砂厚度。")]
        [Min(0.005f)] [SerializeField] private float backHeight = 0.10f;
        [Tooltip("坡度曲線指數；大於 1 時前景較平、越往後越陡。")]
        [Range(0.5f, 4f)] [SerializeField] private float slopeExponent = 1.6f;

        [Header("起伏")]
        [Tooltip("低頻起伏幅度（公尺）。")]
        [Range(0f, 0.03f)] [SerializeField] private float undulation = 0.01f;
        [Tooltip("起伏的空間頻率（每公尺）。")]
        [Range(0.5f, 20f)] [SerializeField] private float undulationFrequency = 3.5f;
        [Tooltip("起伏在前玻璃附近淡出的距離，讓前緣線條乾淨。")]
        [Range(0f, 0.2f)] [SerializeField] private float frontFade = 0.06f;
        [SerializeField] private int seed = 5;

        /// <summary>最低高度，避免起伏讓底砂露出缸底。</summary>
        private const float MinimumHeight = 0.01f;

        private static readonly List<SubstrateHeightfield> active = new List<SubstrateHeightfield>();

        private NativeArray<float> heights;
        private int2 vertexCount;
        private float2 localMin;
        private float2 step;
        private float minHeight;
        private float maxHeight;
        private Mesh mesh;
        private JobHandle readers;
        private bool dirty;

        public Vector2 Size => size;
        /// <summary>底砂表面相對原點的最低高度（公尺）。</summary>
        public float MinHeight => minHeight;
        /// <summary>底砂表面相對原點的最高高度（公尺）。</summary>
        public float MaxHeight => maxHeight;
        public float FrontHeight => frontHeight;
        public float BackHeight => backHeight;

        /// <summary>底砂佔據的世界範圍（從缸底到最高點）。</summary>
        public Bounds WorldBounds
        {
            get
            {
                var origin = transform.position;
                return new Bounds(origin + new Vector3(0f, maxHeight * 0.5f, 0f), new Vector3(size.x, maxHeight, size.y));
            }
        }

        /// <summary>由建置腳本設定範圍並立即重建；坡度與起伏維持 Inspector 上的數值。</summary>
        public void Configure(Vector2 area)
        {
            size = area;
            Rebuild();
        }

        /// <summary>
        /// 照片重建（AQ-157）：設定坡度與起伏並立即重建。場景描述的底床是前後厚度的線性內插（指數 1、沒有起伏），
        /// 與 <see cref="SurfaceHeight"/> 一致。
        /// </summary>
        public void ConfigureSlope(float front, float back, float exponent, float undulationAmplitude)
        {
            frontHeight = Mathf.Max(0.005f, front);
            backHeight = Mathf.Max(0.005f, back);
            slopeExponent = Mathf.Clamp(exponent, 0.5f, 4f);
            undulation = Mathf.Clamp(undulationAmplitude, 0f, 0.03f);
            Rebuild();
        }

        public float SlopeExponent => slopeExponent;
        public float Undulation => undulation;

        /// <summary>
        /// 沒有起伏時的表面高度（相對原點，公尺）：z01 為前（0）到後（1）的比例。與 <see cref="EvaluateHeight"/> 的坡度部分相同，
        /// 照片重建在建構純資料時使用（不需要場景中的底床）。
        /// </summary>
        public static float SurfaceHeight(float front, float back, float exponent, float z01)
        {
            var h = Mathf.Max(0.005f, front) + (Mathf.Max(0.005f, back) - Mathf.Max(0.005f, front)) * Mathf.Pow(Mathf.Clamp01(z01), Mathf.Clamp(exponent, 0.5f, 4f));
            return Mathf.Max(h, MinimumHeight);
        }

        private void OnEnable()
        {
            if (!active.Contains(this)) active.Add(this);
            Rebuild();
        }

        private void OnDisable()
        {
            active.Remove(this);
            // domain reload 前也會呼叫；先等讀取中的 Job，再釋放原生記憶體。
            readers.Complete();
            readers = default;
            if (heights.IsCreated) heights.Dispose();
            if (mesh != null)
            {
                if (Application.isPlaying) Destroy(mesh); else DestroyImmediate(mesh);
                mesh = null;
            }
        }

        // OnValidate 中不能建立網格或改動其他元件，延到下一次 Update（ExecuteAlways）重建。
        private void OnValidate() => dirty = true;

        private void Update()
        {
            if (!dirty) return;
            dirty = false;
            Rebuild();
        }

        /// <summary>依目前參數重建高度、網格與碰撞。</summary>
        public void Rebuild()
        {
            if (!isActiveAndEnabled) return;
            readers.Complete();
            readers = default;

            var area = new float2(Mathf.Max(size.x, 0.01f), Mathf.Max(size.y, 0.01f));
            var cells = math.max((int2)math.ceil(area / Mathf.Max(cellSize, 0.004f)), 2);
            vertexCount = cells + 1;
            localMin = -area * 0.5f;
            step = area / cells;

            var count = vertexCount.x * vertexCount.y;
            if (!heights.IsCreated || heights.Length != count)
            {
                if (heights.IsCreated) heights.Dispose();
                heights = new NativeArray<float>(count, Allocator.Persistent);
            }

            minHeight = float.MaxValue;
            maxHeight = float.MinValue;
            for (var z = 0; z < vertexCount.y; z++)
            for (var x = 0; x < vertexCount.x; x++)
            {
                var h = EvaluateHeight(localMin + step * new float2(x, z), area);
                heights[x + z * vertexCount.x] = h;
                minHeight = Mathf.Min(minHeight, h);
                maxHeight = Mathf.Max(maxHeight, h);
            }

            BuildMesh();
        }

        /// <summary>高度公式：坡度曲線 + 兩層 simplex 起伏，起伏在前緣淡出。</summary>
        private float EvaluateHeight(float2 p, float2 area)
        {
            var t = math.saturate((p.y + area.y * 0.5f) / area.y);
            var h = frontHeight + (backHeight - frontHeight) * math.pow(t, slopeExponent);

            var offset = new float2(seed * 17.13f, seed * -9.71f);
            var q = p * undulationFrequency + offset;
            var n = 0.7f * noise.snoise(q) + 0.3f * noise.snoise(q * 2.3f + 5.2f);
            var fade = frontFade > 0f ? math.smoothstep(0f, frontFade, p.y + area.y * 0.5f) : 1f;
            h += n * undulation * fade;
            return math.max(h, MinimumHeight);
        }

        private void BuildMesh()
        {
            if (mesh == null)
            {
                mesh = new Mesh { name = "Substrate_Heightfield", hideFlags = HideFlags.HideAndDontSave };
            }
            mesh.Clear();

            var nx = vertexCount.x;
            var nz = vertexCount.y;
            var topCount = nx * nz;
            var sideCount = 2 * (2 * nx + 2 * nz);
            var vertices = new Vector3[topCount + sideCount];
            var normals = new Vector3[vertices.Length];
            var uvs = new Vector2[vertices.Length];
            // UV2（AQ-86）：斷面頂點為（該處頂面高度, 1），頂面為 0。shader 以此算出斷面上每點在頂面以下多深。
            var sections = new Vector2[vertices.Length];
            var triangles = new List<int>((nx - 1) * (nz - 1) * 6 + (nx + nz) * 12);

            // 頂面：UV 為本地 XZ（公尺），供細節貼圖以實際尺寸平鋪。
            for (var z = 0; z < nz; z++)
            for (var x = 0; x < nx; x++)
            {
                var i = x + z * nx;
                var p = localMin + step * new float2(x, z);
                vertices[i] = new Vector3(p.x, heights[i], p.y);
                normals[i] = LocalNormal(x, z);
                uvs[i] = new Vector2(p.x, p.y);
            }
            for (var z = 0; z < nz - 1; z++)
            for (var x = 0; x < nx - 1; x++)
            {
                var i = x + z * nx;
                triangles.Add(i); triangles.Add(i + nx); triangles.Add(i + 1);
                triangles.Add(i + 1); triangles.Add(i + nx); triangles.Add(i + nx + 1);
            }

            // 四面側牆：從前玻璃看得到底砂斷面。UV 為（沿邊長度, 高度）。
            var v = topCount;
            // flip 依觀看方向決定：從外側看，沿邊遞增方向朝右的兩面（前、右）需要反轉才是順時針。
            v = AddSide(vertices, normals, uvs, sections, triangles, v, nx, x => x, _ => 0, Vector3.back, true);
            v = AddSide(vertices, normals, uvs, sections, triangles, v, nx, x => x, _ => nz - 1, Vector3.forward, false);
            v = AddSide(vertices, normals, uvs, sections, triangles, v, nz, _ => 0, z => z, Vector3.left, false);
            AddSide(vertices, normals, uvs, sections, triangles, v, nz, _ => nx - 1, z => z, Vector3.right, true);

            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.uv2 = sections;
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();

            GetComponent<MeshFilter>().sharedMesh = mesh;
            var meshCollider = GetComponent<MeshCollider>();
            if (meshCollider != null)
            {
                meshCollider.sharedMesh = null;
                meshCollider.sharedMesh = mesh;
            }
        }

        private int AddSide(Vector3[] vertices, Vector3[] normals, Vector2[] uvs, Vector2[] sections, List<int> triangles, int start,
            int count, System.Func<int, int> gridX, System.Func<int, int> gridZ, Vector3 normal, bool flip)
        {
            for (var k = 0; k < count; k++)
            {
                var gx = gridX(k);
                var gz = gridZ(k);
                var p = localMin + step * new float2(gx, gz);
                var h = heights[gx + gz * vertexCount.x];
                var along = normal.x != 0f ? p.y : p.x;
                vertices[start + 2 * k] = new Vector3(p.x, h, p.y);
                vertices[start + 2 * k + 1] = new Vector3(p.x, 0f, p.y);
                normals[start + 2 * k] = normals[start + 2 * k + 1] = normal;
                uvs[start + 2 * k] = new Vector2(along, h);
                uvs[start + 2 * k + 1] = new Vector2(along, 0f);
                sections[start + 2 * k] = sections[start + 2 * k + 1] = new Vector2(h, 1f);
            }
            for (var k = 0; k < count - 1; k++)
            {
                var top0 = start + 2 * k;
                var bottom0 = top0 + 1;
                var top1 = top0 + 2;
                var bottom1 = top0 + 3;
                if (flip)
                {
                    triangles.Add(top0); triangles.Add(top1); triangles.Add(bottom0);
                    triangles.Add(bottom0); triangles.Add(top1); triangles.Add(bottom1);
                }
                else
                {
                    triangles.Add(top0); triangles.Add(bottom0); triangles.Add(top1);
                    triangles.Add(bottom0); triangles.Add(bottom1); triangles.Add(top1);
                }
            }
            return start + 2 * count;
        }

        private Vector3 LocalNormal(int x, int z)
        {
            var x0 = math.max(x - 1, 0);
            var x1 = math.min(x + 1, vertexCount.x - 1);
            var z0 = math.max(z - 1, 0);
            var z1 = math.min(z + 1, vertexCount.y - 1);
            var dx = (heights[x1 + z * vertexCount.x] - heights[x0 + z * vertexCount.x]) / ((x1 - x0) * step.x);
            var dz = (heights[x + z1 * vertexCount.x] - heights[x + z0 * vertexCount.x]) / ((z1 - z0) * step.y);
            return new Vector3(-dx, 1f, -dz).normalized;
        }

        /// <summary>
        /// 目前高度的唯讀取樣器，可交給 Job。使用後必須以 <see cref="AddReader"/> 登記該 Job，
        /// 高度場重建或釋放前才會等它完成。停用時回傳無效的取樣器。
        /// </summary>
        public HeightfieldSampler CreateSampler()
        {
            if (!isActiveAndEnabled || !heights.IsCreated) return default;
            var origin = transform.position;
            return new HeightfieldSampler
            {
                Heights = heights,
                VertexCount = vertexCount,
                Min = new float2(origin.x, origin.z) + localMin,
                Step = step,
                BaseY = origin.y,
                Valid = true,
            };
        }

        /// <summary>登記讀取高度的 Job；重建與釋放前會先完成它。</summary>
        public void AddReader(JobHandle handle) => readers = JobHandle.CombineDependencies(readers, handle);

        /// <summary>世界 XZ 處底砂表面的世界高度；範圍外取最近的邊緣。</summary>
        public float SampleSurfaceY(Vector3 worldPosition)
        {
            readers.Complete();
            return CreateSampler().SampleHeight(new float2(worldPosition.x, worldPosition.z));
        }

        /// <summary>世界 XZ 處底砂表面的世界法線。</summary>
        public Vector3 SampleNormal(Vector3 worldPosition)
        {
            readers.Complete();
            return CreateSampler().SampleNormal(new float2(worldPosition.x, worldPosition.z));
        }

        /// <summary>找出 XZ 範圍涵蓋此位置的啟用中高度場；沒有時回傳 null。</summary>
        public static SubstrateHeightfield Find(Vector3 worldPosition)
        {
            for (var i = active.Count - 1; i >= 0; i--)
            {
                var field = active[i];
                if (field == null) continue;
                var local = worldPosition - field.transform.position;
                if (Mathf.Abs(local.x) <= field.size.x * 0.5f && Mathf.Abs(local.z) <= field.size.y * 0.5f) return field;
            }
            return null;
        }
    }

    /// <summary>
    /// 高度場的唯讀取樣器：雙線性內插。純數學，主執行緒與 Burst Job 共用同一公式。
    /// 無效時高度回傳 float.MinValue（呼叫端以 max 與自己的底部邊界合併）、法線回傳 +Y。
    /// </summary>
    public struct HeightfieldSampler
    {
        [ReadOnly] public NativeArray<float> Heights;
        public int2 VertexCount;
        /// <summary>頂點 (0,0) 的世界 XZ。</summary>
        public float2 Min;
        public float2 Step;
        /// <summary>高度的基準面（缸底玻璃上緣）世界 Y。</summary>
        public float BaseY;
        public bool Valid;

        public float SampleHeight(float2 worldXZ)
        {
            if (!Valid) return float.MinValue;
            Locate(worldXZ, out var cell, out var t);
            return BaseY + Bilinear(cell, t);
        }

        public float3 SampleNormal(float2 worldXZ)
        {
            if (!Valid) return new float3(0f, 1f, 0f);
            Locate(worldXZ, out var cell, out var t);
            var h00 = Height(cell.x, cell.y);
            var h10 = Height(cell.x + 1, cell.y);
            var h01 = Height(cell.x, cell.y + 1);
            var h11 = Height(cell.x + 1, cell.y + 1);
            var dx = math.lerp(h10 - h00, h11 - h01, t.y) / Step.x;
            var dz = math.lerp(h01 - h00, h11 - h10, t.x) / Step.y;
            return math.normalize(new float3(-dx, 1f, -dz));
        }

        private void Locate(float2 worldXZ, out int2 cell, out float2 t)
        {
            var p = math.clamp((worldXZ - Min) / Step, 0f, (float2)(VertexCount - 1));
            cell = math.min((int2)math.floor(p), VertexCount - 2);
            t = p - cell;
        }

        private float Height(int x, int z) => Heights[x + z * VertexCount.x];

        private float Bilinear(int2 c, float2 t) =>
            math.lerp(math.lerp(Height(c.x, c.y), Height(c.x + 1, c.y), t.x),
                      math.lerp(Height(c.x, c.y + 1), Height(c.x + 1, c.y + 1), t.x), t.y);
    }
}

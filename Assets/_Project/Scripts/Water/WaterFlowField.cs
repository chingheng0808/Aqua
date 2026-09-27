using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;

namespace Aquarium.Water
{
    /// <summary>
    /// 全缸共用的低解析度 3D 速度網格；主執行緒取樣不配置記憶體。
    ///
    /// 網格存在 NativeArray，由 Burst 的 IJobParallelFor 烘焙（AQ-41）：每次烘焙先把所有來源讀成
    /// <see cref="FlowSourceData"/> 快照，Job 內只做純數學。同一份資料也以 <see cref="FlowGridSampler"/>
    /// 提供給其他 Job 取樣；讀取端以 <see cref="AddReader"/> 登記 JobHandle，烘焙與釋放前會先等它完成。
    ///
    /// 每次烘焙後也上傳成兩張 3D 貼圖（前一次／這一次）並設為全域 shader 屬性（AQ-56），
    /// shader 以 WaterFlow.hlsl 的 SampleWaterFlow 取樣，公式與 <see cref="FlowGridSampler"/> 相同。
    /// 多個流場同時啟用時，最後啟用的那個負責全域屬性。
    /// </summary>
    [DefaultExecutionOrder(-200)]
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class WaterFlowField : MonoBehaviour
    {
        [SerializeField] private WaterBody water;
        [SerializeField] private WaterFlowSource[] sources = new WaterFlowSource[0];
        [SerializeField] private Vector3Int resolution = new Vector3Int(20, 12, 12);
        [Range(1f, 60f)] [SerializeField] private float updatesPerSecond = 12f;
        [Min(0.001f)] [SerializeField] private float maxSpeed = 0.25f;
        [Min(0.001f)] [SerializeField] private float boundaryFade = 0.035f;
        [SerializeField] private bool drawVectors = true;

        [Header("造景物衰減（AQ-65）")]
        [Tooltip("衰減體表面外這段距離內，流速從 0 平滑恢復")]
        [Min(0.001f)] [SerializeField] private float obstacleMargin = 0.02f;
        [Tooltip("下游遮蔽區沿流向延伸的長度")]
        [Min(0f)] [SerializeField] private float wakeLength = 0.12f;
        [Tooltip("緊貼物體下游處剩下的流速比例；遠離物體時漸回 1")]
        [Range(0f, 1f)] [SerializeField] private float wakeStrength = 0.25f;

        private static readonly List<WaterFlowField> active = new List<WaterFlowField>();
        private static readonly int FlowPreviousId = Shader.PropertyToID("_AquaFlowPrevious");
        private static readonly int FlowCurrentId = Shader.PropertyToID("_AquaFlowCurrent");
        private static readonly int FlowMinId = Shader.PropertyToID("_AquaFlowMin");
        private static readonly int FlowMaxId = Shader.PropertyToID("_AquaFlowMax");
        private static readonly int FlowGridId = Shader.PropertyToID("_AquaFlowGrid");
        /// <summary>沒有流場時的全域預設貼圖（零流速）。</summary>
        private static Texture3D zeroTexture;
        private static readonly ProfilerMarker RebuildMarker = new ProfilerMarker("Aquarium.WaterFlow.Rebuild");
        private static readonly ProfilerMarker UploadMarker = new ProfilerMarker("Aquarium.WaterFlow.Upload");
        private NativeArray<float3> previous;
        private NativeArray<float3> current;
        private NativeArray<FlowSourceData> sourceData;
        private NativeArray<FlowObstacleData> obstacleData;
        // GPU 端的網格：previous／current 與 NativeArray 同步交換，每次烘焙只上傳新的一張。
        private Texture3D previousTexture;
        private Texture3D currentTexture;
        private NativeArray<half4> uploadStaging;
        private JobHandle readers;
        private Bounds bounds;
        private Vector3Int grid;
        private float elapsed;
        private float blend = 1f;
        public WaterBody Water => water;
        public Bounds WorldBounds => water != null ? water.WorldBounds : default;
        public int CellCount => current.IsCreated ? current.Length : 0;

        public void Configure(WaterBody body, WaterFlowSource[] flowSources)
        {
            water = body;
            sources = flowSources ?? new WaterFlowSource[0];
            RebuildImmediate();
        }

        private void OnEnable()
        {
            active.Remove(this);
            active.Add(this);
            RebuildImmediate();
        }

        private void OnDisable()
        {
            var wasOwner = IsGlobalOwner;
            active.Remove(this);
            // domain reload 前也會呼叫；先等讀取中的 Job，再釋放原生記憶體。
            readers.Complete();
            readers = default;
            if (previous.IsCreated) previous.Dispose();
            if (current.IsCreated) current.Dispose();
            if (sourceData.IsCreated) sourceData.Dispose();
            if (obstacleData.IsCreated) obstacleData.Dispose();
            if (uploadStaging.IsCreated) uploadStaging.Dispose();
            DestroyTexture(ref previousTexture);
            DestroyTexture(ref currentTexture);
            // 交還全域屬性：換下一個啟用中的流場，沒有就設成零流速。
            if (wasOwner)
            {
                var next = active.Count > 0 ? active[active.Count - 1] : null;
                if (next != null && next.currentTexture != null) next.PublishGlobals();
                else PublishZero();
            }
        }

        private void Update()
        {
            if (water == null || !water.isActiveAndEnabled) return;
            var wanted = ClampedResolution();
            if (!current.IsCreated || grid != wanted || bounds != WorldBounds)
            {
                RebuildImmediate();
                return;
            }
            var interval = 1f / Mathf.Clamp(updatesPerSecond, 1f, 60f);
            elapsed += Time.deltaTime;
            if (elapsed >= interval)
            {
                elapsed %= interval;
                readers.Complete();
                (previous, current) = (current, previous);
                (previousTexture, currentTexture) = (currentTexture, previousTexture);
                Bake();
                Upload(currentTexture, current);
            }
            blend = Mathf.Clamp01(elapsed / interval);
            PublishGlobals();
        }

        /// <summary>設定改變或驗證時立即重建。一般播放以固定低頻更新並在時間上內插。</summary>
        public void RebuildImmediate()
        {
            if (water == null || !isActiveAndEnabled) return;
            readers.Complete();
            grid = ClampedResolution();
            bounds = WorldBounds;
            var count = grid.x * grid.y * grid.z;
            if (!current.IsCreated || current.Length != count)
            {
                if (previous.IsCreated) previous.Dispose();
                if (current.IsCreated) current.Dispose();
                current = new NativeArray<float3>(count, Allocator.Persistent);
                previous = new NativeArray<float3>(count, Allocator.Persistent);
            }
            Bake();
            previous.CopyFrom(current);
            elapsed = 0f;
            blend = 1f;
            EnsureTextures();
            Upload(previousTexture, previous);
            Upload(currentTexture, current);
            PublishGlobals();
        }

        private bool IsGlobalOwner => active.Count > 0 && active[active.Count - 1] == this;

        private void EnsureTextures()
        {
            var count = grid.x * grid.y * grid.z;
            if (!uploadStaging.IsCreated || uploadStaging.Length != count)
            {
                if (uploadStaging.IsCreated) uploadStaging.Dispose();
                uploadStaging = new NativeArray<half4>(count, Allocator.Persistent);
            }
            if (currentTexture != null && currentTexture.width == grid.x && currentTexture.height == grid.y &&
                currentTexture.depth == grid.z) return;
            DestroyTexture(ref previousTexture);
            DestroyTexture(ref currentTexture);
            previousTexture = CreateFlowTexture(grid.x, grid.y, grid.z, "WaterFlow_Previous");
            currentTexture = CreateFlowTexture(grid.x, grid.y, grid.z, "WaterFlow_Current");
        }

        /// <summary>RGBA16F 可在所有平台做硬體三線性過濾；流速最大約 0.25 m/s，半精度足夠。</summary>
        private static Texture3D CreateFlowTexture(int x, int y, int z, string name) =>
            new Texture3D(x, y, z, TextureFormat.RGBAHalf, false)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };

        private static void DestroyTexture(ref Texture3D texture)
        {
            if (texture == null) return;
            if (Application.isPlaying) Destroy(texture); else DestroyImmediate(texture);
            texture = null;
        }

        /// <summary>網格排列（x 最快、再 y、再 z）與 Texture3D 的像素順序相同，直接逐格轉半精度。</summary>
        private void Upload(Texture3D texture, NativeArray<float3> data)
        {
            if (texture == null || !data.IsCreated) return;
            using (UploadMarker.Auto())
            {
                for (var i = 0; i < data.Length; i++) uploadStaging[i] = new half4(new float4(data[i], 0f));
                texture.SetPixelData(uploadStaging, 0);
                texture.Apply(false, false);
            }
        }

        private void PublishGlobals()
        {
            if (!IsGlobalOwner || currentTexture == null) return;
            Shader.SetGlobalTexture(FlowPreviousId, previousTexture);
            Shader.SetGlobalTexture(FlowCurrentId, currentTexture);
            // w 分量：Min.w = 是否有效，Max.w = 時間內插比例。
            Shader.SetGlobalVector(FlowMinId, new Vector4(bounds.min.x, bounds.min.y, bounds.min.z, 1f));
            Shader.SetGlobalVector(FlowMaxId, new Vector4(bounds.max.x, bounds.max.y, bounds.max.z, blend));
            Shader.SetGlobalVector(FlowGridId, new Vector4(grid.x, grid.y, grid.z, 0f));
        }

        private static void PublishZero()
        {
            if (zeroTexture == null)
            {
                zeroTexture = CreateFlowTexture(1, 1, 1, "WaterFlow_Zero");
                zeroTexture.SetPixel(0, 0, 0, Color.clear);
                zeroTexture.Apply(false, false);
            }
            Shader.SetGlobalTexture(FlowPreviousId, zeroTexture);
            Shader.SetGlobalTexture(FlowCurrentId, zeroTexture);
            Shader.SetGlobalVector(FlowMinId, Vector4.zero);
            Shader.SetGlobalVector(FlowMaxId, Vector4.zero);
            Shader.SetGlobalVector(FlowGridId, Vector4.one);
        }

        private Vector3Int ClampedResolution() => new Vector3Int(
            Mathf.Clamp(resolution.x, 2, 64), Mathf.Clamp(resolution.y, 2, 64), Mathf.Clamp(resolution.z, 2, 64));

        private void Bake()
        {
            using (RebuildMarker.Auto())
            {
                // 來源的 Transform 與參數每次烘焙只讀一次（主執行緒），Job 內不碰 managed 物件。
                var count = 0;
                if (sources != null)
                    for (var s = 0; s < sources.Length; s++)
                        if (sources[s] != null) count++;
                if (!sourceData.IsCreated || sourceData.Length < count)
                {
                    if (sourceData.IsCreated) sourceData.Dispose();
                    sourceData = new NativeArray<FlowSourceData>(Mathf.Max(count, 1), Allocator.Persistent);
                }
                var write = 0;
                if (sources != null)
                    for (var s = 0; s < sources.Length; s++)
                        if (sources[s] != null) sourceData[write++] = sources[s].Capture();
                var obstacleCount = CaptureObstacles();

                new BakeJob
                {
                    Sources = sourceData,
                    SourceCount = count,
                    Obstacles = obstacleData,
                    ObstacleCount = obstacleCount,
                    ObstacleMargin = Mathf.Max(0.001f, obstacleMargin),
                    WakeLength = Mathf.Max(0f, wakeLength),
                    WakeStrength = Mathf.Clamp01(wakeStrength),
                    Min = bounds.min,
                    Max = bounds.max,
                    Grid = new int3(grid.x, grid.y, grid.z),
                    Fade = Mathf.Max(0.001f, boundaryFade),
                    MaxSpeed = Mathf.Max(0.001f, maxSpeed),
                    Output = current,
                }.Schedule(current.Length, 64).Complete();
            }
        }

        /// <summary>讀入與流場範圍（含遮蔽區）相交的衰減體快照，回傳數量。不配置 managed 記憶體。</summary>
        private int CaptureObstacles()
        {
            var all = WaterFlowObstacle.Active;
            var reach = new Bounds(bounds.center, bounds.size + Vector3.one * (2f * (wakeLength + obstacleMargin)));
            if (!obstacleData.IsCreated || obstacleData.Length < all.Count)
            {
                if (obstacleData.IsCreated) obstacleData.Dispose();
                obstacleData = new NativeArray<FlowObstacleData>(Mathf.Max(8, all.Count), Allocator.Persistent);
            }
            var count = 0;
            for (var i = 0; i < all.Count; i++)
            {
                if (all[i] == null || !all[i].isActiveAndEnabled) continue;
                var data = all[i].Capture();
                if (reach.SqrDistance(data.Center) > data.BoundingRadius * data.BoundingRadius) continue;
                obstacleData[count++] = data;
            }
            return count;
        }

        [BurstCompile]
        private struct BakeJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<FlowSourceData> Sources;
            public int SourceCount;
            [ReadOnly] public NativeArray<FlowObstacleData> Obstacles;
            public int ObstacleCount;
            public float ObstacleMargin, WakeLength, WakeStrength;
            public float3 Min, Max;
            public int3 Grid;
            public float Fade, MaxSpeed;
            [WriteOnly] public NativeArray<float3> Output;

            public void Execute(int index)
            {
                var x = index % Grid.x;
                var y = index / Grid.x % Grid.y;
                var z = index / (Grid.x * Grid.y);
                var p = Min + (Max - Min) * new float3(x / (float)(Grid.x - 1), y / (float)(Grid.y - 1), z / (float)(Grid.z - 1));
                var v = float3.zero;
                for (var s = 0; s < SourceCount; s++) v += Sources[s].Evaluate(p);
                // 各壁面只淡出法向分量：貼著壁面的切向流保留，不會穿牆。
                var near = math.min(p - Min, Max - p);
                v *= math.saturate(near / Fade);
                v *= ObstacleFactor(p, v);
                var length = math.length(v);
                Output[index] = length > MaxSpeed ? v * (MaxSpeed / length) : v;
            }

            /// <summary>
            /// 造景物造成的流速乘數：盒內為 0、表面外 ObstacleMargin 內平滑恢復；
            /// 下游遮蔽：沿本點流向往上游取樣，上游 WakeLength 內碰到盒子就衰減，越貼近物體越弱。
            /// 沒有衰減體時恰好為 1，既有結果不變。
            /// </summary>
            private float ObstacleFactor(float3 p, float3 v)
            {
                if (ObstacleCount == 0) return 1f;
                var factor = 1f;
                var speed = math.length(v);
                var direction = speed > 1e-5f ? v / speed : float3.zero;
                for (var o = 0; o < ObstacleCount; o++)
                {
                    var obstacle = Obstacles[o];
                    factor *= math.smoothstep(0f, ObstacleMargin, obstacle.Distance(p));
                    if (speed <= 1e-5f || WakeLength <= 0f) continue;
                    const int Steps = 6;
                    for (var k = 1; k <= Steps; k++)
                    {
                        var t = WakeLength * k / Steps;
                        if (obstacle.Distance(p - direction * t) > ObstacleMargin * 0.5f) continue;
                        factor *= math.lerp(WakeStrength, 1f, (t - WakeLength / Steps) / WakeLength);
                        break;
                    }
                }
                return factor;
            }
        }

        /// <summary>世界座標 → 世界流速（m/s）。缸外、停用或沒有水體時回傳零。</summary>
        public Vector3 SampleVelocity(Vector3 worldPosition)
        {
            if (!isActiveAndEnabled || water == null || !water.isActiveAndEnabled || !current.IsCreated) return Vector3.zero;
            return CreateSampler().Sample(worldPosition);
        }

        /// <summary>
        /// 目前網格的唯讀取樣器，可交給 Job。使用後必須以 <see cref="AddReader"/> 登記該 Job，
        /// 流場下一次烘焙或釋放前才會等它完成。流場停用時回傳無效的取樣器（取樣為零）。
        /// </summary>
        public FlowGridSampler CreateSampler()
        {
            if (!isActiveAndEnabled || water == null || !water.isActiveAndEnabled || !current.IsCreated) return default;
            return new FlowGridSampler
            {
                Previous = previous,
                Current = current,
                Min = bounds.min,
                Max = bounds.max,
                Grid = new int3(grid.x, grid.y, grid.z),
                Blend = blend,
                Valid = true,
            };
        }

        /// <summary>登記讀取網格的 Job；烘焙、重建與釋放前會先完成它。</summary>
        public void AddReader(JobHandle handle) => readers = JobHandle.CombineDependencies(readers, handle);

        /// <summary>跨系統共用入口；多缸依位置選取，沒有流場安全回傳零。</summary>
        public static Vector3 GetVelocity(Vector3 worldPosition)
        {
            var field = Find(worldPosition);
            return field != null ? field.SampleVelocity(worldPosition) : Vector3.zero;
        }

        /// <summary>找出包含此位置的啟用中流場；沒有時回傳 null。</summary>
        public static WaterFlowField Find(Vector3 worldPosition)
        {
            for (var i = active.Count - 1; i >= 0; i--)
                if (active[i] != null && active[i].WorldBounds.Contains(worldPosition))
                    return active[i];
            return null;
        }

        private void OnDrawGizmosSelected()
        {
            if (!drawVectors || !current.IsCreated) return;
            Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.7f);
            for (var z = 1; z < grid.z; z += 2)
            for (var y = 1; y < grid.y; y += 2)
            for (var x = 1; x < grid.x; x += 2)
            {
                var p = bounds.min + Vector3.Scale(bounds.size,
                    new Vector3(x / (float)(grid.x - 1), y / (float)(grid.y - 1), z / (float)(grid.z - 1)));
                Gizmos.DrawRay(p, SampleVelocity(p) * 0.4f);
            }
        }
    }

    /// <summary>
    /// 流場網格的唯讀取樣器：空間三線性、時間線性內插。純數學，主執行緒與 Burst Job 共用同一公式。
    /// 缸外或無效時回傳零。
    /// </summary>
    public struct FlowGridSampler
    {
        [ReadOnly] public NativeArray<float3> Previous;
        [ReadOnly] public NativeArray<float3> Current;
        public float3 Min, Max;
        public int3 Grid;
        public float Blend;
        public bool Valid;

        public float3 Sample(float3 position)
        {
            if (!Valid || math.any(position < Min) || math.any(position > Max)) return float3.zero;
            var p = (position - Min) / (Max - Min) * (float3)(Grid - 1);
            var cell = math.min((int3)math.floor(p), Grid - 2);
            var t = p - cell;
            return math.lerp(Trilinear(Previous, cell, t), Trilinear(Current, cell, t), Blend);
        }

        private int Index(int x, int y, int z) => x + Grid.x * (y + Grid.y * z);

        private float3 Trilinear(NativeArray<float3> data, int3 c, float3 t) =>
            math.lerp(
                math.lerp(math.lerp(data[Index(c.x, c.y, c.z)], data[Index(c.x + 1, c.y, c.z)], t.x),
                          math.lerp(data[Index(c.x, c.y + 1, c.z)], data[Index(c.x + 1, c.y + 1, c.z)], t.x), t.y),
                math.lerp(math.lerp(data[Index(c.x, c.y, c.z + 1)], data[Index(c.x + 1, c.y, c.z + 1)], t.x),
                          math.lerp(data[Index(c.x, c.y + 1, c.z + 1)], data[Index(c.x + 1, c.y + 1, c.z + 1)], t.x), t.y),
                t.z);
    }
}

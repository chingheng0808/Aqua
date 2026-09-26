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

        private static readonly List<WaterFlowField> active = new List<WaterFlowField>();
        private static readonly ProfilerMarker RebuildMarker = new ProfilerMarker("Aquarium.WaterFlow.Rebuild");
        private NativeArray<float3> previous;
        private NativeArray<float3> current;
        private NativeArray<FlowSourceData> sourceData;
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
            if (!active.Contains(this)) active.Add(this);
            RebuildImmediate();
        }

        private void OnDisable()
        {
            active.Remove(this);
            // domain reload 前也會呼叫；先等讀取中的 Job，再釋放原生記憶體。
            readers.Complete();
            readers = default;
            if (previous.IsCreated) previous.Dispose();
            if (current.IsCreated) current.Dispose();
            if (sourceData.IsCreated) sourceData.Dispose();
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
                Bake();
            }
            blend = Mathf.Clamp01(elapsed / interval);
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

                new BakeJob
                {
                    Sources = sourceData,
                    SourceCount = count,
                    Min = bounds.min,
                    Max = bounds.max,
                    Grid = new int3(grid.x, grid.y, grid.z),
                    Fade = Mathf.Max(0.001f, boundaryFade),
                    MaxSpeed = Mathf.Max(0.001f, maxSpeed),
                    Output = current,
                }.Schedule(current.Length, 64).Complete();
            }
        }

        [BurstCompile]
        private struct BakeJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<FlowSourceData> Sources;
            public int SourceCount;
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
                var length = math.length(v);
                Output[index] = length > MaxSpeed ? v * (MaxSpeed / length) : v;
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

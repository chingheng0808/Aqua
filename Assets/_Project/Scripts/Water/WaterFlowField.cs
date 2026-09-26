using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace Aquarium.Water
{
    /// <summary>全缸共用的低解析度 3D 速度網格；主執行緒取樣不配置記憶體。</summary>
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
        private Vector3[] previous;
        private Vector3[] current;
        private Bounds bounds;
        private Vector3Int grid;
        private float elapsed;
        private float blend = 1f;
        public WaterBody Water => water;
        public Bounds WorldBounds => water != null ? water.WorldBounds : default;
        public int CellCount => current != null ? current.Length : 0;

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

        private void OnDisable() => active.Remove(this);

        private void Update()
        {
            if (water == null || !water.isActiveAndEnabled) return;
            var wanted = ClampedResolution();
            if (current == null || grid != wanted || bounds != WorldBounds)
            {
                RebuildImmediate();
                return;
            }
            var interval = 1f / Mathf.Clamp(updatesPerSecond, 1f, 60f);
            elapsed += Time.deltaTime;
            if (elapsed >= interval)
            {
                elapsed %= interval;
                var swap = previous; previous = current; current = swap;
                Bake();
            }
            blend = Mathf.Clamp01(elapsed / interval);
        }

        /// <summary>設定改變或驗證時立即重建。一般播放以固定低頻更新並在時間上內插。</summary>
        public void RebuildImmediate()
        {
            if (water == null) return;
            grid = ClampedResolution();
            bounds = WorldBounds;
            var count = grid.x * grid.y * grid.z;
            if (current == null || current.Length != count)
            {
                current = new Vector3[count]; previous = new Vector3[count];
            }
            Bake();
            System.Array.Copy(current, previous, count);
            elapsed = 0f;
            blend = 1f;
        }

        private Vector3Int ClampedResolution() => new Vector3Int(
            Mathf.Clamp(resolution.x, 2, 64), Mathf.Clamp(resolution.y, 2, 64), Mathf.Clamp(resolution.z, 2, 64));

        private void Bake()
        {
            using (RebuildMarker.Auto())
            for (var z = 0; z < grid.z; z++)
            for (var y = 0; y < grid.y; y++)
            for (var x = 0; x < grid.x; x++)
            {
                var p = bounds.min + Vector3.Scale(bounds.size,
                    new Vector3(x / (float)(grid.x - 1), y / (float)(grid.y - 1), z / (float)(grid.z - 1)));
                var v = Vector3.zero;
                if (sources != null)
                    for (var s = 0; s < sources.Length; s++)
                        if (sources[s] != null) v += sources[s].EvaluateVelocity(p);
                var near = Vector3.Min(p - bounds.min, bounds.max - p);
                var fade = Mathf.Max(0.001f, boundaryFade);
                v = Vector3.Scale(v, new Vector3(Mathf.Clamp01(near.x / fade),
                    Mathf.Clamp01(near.y / fade), Mathf.Clamp01(near.z / fade)));
                current[Index(x, y, z)] = Vector3.ClampMagnitude(v, Mathf.Max(0.001f, maxSpeed));
            }
        }

        private int Index(int x, int y, int z) => x + grid.x * (y + grid.y * z);

        /// <summary>世界座標 → 世界流速（m/s）。缸外、停用或沒有水體時回傳零。</summary>
        public Vector3 SampleVelocity(Vector3 worldPosition)
        {
            if (!isActiveAndEnabled || water == null || !water.isActiveAndEnabled ||
                current == null || !bounds.Contains(worldPosition)) return Vector3.zero;
            var r = worldPosition - bounds.min;
            var p = new Vector3(r.x / bounds.size.x * (grid.x - 1), r.y / bounds.size.y * (grid.y - 1),
                r.z / bounds.size.z * (grid.z - 1));
            var x = Mathf.Min(Mathf.FloorToInt(p.x), grid.x - 2);
            var y = Mathf.Min(Mathf.FloorToInt(p.y), grid.y - 2);
            var z = Mathf.Min(Mathf.FloorToInt(p.z), grid.z - 2);
            var t = p - new Vector3(x, y, z);
            return Vector3.Lerp(Trilinear(previous, x, y, z, t), Trilinear(current, x, y, z, t), blend);
        }

        private Vector3 Trilinear(Vector3[] data, int x, int y, int z, Vector3 t) =>
            Vector3.Lerp(Vector3.Lerp(Vector3.Lerp(data[Index(x, y, z)], data[Index(x + 1, y, z)], t.x),
                                     Vector3.Lerp(data[Index(x, y + 1, z)], data[Index(x + 1, y + 1, z)], t.x), t.y),
                         Vector3.Lerp(Vector3.Lerp(data[Index(x, y, z + 1)], data[Index(x + 1, y, z + 1)], t.x),
                                     Vector3.Lerp(data[Index(x, y + 1, z + 1)], data[Index(x + 1, y + 1, z + 1)], t.x), t.y), t.z);

        /// <summary>跨系統共用入口；多缸依位置選取，沒有流場安全回傳零。</summary>
        public static Vector3 GetVelocity(Vector3 worldPosition)
        {
            for (var i = active.Count - 1; i >= 0; i--)
                if (active[i] != null && active[i].WorldBounds.Contains(worldPosition))
                    return active[i].SampleVelocity(worldPosition);
            return Vector3.zero;
        }

        private void OnDrawGizmosSelected()
        {
            if (!drawVectors || current == null) return;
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
}

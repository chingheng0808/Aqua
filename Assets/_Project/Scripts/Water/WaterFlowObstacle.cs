using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace Aquarium.Water
{
    /// <summary>
    /// 流場的衰減體（AQ-65）：本地座標中的旋轉盒，隨 Transform 移動、旋轉、縮放。
    /// 造景物（石頭、沉木枝段）掛上這個元件，WaterFlowField 每次烘焙時讀入快照，
    /// 讓盒內流速為零、表面附近與下游遮蔽區的流速變弱。只做衰減，不做繞流。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class WaterFlowObstacle : MonoBehaviour
    {
        [SerializeField] private Vector3 center;
        [SerializeField] private Vector3 size = Vector3.one;

        private static readonly List<WaterFlowObstacle> active = new List<WaterFlowObstacle>();
        public static IReadOnlyList<WaterFlowObstacle> Active => active;

        public void Configure(Vector3 localCenter, Vector3 localSize)
        {
            center = localCenter;
            size = localSize;
        }

        /// <summary>世界座標的盒子快照；主執行緒呼叫，Job 只讀快照。</summary>
        internal FlowObstacleData Capture()
        {
            var scale = transform.lossyScale;
            scale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            return new FlowObstacleData
            {
                Center = transform.TransformPoint(center),
                Rotation = transform.rotation,
                HalfSize = (float3)Vector3.Scale(Vector3.Max(size, Vector3.one * 0.001f), scale) * 0.5f,
            };
        }

        private void OnEnable()
        {
            if (!active.Contains(this)) active.Add(this);
        }

        private void OnDisable() => active.Remove(this);

        private void OnDrawGizmosSelected()
        {
            var data = Capture();
            var previous = Gizmos.matrix;
            Gizmos.color = new Color(0.2f, 0.6f, 1f, 0.8f);
            Gizmos.matrix = Matrix4x4.TRS(data.Center, data.Rotation, Vector3.one);
            Gizmos.DrawWireCube(Vector3.zero, data.HalfSize * 2f);
            Gizmos.matrix = previous;
        }
    }

    /// <summary>可放進 NativeArray、在 Burst Job 使用的旋轉盒。</summary>
    internal struct FlowObstacleData
    {
        public float3 Center;
        public quaternion Rotation;
        public float3 HalfSize;

        /// <summary>點到盒子表面的距離，盒內為 0。</summary>
        public float Distance(float3 point)
        {
            var local = math.mul(math.conjugate(Rotation), point - Center);
            return math.length(local - math.clamp(local, -HalfSize, HalfSize));
        }

        /// <summary>保守的世界範圍半徑（盒子外接球），用來略過離流場很遠的衰減體。</summary>
        public float BoundingRadius => math.length(HalfSize);
    }
}

using Unity.Mathematics;
using UnityEngine;

namespace Aquarium.Water
{
    public enum WaterFlowSourceKind { FilterOutlet, AirStone }

    /// <summary>視覺用射流／氣升流。方向使用世界座標，速度單位為公尺／秒。</summary>
    [DisallowMultipleComponent]
    public sealed class WaterFlowSource : MonoBehaviour
    {
        [SerializeField] private WaterFlowSourceKind kind;
        [Min(0f)] [SerializeField] private float speed = 0.12f;
        [Min(0.005f)] [SerializeField] private float radius = 0.045f;
        [Min(0.01f)] [SerializeField] private float reach = 0.65f;
        [Range(0f, 0.5f)] [SerializeField] private float spread = 0.18f;
        [Range(0f, 0.5f)] [SerializeField] private float returnFlow = 0.12f;

        public WaterFlowSourceKind Kind => kind;
        public float Speed => Mathf.Max(0f, speed);

        /// <summary>寫入原值；範圍限制統一在讀取端（Speed、Capture）處理，Inspector、YAML、反射寫入都適用。</summary>
        public void Configure(WaterFlowSourceKind sourceKind, float velocity, float width, float distance)
        {
            kind = sourceKind;
            speed = velocity;
            radius = width;
            reach = distance;
        }

        /// <summary>設定出水速度（AQ-114：過濾器等級）；流場下次烘焙時生效。</summary>
        public void SetSpeed(float velocity) => speed = Mathf.Max(0f, velocity);

        /// <summary>讀取目前的位置、方向與參數成快照；停用時速度為零。WaterFlowField 每次烘焙只讀一次。</summary>
        public FlowSourceData Capture() => new FlowSourceData
        {
            Position = transform.position,
            Axis = kind == WaterFlowSourceKind.AirStone ? Vector3.up : transform.forward,
            Speed = isActiveAndEnabled ? Speed : 0f,
            Radius = Mathf.Max(0.005f, radius),
            Reach = Mathf.Max(0.01f, reach),
            Spread = Mathf.Clamp(spread, 0f, 0.5f),
            ReturnFlow = Mathf.Clamp(returnFlow, 0f, 0.5f),
        };

        public Vector3 EvaluateVelocity(Vector3 position) => Capture().Evaluate(position);

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = kind == WaterFlowSourceKind.AirStone ? Color.cyan : Color.blue;
            Gizmos.DrawWireSphere(transform.position, radius);
            Gizmos.DrawRay(transform.position,
                (kind == WaterFlowSourceKind.AirStone ? Vector3.up : transform.forward) * reach);
        }
    }

    /// <summary>
    /// 流場來源的快照，純數學、可在 Burst Job 使用。方向為世界座標單位向量，速度單位公尺／秒。
    /// 射流沿軸前進並向外擴張，外圍有寬廣、較慢的反向外環模擬回流；不宣稱為不可壓縮流體解。
    /// </summary>
    public struct FlowSourceData
    {
        public float3 Position;
        public float3 Axis;
        public float Speed, Radius, Reach, Spread, ReturnFlow;

        public float3 Evaluate(float3 position)
        {
            if (Speed <= 0f) return float3.zero;
            var offset = position - Position;
            var axial = math.dot(offset, Axis);
            if (axial < 0f || axial > Reach) return float3.zero;
            var width = Radius + axial * Spread;
            var radial = offset - Axis * axial;
            var q = math.lengthsq(radial) / (width * width);
            var envelope = math.smoothstep(0f, 1f, axial / Radius) *
                           math.smoothstep(0f, 1f, (Reach - axial) / (Reach * 0.3f));
            var jet = math.exp(-2f * q);
            var returning = ReturnFlow * (1f - jet) * math.exp(-0.2f * q);
            return Axis * (Speed * envelope * (jet - returning));
        }
    }
}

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

        public void Configure(WaterFlowSourceKind sourceKind, float velocity, float width, float distance)
        {
            kind = sourceKind;
            speed = Mathf.Max(0f, velocity);
            radius = Mathf.Max(0.005f, width);
            reach = Mathf.Max(0.01f, distance);
        }

        public Vector3 EvaluateVelocity(Vector3 position)
        {
            if (!isActiveAndEnabled || Speed <= 0f) return Vector3.zero;
            var axis = kind == WaterFlowSourceKind.AirStone ? Vector3.up : transform.forward;
            var offset = position - transform.position;
            var axial = Vector3.Dot(offset, axis);
            var distance = Mathf.Max(0.01f, reach);
            if (axial < 0f || axial > distance) return Vector3.zero;
            var width = Mathf.Max(0.005f, radius) + axial * Mathf.Clamp(spread, 0f, 0.5f);
            var radial = offset - axis * axial;
            var q = radial.sqrMagnitude / (width * width);
            var envelope = Mathf.SmoothStep(0f, 1f, axial / Mathf.Max(radius, 0.005f)) *
                           Mathf.SmoothStep(0f, 1f, (distance - axial) / (distance * 0.3f));
            // 寬廣、較慢的反向外環模擬回流；不宣稱為不可壓縮流體解。
            var jet = Mathf.Exp(-2f * q);
            var returning = Mathf.Clamp(returnFlow, 0f, 0.5f) * (1f - jet) * Mathf.Exp(-0.2f * q);
            return axis * (Speed * envelope * (jet - returning));
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = kind == WaterFlowSourceKind.AirStone ? Color.cyan : Color.blue;
            Gizmos.DrawWireSphere(transform.position, radius);
            Gizmos.DrawRay(transform.position,
                (kind == WaterFlowSourceKind.AirStone ? Vector3.up : transform.forward) * reach);
        }
    }
}

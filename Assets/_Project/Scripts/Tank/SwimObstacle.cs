using Aquarium.Fish;
using UnityEngine;

namespace Aquarium.Tank
{
    public enum SwimObstacleShape { Sphere, Box }

    /// <summary>造景物迴避代理；主執行緒烘出世界座標數值，steering 不讀 Transform。</summary>
    [DisallowMultipleComponent]
    public sealed class SwimObstacle : MonoBehaviour
    {
        [SerializeField] private FishSchool school;
        [SerializeField] private SwimObstacleShape shape;
        [SerializeField] private Vector3 center;
        [Min(0.001f)] [SerializeField] private float radius = 0.5f;
        [SerializeField] private Vector3 size = Vector3.one;
        internal FishSchool School => school;

        public void Configure(FishSchool target, SwimObstacleShape geometry)
        {
            if (school != null) school.UnregisterObstacle(this);
            school = target;
            shape = geometry;
            if (isActiveAndEnabled && school != null) school.RegisterObstacle(this);
        }

        internal FishObstacleData Bake()
        {
            var scale = transform.lossyScale;
            scale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            return new FishObstacleData
            {
                Shape = (int)shape,
                Center = transform.TransformPoint(center),
                Rotation = transform.rotation,
                HalfSize = Vector3.Scale(Vector3.Max(size, Vector3.one * .001f), scale) * .5f,
                Radius = Mathf.Max(.001f, radius) * Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z)),
            };
        }

        private void OnEnable()
        {
            if (school == null) school = FishSchool.Active;
            if (school != null) school.RegisterObstacle(this);
        }
        private void OnDisable() { if (school != null) school.UnregisterObstacle(this); }
        private void OnDrawGizmosSelected()
        {
            var data = Bake();
            Gizmos.color = new Color(1f, .45f, .1f);
            if (shape == SwimObstacleShape.Sphere) Gizmos.DrawWireSphere(data.Center, data.Radius);
            else
            {
                var previous = Gizmos.matrix;
                Gizmos.matrix = Matrix4x4.TRS(data.Center, data.Rotation, Vector3.one);
                Gizmos.DrawWireCube(Vector3.zero, data.HalfSize * 2f);
                Gizmos.matrix = previous;
            }
        }
    }

    /// <summary>可直接放進 NativeArray 的球／旋轉盒資料。</summary>
    internal struct FishObstacleData
    {
        public int Shape;
        public Vector3 Center;
        public Quaternion Rotation;
        public Vector3 HalfSize;
        public float Radius;

        // 球／OBB 的有號距離及外法線，內部為負值。
        internal float Distance(Vector3 point, out Vector3 normal)
        {
            if (Shape == 0)
            {
                var offset = point - Center;
                var distance = offset.magnitude;
                normal = distance > 1e-6f ? offset / distance : Vector3.right;
                return distance - Radius;
            }
            var local = Quaternion.Inverse(Rotation) * (point - Center);
            var closest = new Vector3(Mathf.Clamp(local.x, -HalfSize.x, HalfSize.x),
                Mathf.Clamp(local.y, -HalfSize.y, HalfSize.y), Mathf.Clamp(local.z, -HalfSize.z, HalfSize.z));
            var delta = local - closest;
            if (delta.sqrMagnitude > 1e-12f)
            {
                normal = Rotation * delta.normalized;
                return delta.magnitude;
            }
            var gap = HalfSize - new Vector3(Mathf.Abs(local.x), Mathf.Abs(local.y), Mathf.Abs(local.z));
            var axis = gap.x < gap.y ? 0 : 1;
            if (gap.z < gap[axis]) axis = 2;
            var outward = Vector3.zero;
            outward[axis] = local[axis] >= 0f ? 1f : -1f;
            normal = Rotation * outward;
            return -gap[axis];
        }
    }
}

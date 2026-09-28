using Aquarium.Aquascape;
using Aquarium.Fish;
using Unity.Mathematics;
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
        [Tooltip("同一組的避障盒只給魚一份推力（AQ-102）；留空時自動取父層的造景物，沒有就自成一組")]
        [SerializeField] private Object group;
        internal FishSchool School => school;

        /// <summary>
        /// 群組的擁有者（AQ-102）：沉木由多個小避障盒組成，魚靠近時不能同時受到每個盒子各一份推力。
        /// 明確指定的優先，其次是父層的 HardscapeObject，都沒有時以自己為一組。
        /// </summary>
        internal Object GroupOwner
        {
            get
            {
                if (group != null) return group;
                var hardscape = GetComponentInParent<HardscapeObject>();
                return hardscape != null ? hardscape : this;
            }
        }

        /// <summary>把這個避障盒與其他共用同一個擁有者的盒子歸為一組（AQ-102）。</summary>
        public void SetGroup(Object owner) => group = owner;

        public void Configure(FishSchool target, SwimObstacleShape geometry)
        {
            if (school != null) school.UnregisterObstacle(this);
            school = target;
            shape = geometry;
            if (isActiveAndEnabled && school != null) school.RegisterObstacle(this);
        }

        /// <summary>設定為本地座標中的盒子（造景物的避障代理，AQ-64）；尺寸會再乘上物件縮放。</summary>
        public void ConfigureBox(FishSchool target, Vector3 localCenter, Vector3 localSize)
        {
            center = localCenter;
            size = localSize;
            Configure(target, SwimObstacleShape.Box);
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
                HalfSize = (float3)Vector3.Scale(Vector3.Max(size, Vector3.one * .001f), scale) * .5f,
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

    /// <summary>可直接放進 NativeArray、在 Burst Job 中使用的球／旋轉盒資料。</summary>
    internal struct FishObstacleData
    {
        public int Shape;
        public float3 Center;
        public quaternion Rotation;
        public float3 HalfSize;
        public float Radius;
        /// <summary>群組索引（AQ-102），由 FishSchool 烘焙時填入；同組的資料在陣列中相鄰。</summary>
        public int Group;

        // 球／OBB 的有號距離及外法線，內部為負值。
        internal float Distance(float3 point, out float3 normal)
        {
            if (Shape == 0)
            {
                var offset = point - Center;
                var distance = math.length(offset);
                normal = distance > 1e-6f ? offset / distance : new float3(1f, 0f, 0f);
                return distance - Radius;
            }
            var local = math.mul(math.inverse(Rotation), point - Center);
            var closest = math.clamp(local, -HalfSize, HalfSize);
            var delta = local - closest;
            if (math.lengthsq(delta) > 1e-12f)
            {
                normal = math.mul(Rotation, math.normalize(delta));
                return math.length(delta);
            }
            var gap = HalfSize - math.abs(local);
            var axis = gap.x < gap.y ? 0 : 1;
            if (gap.z < gap[axis]) axis = 2;
            var outward = float3.zero;
            outward[axis] = local[axis] >= 0f ? 1f : -1f;
            normal = math.mul(Rotation, outward);
            return -gap[axis];
        }
    }
}

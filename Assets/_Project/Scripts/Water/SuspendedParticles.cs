using UnityEngine;

namespace Aquarium.Water
{
    /// <summary>少量微粒，以固定容量網格渲染；明暗交由實際 URP 光照及陰影決定。</summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class SuspendedParticles : MonoBehaviour
    {
        [SerializeField] private WaterFlowField flow;
        [SerializeField] private Material material;
        [Range(16, 512)] [SerializeField] private int count = 160;
        [SerializeField] private Vector2 diameterRange = new Vector2(0.0004f, 0.001f);
        [Min(0f)] [SerializeField] private float settlingSpeed = 0.0008f;
        [SerializeField] private int seed = 418;
        [Tooltip("完全受光時的最大不透明度；實際可見度再乘上燈光亮度")]
        [Range(0f, 1f)] [SerializeField] private float opacity = 0.5f;
        [Tooltip("靠近水體邊界時淡出的距離（公尺），避免越界循環時突然出現")]
        [Min(0.001f)] [SerializeField] private float edgeFade = 0.015f;
        [SerializeField] private Color tint = new Color(0.78f, 0.87f, 0.82f);
        private Vector3[] positions;
        private float[] diameters;
        private WaterParticleBatch batch;
        public int Count => positions != null ? positions.Length : 0;

        /// <summary>水的混濁程度（0～1，AQ-111）：越混濁微粒越明顯。</summary>
        public float Turbidity { get; set; }

        public void Configure(WaterFlowField field, Material particleMaterial) { flow = field; material = particleMaterial; }
        private void OnEnable() => Initialize();
        private void OnDisable() { batch?.Dispose(); batch = null; positions = null; }

        private void Initialize()
        {
            if (flow == null || flow.Water == null || material == null) return;
            var capacity = Mathf.Clamp(count, 16, 512);
            positions = new Vector3[capacity]; diameters = new float[capacity];
            batch = new WaterParticleBatch(gameObject, capacity, material);
            var random = new System.Random(seed);
            var bounds = flow.WorldBounds;
            for (var i = 0; i < capacity; i++)
            {
                positions[i] = bounds.min + Vector3.Scale(bounds.size,
                    new Vector3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble()));
                var small = Mathf.Clamp(diameterRange.x, 0.0001f, 0.003f);
                diameters[i] = Mathf.Lerp(small, Mathf.Clamp(diameterRange.y, small, 0.003f), (float)random.NextDouble());
            }
        }

        internal static Vector3 Wrap(Vector3 p, Bounds b) => b.min + new Vector3(
            Mathf.Repeat(p.x - b.min.x, b.size.x), Mathf.Repeat(p.y - b.min.y, b.size.y), Mathf.Repeat(p.z - b.min.z, b.size.z));

        private void Update()
        {
            if (batch == null) Initialize();
            if (batch == null || flow == null || flow.Water == null) return;
            var bounds = flow.WorldBounds;
            var dt = Mathf.Min(Time.deltaTime, 0.1f);
            var fade = Mathf.Max(0.001f, edgeFade);
            batch.Begin();
            // 每幀建立一次取樣器，逐顆取樣只剩純數學，不再重複檢查元件狀態。
            var sampler = flow.CreateSampler();
            for (var i = 0; i < positions.Length; i++)
            {
                // 中點取樣比前向 Euler 在彎曲流線上更穩定，不新增暫存集合。
                var midpoint = positions[i] + (Vector3)sampler.Sample(positions[i]) * (dt * 0.5f);
                positions[i] = Wrap(positions[i] + ((Vector3)sampler.Sample(midpoint) - Vector3.up * Mathf.Max(0f, settlingSpeed)) * dt, bounds);
                var p = positions[i];
                var near = Vector3.Min(p - bounds.min, bounds.max - p);
                var murk = Mathf.Clamp01(Turbidity);
                var alpha = Mathf.Clamp01(Mathf.Clamp01(Mathf.Min(near.x, Mathf.Min(near.y, near.z)) / fade) * opacity * (1f + 1.5f * murk));
                batch.Set(i, p, diameters[i] * (1f + 0.8f * murk), new Color(tint.r, tint.g, tint.b, alpha));
            }
            batch.Upload(bounds);
        }
    }
}

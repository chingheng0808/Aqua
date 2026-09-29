using UnityEngine;

namespace Aquarium.Water
{
    /// <summary>
    /// 翻土揚起的細砂（AQ-98）：鼠魚用吻部翻動底砂時，從吻部附近噴出少量細砂，短暫懸浮後沉回底砂。
    /// 與懸浮微粒共用 <see cref="WaterParticleBatch"/> 與材質，只是壽命短、顏色偏底砂的棕色。
    /// 固定容量的環狀緩衝區，發射不配置記憶體；超過容量時覆蓋最舊的顆粒。
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class SandPuffs : MonoBehaviour
    {
        [SerializeField] private Material material;
        [Range(16, 512)] [SerializeField] private int capacity = 192;
        [SerializeField] private Vector2 diameterRange = new Vector2(0.0005f, 0.0012f);
        [Tooltip("每顆細砂的壽命範圍（秒）")]
        [SerializeField] private Vector2 lifetime = new Vector2(1.5f, 3.5f);
        [Tooltip("噴出時的速度範圍（公尺／秒）")]
        [SerializeField] private Vector2 launchSpeed = new Vector2(0.01f, 0.03f);
        [Tooltip("沉降加速度（公尺／秒²）：水的阻力大，細砂很快就慢下來並往下沉")]
        [Min(0f)] [SerializeField] private float settling = 0.012f;
        [Tooltip("速度的阻尼（每秒）")]
        [Min(0f)] [SerializeField] private float drag = 2.5f;
        [SerializeField] private Color tint = new Color(0.36f, 0.28f, 0.2f);
        [Range(0f, 1f)] [SerializeField] private float opacity = 0.75f;

        /// <summary>目前啟用中的實例；FishSchool 翻土時以此發射，場景沒有就不發射。</summary>
        public static SandPuffs Active { get; private set; }

        private Vector3[] positions;
        private Vector3[] velocities;
        private float[] ages;
        private float[] lives;
        private float[] diameters;
        private int next;
        private int emitted;
        private uint random = 0x9E3779B9u;
        private WaterParticleBatch batch;

        /// <summary>累計發射的顆粒數，驗證用。</summary>
        public int EmittedCount => emitted;

        public void Configure(Material particleMaterial) => material = particleMaterial;

        private void OnEnable()
        {
            Active = this;
            Initialize();
        }

        private void OnDisable()
        {
            if (Active == this) Active = null;
            batch?.Dispose();
            batch = null;
            positions = null;
        }

        private void Initialize()
        {
            if (material == null) return;
            var count = Mathf.Clamp(capacity, 16, 512);
            positions = new Vector3[count];
            velocities = new Vector3[count];
            ages = new float[count];
            lives = new float[count];
            diameters = new float[count];
            for (var i = 0; i < count; i++) ages[i] = lives[i] = 1f; // 全部從「已結束」開始
            batch = new WaterParticleBatch(gameObject, count, material);
        }

        /// <summary>從 origin 噴出 count 顆細砂，方向以 up 為主、往四周散開。</summary>
        public void Emit(Vector3 origin, int count)
        {
            if (positions == null) Initialize();
            if (positions == null) return;
            for (var n = 0; n < count; n++)
            {
                var i = next;
                next = (next + 1) % positions.Length;
                var angle = Next() * Mathf.PI * 2f;
                var spread = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (0.6f * Next());
                var direction = (Vector3.up + spread).normalized;
                positions[i] = origin + spread * 0.004f;
                velocities[i] = direction * Mathf.Lerp(launchSpeed.x, launchSpeed.y, Next());
                ages[i] = 0f;
                lives[i] = Mathf.Lerp(lifetime.x, Mathf.Max(lifetime.x, lifetime.y), Next());
                diameters[i] = Mathf.Lerp(diameterRange.x, Mathf.Max(diameterRange.x, diameterRange.y), Next());
                emitted++;
            }
        }

        private float Next()
        {
            random ^= random << 13;
            random ^= random >> 17;
            random ^= random << 5;
            return (random >> 8) * (1f / 16777216f);
        }

        private void Update()
        {
            if (batch == null) Initialize();
            if (batch == null) return;
            var dt = Mathf.Min(Time.deltaTime, 0.1f);
            var damping = Mathf.Exp(-drag * dt);
            var bounds = new Bounds(transform.position, Vector3.zero);
            batch.Begin();
            for (var i = 0; i < positions.Length; i++)
            {
                if (ages[i] >= lives[i])
                {
                    batch.Set(i, positions[i], 0f, Color.clear);
                    continue;
                }
                ages[i] += dt;
                velocities[i] = velocities[i] * damping + Vector3.down * (settling * dt);
                positions[i] += velocities[i] * dt;
                bounds.Encapsulate(positions[i]);
                // 快速浮現、緩慢淡出。
                var t = ages[i] / lives[i];
                var alpha = Mathf.Clamp01(t * 8f) * (1f - t) * opacity;
                batch.Set(i, positions[i], diameters[i], new Color(tint.r, tint.g, tint.b, alpha));
            }
            batch.Upload(bounds);
        }
    }
}

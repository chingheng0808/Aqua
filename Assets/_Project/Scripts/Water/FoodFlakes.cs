using UnityEngine;

namespace Aquarium.Water
{
    /// <summary>
    /// 餵食的飼料（AQ-115）：薄片撒在水面，先漂浮並隨水面輕微漂移，之後吸飽水慢慢往下沉、淡出。
    /// 與懸浮微粒共用 <see cref="WaterParticleBatch"/> 與材質；固定容量的環狀緩衝區，撒飼料不配置記憶體。
    /// 魚的進食行為另開 issue，這裡只有畫面。
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class FoodFlakes : MonoBehaviour
    {
        [SerializeField] private Material material;
        [Range(16, 256)] [SerializeField] private int capacity = 96;
        [SerializeField] private Vector2 diameterRange = new Vector2(0.002f, 0.0045f);
        [Tooltip("撒在水面上的範圍半徑（公尺）")]
        [Min(0.005f)] [SerializeField] private float spread = 0.04f;
        [Tooltip("在水面漂浮的時間範圍（秒）")]
        [SerializeField] private Vector2 floatTime = new Vector2(3f, 7f);
        [Tooltip("下沉速度（公尺／秒）")]
        [Min(0f)] [SerializeField] private float sinkSpeed = 0.012f;
        [Tooltip("開始下沉後多久淡出（秒）")]
        [Min(0.1f)] [SerializeField] private float fadeTime = 6f;
        [SerializeField] private Color tint = new Color(0.62f, 0.38f, 0.18f);
        [Range(0f, 1f)] [SerializeField] private float opacity = 0.95f;

        // 執行期狀態不序列化：Play 前的 domain reload 會把 null 陣列還原成空陣列，Initialize 就不會重建。
        [System.NonSerialized] private Vector3[] positions;
        [System.NonSerialized] private Vector3[] drift;
        [System.NonSerialized] private float[] ages;
        [System.NonSerialized] private float[] floats;
        [System.NonSerialized] private float[] diameters;
        [System.NonSerialized] private bool[] alive;
        private int next;
        private int emitted;
        private uint random = 0x2545F491u;
        private WaterParticleBatch batch;

        /// <summary>目前啟用中的實例；餵食時以此撒飼料，場景沒有就不顯示。</summary>
        public static FoodFlakes Active { get; private set; }

        /// <summary>累計撒下的薄片數，驗證用。</summary>
        public int EmittedCount => emitted;

        /// <summary>目前還看得見的薄片數，驗證用。</summary>
        public int AliveCount
        {
            get
            {
                if (alive == null) return 0;
                var n = 0;
                foreach (var a in alive) if (a) n++;
                return n;
            }
        }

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
            if (material == null || (positions != null && positions.Length > 0)) return;
            var count = Mathf.Clamp(capacity, 16, 256);
            positions = new Vector3[count];
            drift = new Vector3[count];
            ages = new float[count];
            floats = new float[count];
            diameters = new float[count];
            alive = new bool[count];
            batch = new WaterParticleBatch(gameObject, count, material);
        }

        /// <summary>在 center 的正上方水面撒 count 片飼料（center 的高度不使用）。</summary>
        public void Emit(Vector3 center, int count)
        {
            if (positions == null) Initialize();
            if (positions == null) return;
            var surface = WaterBody.TryGetActive(out var water) ? water.max.y - 0.002f : center.y;
            for (var n = 0; n < count; n++)
            {
                var i = next;
                next = (next + 1) % positions.Length;
                var angle = Next() * Mathf.PI * 2f;
                var radius = Mathf.Sqrt(Next()) * spread;
                positions[i] = new Vector3(center.x + Mathf.Cos(angle) * radius, surface, center.z + Mathf.Sin(angle) * radius);
                drift[i] = new Vector3(Next() - 0.5f, 0f, Next() - 0.5f) * 0.006f;
                ages[i] = 0f;
                floats[i] = Mathf.Lerp(floatTime.x, Mathf.Max(floatTime.x, floatTime.y), Next());
                diameters[i] = Mathf.Lerp(diameterRange.x, Mathf.Max(diameterRange.x, diameterRange.y), Next());
                alive[i] = true;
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

        private void Update() => Step(Mathf.Min(Time.deltaTime, 0.1f));

        /// <summary>推進 dt 秒（驗證以固定步長直接呼叫）。</summary>
        public void Step(float dt)
        {
            if (batch == null) Initialize();
            if (batch == null) return;
            var bounds = new Bounds(transform.position, Vector3.zero);
            var hasBounds = WaterBody.TryGetActive(out var water);
            batch.Begin();
            for (var i = 0; i < positions.Length; i++)
            {
                if (!alive[i])
                {
                    batch.Set(i, positions[i], 0f, Color.clear);
                    continue;
                }
                ages[i] += dt;
                var sinking = Mathf.Max(0f, ages[i] - floats[i]);
                positions[i] += drift[i] * dt;
                if (sinking > 0f) positions[i].y -= sinkSpeed * dt;
                if (hasBounds) positions[i] = Vector3.Max(water.min, Vector3.Min(water.max, positions[i]));
                var alpha = opacity * (1f - Mathf.Clamp01(sinking / fadeTime));
                if (alpha <= 0f) alive[i] = false;
                bounds.Encapsulate(positions[i]);
                batch.Set(i, positions[i], diameters[i], new Color(tint.r, tint.g, tint.b, alpha));
            }
            batch.Upload(bounds);
        }
    }
}

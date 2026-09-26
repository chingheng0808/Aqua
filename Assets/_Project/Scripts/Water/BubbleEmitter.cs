using UnityEngine;

namespace Aquarium.Water
{
    /// <summary>固定容量氣泡池。中心跟水流漂移，擺動是位置偏移，避免累積假性側向漂移。</summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class BubbleEmitter : MonoBehaviour
    {
        [SerializeField] private WaterFlowField flow;
        [SerializeField] private WaterFlowSource source;
        [SerializeField] private Material material;
        [Range(8, 512)] [SerializeField] private int capacity = 128;
        [Min(0f)] [SerializeField] private float bubblesPerSecond = 18f;
        [SerializeField] private Vector2 diameterRange = new Vector2(0.0015f, 0.006f);
        [Min(0f)] [SerializeField] private float emissionRadius = 0.016f;
        [Min(0.01f)] [SerializeField] private float popDuration = 0.14f;
        [Tooltip("破裂圓環淡出時擴張到原直徑的倍數")]
        [Min(1f)] [SerializeField] private float popExpansion = 3f;
        [SerializeField] private int seed = 417;

        [Header("外觀與運動")]
        [Tooltip("上升中氣泡的不透明度")]
        [Range(0f, 1f)] [SerializeField] private float opacity = 0.65f;
        [SerializeField] private Color tint = new Color(0.68f, 0.86f, 0.94f);
        [Tooltip("超過此直徑（公尺）才逐漸加入橫向擺動；到直徑上限時為最大幅度")]
        [Min(0f)] [SerializeField] private float wobbleStartDiameter = 0.0025f;
        [Tooltip("最大直徑氣泡的橫向擺動幅度（公尺）")]
        [Min(0f)] [SerializeField] private float wobbleAmplitude = 0.008f;
        [Tooltip("氣泡中心與缸壁保持的最小距離（公尺）")]
        [Min(0f)] [SerializeField] private float wallMargin = 0.012f;
        [Tooltip("未抵達水面的氣泡存活上限（秒）")]
        [Min(1f)] [SerializeField] private float maxLifetime = 20f;
        private Bubble[] bubbles;
        private WaterParticleBatch batch;
        private System.Random random;
        private float emission;
        public int ActiveCount { get; private set; }
        public int TotalPopped { get; private set; }

        internal struct Bubble
        {
            public Vector3 Position;
            public float Diameter, Age, Phase, PopAge;
            public bool Alive, Popping;
        }

        /// <summary>靜態模擬用的調整值；驗證以同一組數值重現。</summary>
        internal struct Tuning
        {
            public float PopDuration, MaxLifetime, WallMargin;
            public float WobbleStartDiameter, WobbleFullDiameter, WobbleAmplitude;
        }

        private Tuning CurrentTuning => new Tuning
        {
            PopDuration = Mathf.Max(0.01f, popDuration),
            MaxLifetime = Mathf.Max(1f, maxLifetime),
            WallMargin = Mathf.Max(0f, wallMargin),
            WobbleStartDiameter = Mathf.Max(0f, wobbleStartDiameter),
            WobbleFullDiameter = Mathf.Max(wobbleStartDiameter + 0.0001f, diameterRange.y),
            WobbleAmplitude = Mathf.Max(0f, wobbleAmplitude),
        };

        public void Configure(WaterFlowField field, WaterFlowSource emitter, Material bubbleMaterial)
        {
            flow = field; source = emitter; material = bubbleMaterial;
        }

        private void OnEnable() => Initialize();
        private void OnDisable() { batch?.Dispose(); batch = null; bubbles = null; }

        private void Initialize()
        {
            if (material == null || flow == null || source == null) return;
            bubbles = new Bubble[Mathf.Clamp(capacity, 8, 512)];
            batch = new WaterParticleBatch(gameObject, bubbles.Length, material);
            random = new System.Random(seed);
            emission = 0f; ActiveCount = 0; TotalPopped = 0;
        }

        private void Update()
        {
            if (batch == null) Initialize();
            if (batch == null || flow == null || flow.Water == null) return;
            Simulate(Mathf.Min(Time.deltaTime, 0.1f));
        }

        /// <summary>視覺浮速近似，大泡較快；輸入是直徑公尺，輸出公尺／秒。</summary>
        public static float RiseSpeed(float diameter) => Mathf.Clamp(0.045f + 2.2f * Mathf.Sqrt(Mathf.Max(0f, diameter)), 0.045f, 0.3f);

        internal static Vector3 Wobble(float diameter, float age, float phase, in Tuning tuning)
        {
            var strength = Mathf.InverseLerp(tuning.WobbleStartDiameter, tuning.WobbleFullDiameter, diameter) *
                           tuning.WobbleAmplitude;
            return new Vector3(Mathf.Sin(age * 13f + phase), 0f, Mathf.Cos(age * 10f + phase)) * strength;
        }

        internal static bool Advance(ref Bubble bubble, Vector3 velocity, Bounds bounds, float dt, in Tuning tuning)
        {
            if (!bubble.Alive) return false;
            if (bubble.Popping)
            {
                bubble.PopAge += dt;
                if (bubble.PopAge >= tuning.PopDuration) bubble.Alive = false;
                return false;
            }
            bubble.Age += dt;
            bubble.Position += (velocity + Vector3.up * RiseSpeed(bubble.Diameter)) * dt;
            bubble.Position.x = Mathf.Clamp(bubble.Position.x, bounds.min.x + tuning.WallMargin, bounds.max.x - tuning.WallMargin);
            bubble.Position.z = Mathf.Clamp(bubble.Position.z, bounds.min.z + tuning.WallMargin, bounds.max.z - tuning.WallMargin);
            if (bubble.Position.y + bubble.Diameter * 0.5f >= bounds.max.y)
            {
                bubble.Position += Wobble(bubble.Diameter, bubble.Age, bubble.Phase, tuning);
                bubble.Position.y = bounds.max.y + 0.0005f;
                bubble.Popping = true;
                return true;
            }
            if (bubble.Age > tuning.MaxLifetime || bubble.Position.y < bounds.min.y) bubble.Alive = false;
            return false;
        }

        private void Simulate(float dt)
        {
            var bounds = flow.WorldBounds;
            var tuning = CurrentTuning;
            var canEmit = source != null && source.isActiveAndEnabled && source.Speed > 0f &&
                          flow.isActiveAndEnabled && flow.Water.isActiveAndEnabled && bounds.Contains(source.transform.position);
            emission = canEmit ? Mathf.Min(emission + Mathf.Max(0f, bubblesPerSecond) * dt, bubbles.Length) : 0f;
            ActiveCount = 0;
            batch.Begin();
            // 每幀建立一次取樣器，逐顆取樣只剩純數學，不再重複檢查元件狀態。
            var sampler = flow.CreateSampler();
            for (var i = 0; i < bubbles.Length; i++)
            {
                ref var b = ref bubbles[i];
                if (!b.Alive && emission >= 1f)
                {
                    emission -= 1f;
                    var angle = (float)random.NextDouble() * Mathf.PI * 2f;
                    var radius = Mathf.Sqrt((float)random.NextDouble()) * Mathf.Max(0f, emissionRadius);
                    var minDiameter = Mathf.Clamp(diameterRange.x, 0.0005f, 0.015f);
                    var maxDiameter = Mathf.Clamp(diameterRange.y, minDiameter, 0.015f);
                    b = new Bubble { Alive = true,
                        Position = bounds.ClosestPoint(source.transform.position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius),
                        Diameter = Mathf.Lerp(minDiameter, maxDiameter, Mathf.Pow((float)random.NextDouble(), 1.7f)), Phase = angle };
                }
                if (Advance(ref b, (Vector3)sampler.Sample(b.Position), bounds, dt, tuning)) TotalPopped++;
                // 空槽與破裂完的氣泡以零尺寸退化成點，GPU 不必光柵化透明四邊形。
                var popProgress = b.PopAge / tuning.PopDuration;
                var alpha = b.Popping ? 1f - popProgress : opacity;
                var position = b.Position + (b.Popping ? Vector3.zero : Wobble(b.Diameter, b.Age, b.Phase, tuning));
                var diameter = !b.Alive ? 0f : b.Diameter * (b.Popping ? Mathf.Lerp(1f, popExpansion, popProgress) : 1f);
                batch.Set(i, position, diameter, new Color(tint.r, tint.g, tint.b, alpha), b.Popping);
                if (b.Alive) ActiveCount++;
            }
            batch.Upload(bounds);
        }
    }
}

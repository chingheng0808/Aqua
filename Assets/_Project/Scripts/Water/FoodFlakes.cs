using Aquarium.Tank;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Aquarium.Water
{
    /// <summary>
    /// 餵食的飼料（AQ-115）：薄片撒在水面，先漂浮並隨水面輕微漂移，之後吸飽水慢慢往下沉。
    /// 沉到底砂上停留一段時間後淡出（AQ-121），讓鼠魚有東西可以在底砂上吃；魚吃掉的薄片立即消失。
    /// 與懸浮微粒共用 <see cref="WaterParticleBatch"/> 與材質；固定容量的環狀緩衝區，撒飼料不配置記憶體。
    /// 從飼料罐倒出的薄片（<see cref="EmitFalling"/>）先在空中受重力與空氣阻力落下，碰到水面才開始漂浮；空中的薄片魚吃不到。
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class FoodFlakes : MonoBehaviour
    {
        [SerializeField] private Material material;
        [Range(16, 256)] [SerializeField] private int capacity = 96;
        [Tooltip("薄片直徑範圍（公尺）：真實的薄片飼料約 4～7 mm，太小從正面看不出來")]
        [SerializeField] private Vector2 diameterRange = new Vector2(0.004f, 0.007f);
        [Tooltip("撒在水面上的範圍半徑（公尺）")]
        [Min(0.005f)] [SerializeField] private float spread = 0.04f;
        [Tooltip("在水面漂浮的時間範圍（秒）：薄片飼料會漂一陣子，魚游上來吃；吃不完的才吸水下沉給底棲魚")]
        [SerializeField] private Vector2 floatTime = new Vector2(20f, 40f);
        [Tooltip("下沉速度（公尺／秒）")]
        [Min(0f)] [SerializeField] private float sinkSpeed = 0.012f;
        [Tooltip("沉到底砂後停留多久才開始淡出（秒）")]
        [Min(0f)] [SerializeField] private float restTime = 20f;
        [Tooltip("淡出所需的時間（秒）")]
        [Min(0.1f)] [SerializeField] private float fadeTime = 4f;
        [Tooltip("沒有碰到底砂時，撒下後最多多久開始淡出（秒）")]
        [Min(1f)] [SerializeField] private float maxLifetime = 70f;
        [Tooltip("底砂高度場；留空時以水體底部為底")]
        [SerializeField] private SubstrateHeightfield substrate;
        [Tooltip("空中薄片的空氣阻力（每秒衰減率）：薄片很輕，終端落速約 g ÷ 阻力（25 → 約 0.4 m/s，看得到飄落）")]
        [Min(0f)] [SerializeField] private float airDrag = 25f;
        [SerializeField] private Color tint = new Color(0.62f, 0.38f, 0.18f);
        [Range(0f, 1f)] [SerializeField] private float opacity = 0.95f;

        // 執行期狀態不序列化：Play 前的 domain reload 會把 null 陣列還原成空陣列，Initialize 就不會重建。
        [System.NonSerialized] private Vector3[] positions;
        [System.NonSerialized] private Vector3[] drift;
        [System.NonSerialized] private float[] ages;
        [System.NonSerialized] private float[] floats;
        [System.NonSerialized] private float[] diameters;
        [System.NonSerialized] private bool[] alive;
        /// <summary>沉到底砂時的年齡；還沒沉底為負值。</summary>
        [System.NonSerialized] private float[] restedAt;
        /// <summary>還在空中落下的薄片與其速度（倒飼料）。</summary>
        [System.NonSerialized] private bool[] airborne;
        [System.NonSerialized] private Vector3[] velocities;
        private int next;
        private int emitted;
        private int eaten;
        private bool hasWaterOverride;
        private Bounds waterOverride;
        private uint random = 0x2545F491u;
        private WaterParticleBatch batch;

        /// <summary>目前啟用中的實例；餵食時以此撒飼料，場景沒有就不顯示。</summary>
        public static FoodFlakes Active { get; private set; }

        /// <summary>累計撒下的薄片數，驗證用。</summary>
        public int EmittedCount => emitted;

        /// <summary>累計被魚吃掉的薄片數（AQ-121）。</summary>
        public int EatenCount => eaten;

        /// <summary>累計落到水面的薄片數（倒飼料）。</summary>
        public int LandedCount { get; private set; }

        /// <summary>薄片落到水面時通知（位置），可用來做水面漣漪。</summary>
        public event System.Action<Vector3> Landed;

        /// <summary>目前還在空中的薄片數，驗證用。</summary>
        public int AirborneCount
        {
            get
            {
                if (airborne == null) return 0;
                var n = 0;
                for (var i = 0; i < airborne.Length; i++) if (alive[i] && airborne[i]) n++;
                return n;
            }
        }

        /// <summary>容量（同時存在的薄片上限），魚群據此配置飼料位置的緩衝區。</summary>
        public int Capacity => positions != null ? positions.Length : Mathf.Clamp(capacity, 16, 256);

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

        /// <summary>換成飼料專用材質（Aquarium/Food Flakes，在水面之後繪製）；編輯時設定，執行中不重建網格。</summary>
        public void SetMaterial(Material flakeMaterial) => material = flakeMaterial;

        public void Configure(Material particleMaterial, SubstrateHeightfield heightfield = null)
        {
            material = particleMaterial;
            substrate = heightfield;
        }

        /// <summary>指定水體範圍（驗證用；場景中以 <see cref="WaterBody"/> 為準）。</summary>
        internal void UseWater(Bounds bounds)
        {
            waterOverride = bounds;
            hasWaterOverride = true;
        }

        private bool TryGetWater(out Bounds bounds)
        {
            if (hasWaterOverride)
            {
                bounds = waterOverride;
                return true;
            }
            return WaterBody.TryGetActive(out bounds);
        }

        /// <summary>
        /// 把還看得見的薄片寫進魚群的緩衝區（AQ-121）：xyz 為位置，w 為狀態（0 漂浮、1 下沉、2 沉在底砂上）；
        /// slots 為薄片的槽位，吃掉時交回 <see cref="Consume"/>。回傳寫入的數量。主執行緒呼叫，不配置記憶體。
        /// </summary>
        public int CopyFood(NativeArray<float4> points, NativeArray<int> slots)
        {
            if (positions == null) return 0;
            var n = 0;
            for (var i = 0; i < positions.Length && n < points.Length && n < slots.Length; i++)
            {
                if (!alive[i] || airborne[i]) continue; // 空中的薄片還吃不到
                var state = restedAt[i] >= 0f ? 2f : ages[i] > floats[i] ? 1f : 0f;
                points[n] = new float4(positions[i], state);
                slots[n] = i;
                n++;
            }
            return n;
        }

        /// <summary>魚吃掉一片飼料：立即消失。同一片在同一幀被兩條魚吃到時只算一次。</summary>
        public bool Consume(int slot)
        {
            if (alive == null || slot < 0 || slot >= alive.Length || !alive[slot]) return false;
            alive[slot] = false;
            eaten++;
            return true;
        }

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
            if (substrate == null && Application.isPlaying) substrate = FindAnyObjectByType<SubstrateHeightfield>();
            var count = Mathf.Clamp(capacity, 16, 256);
            positions = new Vector3[count];
            drift = new Vector3[count];
            ages = new float[count];
            floats = new float[count];
            diameters = new float[count];
            alive = new bool[count];
            restedAt = new float[count];
            airborne = new bool[count];
            velocities = new Vector3[count];
            batch = new WaterParticleBatch(gameObject, count, material);
        }

        /// <summary>在 center 的正上方水面撒 count 片飼料（center 的高度不使用）。</summary>
        public void Emit(Vector3 center, int count)
        {
            if (positions == null) Initialize();
            if (positions == null) return;
            var surface = TryGetWater(out var water) ? water.max.y - 0.002f : center.y;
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
                restedAt[i] = -1f;
                airborne[i] = false;
                emitted++;
            }
        }

        /// <summary>
        /// 從空中的 origin（飼料罐口）倒出 count 片，初速 velocity 加上 jitter 範圍的隨機擾動；落到水面後才開始漂浮與下沉。
        /// 回傳實際倒出的片數。
        /// </summary>
        public int EmitFalling(Vector3 origin, Vector3 velocity, int count, float jitter = 0.06f)
        {
            if (positions == null) Initialize();
            if (positions == null || count <= 0) return 0;
            for (var n = 0; n < count; n++)
            {
                var i = next;
                next = (next + 1) % positions.Length;
                positions[i] = origin + new Vector3(Next() - 0.5f, Next() - 0.5f, Next() - 0.5f) * 0.006f;
                velocities[i] = velocity + new Vector3(Next() - 0.5f, (Next() - 0.5f) * 0.5f, Next() - 0.5f) * (2f * jitter);
                drift[i] = Vector3.zero;
                ages[i] = 0f;
                floats[i] = Mathf.Lerp(floatTime.x, Mathf.Max(floatTime.x, floatTime.y), Next());
                diameters[i] = Mathf.Lerp(diameterRange.x, Mathf.Max(diameterRange.x, diameterRange.y), Next());
                alive[i] = true;
                restedAt[i] = -1f;
                airborne[i] = true;
                emitted++;
            }
            return count;
        }

        private float FloorAt(Vector3 position, bool hasBounds, Bounds water)
        {
            var floor = hasBounds ? water.min.y : float.NegativeInfinity;
            if (substrate != null) floor = Mathf.Max(floor, substrate.SampleSurfaceY(position));
            return floor;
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
            var hasBounds = TryGetWater(out var water);
            batch.Begin();
            for (var i = 0; i < positions.Length; i++)
            {
                if (!alive[i])
                {
                    batch.Set(i, positions[i], 0f, Color.clear);
                    continue;
                }
                if (airborne[i])
                {
                    // 空中：重力 + 空氣阻力；碰到水面就停在水面上，保留一點水平速度當漂移，從此開始計算漂浮時間。
                    velocities[i] += Physics.gravity * dt;
                    velocities[i] *= Mathf.Exp(-airDrag * dt);
                    positions[i] += velocities[i] * dt;
                    var surface = hasBounds ? water.max.y - 0.002f : float.NegativeInfinity;
                    if (!hasBounds || positions[i].y <= surface)
                    {
                        if (hasBounds)
                        {
                            positions[i] = new Vector3(Mathf.Clamp(positions[i].x, water.min.x, water.max.x), surface,
                                Mathf.Clamp(positions[i].z, water.min.z, water.max.z));
                        }
                        // 落水後各自朝隨機方向慢慢漂開（約 1 cm/s），倒在同一點的飼料才不會一直擠成一團。
                        drift[i] = new Vector3(velocities[i].x, 0f, velocities[i].z) * 0.08f + new Vector3(Next() - 0.5f, 0f, Next() - 0.5f) * 0.02f;
                        airborne[i] = false;
                        ages[i] = 0f;
                        LandedCount++;
                        Landed?.Invoke(positions[i]);
                    }
                    bounds.Encapsulate(positions[i]);
                    batch.Set(i, positions[i], diameters[i], new Color(tint.r, tint.g, tint.b, opacity));
                    continue;
                }
                ages[i] += dt;
                if (restedAt[i] < 0f)
                {
                    positions[i] += drift[i] * dt;
                    if (ages[i] > floats[i]) positions[i].y -= sinkSpeed * dt;
                    if (hasBounds) positions[i] = Vector3.Max(water.min, Vector3.Min(water.max, positions[i]));
                    // 沉到底砂（坡地以高度場為準）就停在表面上，之後只等淡出。
                    var floor = FloorAt(positions[i], hasBounds, water) + diameters[i] * 0.3f;
                    if (positions[i].y <= floor && (hasBounds || substrate != null))
                    {
                        positions[i].y = floor;
                        restedAt[i] = ages[i];
                    }
                }
                var fadeStart = restedAt[i] >= 0f ? Mathf.Min(restedAt[i] + restTime, maxLifetime) : maxLifetime;
                var alpha = opacity * (1f - Mathf.Clamp01((ages[i] - fadeStart) / fadeTime));
                if (alpha <= 0f) alive[i] = false;
                bounds.Encapsulate(positions[i]);
                batch.Set(i, positions[i], diameters[i], new Color(tint.r, tint.g, tint.b, alpha));
            }
            batch.Upload(bounds);
        }
    }
}

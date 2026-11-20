using System;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Lighting;
using Aquarium.Plants;
using UnityEngine;

namespace Aquarium.Simulation
{
    /// <summary>
    /// 缸的水質（AQ-110）：以 <see cref="WaterQualityModel"/> 推進濁度、藻類、單寧、玻璃髒污與每條魚的健康，
    /// 主要用途是驅動畫面（水色 AQ-111、玻璃藻斑 AQ-112、魚的體色 AQ-113）。
    ///
    /// 時間與日夜週期共用：遊戲小時 = 實際秒數 × 日夜週期的倍率 / 3600，暫停時水質也停；
    /// 累積的時間以固定步長（WaterQualityProfile.stepHours）積分，每一步的光照取該步在一天中的時刻，
    /// 所以結果只與經過的遊戲時間有關，與幀率和加速倍率無關。
    /// 外部條件在需要積分時從場景收集：魚的負荷、水草株數、沉木件數；過濾、打氣、燈具等級由設備（AQ-114）設定。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(50)]
    public sealed class WaterQuality : MonoBehaviour
    {
        [SerializeField] private WaterQualityProfile profile;
        [Tooltip("共用時間與光照；留空時以 fallbackTimeScale 推進，光照取 lightProfile")]
        [SerializeField] private AquariumDayCycle dayCycle;
        [Tooltip("沒有日夜週期時的光照時程")]
        [SerializeField] private DayCycleProfile lightProfile;
        [SerializeField] private FishSchool school;
        [SerializeField] private PlantField plants;
        [Tooltip("沉木所在的造景根物件；留空時計算場景中所有的沉木")]
        [SerializeField] private Transform hardscapeRoot;
        [Tooltip("缸體尺寸（AQ-160）：承載量依容積相對 90×45×45 cm 的比例縮放；留空時為原本的承載量")]
        [SerializeField] private Aquarium.Tank.TankDimensions dimensions;

        [Header("設備（AQ-114 依安裝的設備設定）")]
        [Range(0f, 1f)] [SerializeField] private float filtration = 0.6f;
        [Range(0f, 1f)] [SerializeField] private float aeration = 1f;
        [Range(0f, 2f)] [SerializeField] private float lightScale = 1f;

        [Header("沒有日夜週期時")]
        [Range(1f, 3600f)] [SerializeField] private float fallbackTimeScale = 60f;
        [Range(0f, 24f)] [SerializeField] private float fallbackHour = 10f;

        [Header("目前狀態（可直接修改）")]
        [SerializeField] private WaterQualityState state = WaterQualityState.Fresh;
        [Tooltip("累計的遊戲小時")]
        [SerializeField] private double elapsedHours;

        private FishHealth[] fish = Array.Empty<FishHealth>();
        private int fishCount;
        // 以 double 累積並容許 1e-4 小時（0.36 秒）的誤差：每幀只有幾千分之一小時，捨入會讓最後一步有時少算。
        private double accumulator;
        private float stepClock;
        private bool clockSynced;
        private bool hasInputOverride;
        private WaterQualityInputs inputOverride;

        public WaterQualityProfile Profile => profile;
        public double ElapsedHours => elapsedHours;
        public float Filtration { get => filtration; set => filtration = Mathf.Clamp01(value); }
        public float Aeration { get => aeration; set => aeration = Mathf.Clamp01(value); }
        public float LightScale { get => lightScale; set => lightScale = Mathf.Clamp(value, 0f, 2f); }

        /// <summary>缸體尺寸（AQ-160）。</summary>
        public void SetDimensions(Aquarium.Tank.TankDimensions tank) => dimensions = tank;

        /// <summary>這座缸的承載量（標準魚條數）：WaterQualityProfile.capacity 依容積比例縮放（原本的缸為 capacity）。</summary>
        public float Capacity => profile != null ? profile.capacity * (dimensions != null ? dimensions.CapacityScale : 1f) : 1f;

        /// <summary>目前的水質；設定時夾在 0～1（除錯、讀檔、Dev 預設用）。</summary>
        public WaterQualityState State
        {
            get => state;
            set
            {
                state = value;
                state.Clamp();
            }
        }

        /// <summary>場景中啟用的水質；沒有時為 null。</summary>
        public static WaterQuality Active { get; private set; }

        /// <summary>魚的平均健康（缸中沒有魚時為 1）。</summary>
        public float AverageHealth
        {
            get
            {
                if (school == null || school.Count == 0) return 1f;
                var sum = 0f;
                var count = 0;
                // 收集健康清單已改為積分前才做；UI 按需求讀取當下魚群，避免增減魚後讀到過期清單。
                for (var i = 0; i < school.Count; i++)
                {
                    var t = school.FishAt(i);
                    if (t == null) continue;
                    sum += t.TryGetComponent<FishHealth>(out var health) ? health.Value : 1f;
                    count++;
                }
                return count > 0 ? sum / count : 1f;
            }
        }

        public void Configure(WaterQualityProfile qualityProfile, AquariumDayCycle cycle, DayCycleProfile fallbackLight,
            FishSchool fishSchool, PlantField plantField, Transform hardscape)
        {
            profile = qualityProfile;
            dayCycle = cycle;
            lightProfile = fallbackLight;
            school = fishSchool;
            plants = plantField;
            hardscapeRoot = hardscape;
        }

        /// <summary>讀檔（AQ-116）：還原累計的遊戲小時。</summary>
        public void RestoreElapsedHours(double hours) => elapsedHours = Math.Max(0.0, hours);

        /// <summary>固定外部條件（驗證用）；傳 null 恢復從場景收集。</summary>
        internal void OverrideInputs(WaterQualityInputs? inputs)
        {
            hasInputOverride = inputs.HasValue;
            inputOverride = inputs.GetValueOrDefault();
        }

        private void OnEnable() => Active = this;

        private void OnDisable()
        {
            if (Active == this) Active = null;
        }

        private void Update()
        {
            if (Application.isPlaying) Advance(Time.deltaTime);
        }

        /// <summary>前進 realSeconds 秒的實際時間，依日夜週期（或 fallbackTimeScale）換算成遊戲小時。</summary>
        public void Advance(float realSeconds)
        {
            if (dayCycle != null && dayCycle.Paused) return;
            var scale = dayCycle != null ? dayCycle.TimeScale : fallbackTimeScale;
            AdvanceHours(Mathf.Max(0f, realSeconds) * scale / 3600f);
        }

        /// <summary>前進 hours 個遊戲小時：累積後以固定步長積分。</summary>
        public void AdvanceHours(float hours)
        {
            if (profile == null || hours <= 0f) return;
            SyncClock(hours);
            var step = profile.stepHours;
            accumulator += hours;
            if (accumulator < step - 1e-4)
            {
                // 遊戲留置時間已滿的死魚，仍要在實際畫面停留夠久的這一幀移除。
                RemoveDecayedCorpses();
                return;
            }
            var inputs = hasInputOverride ? inputOverride : GatherInputs();
            // 首次需要更新健康時仍會替示範魚補上元件；同一次多步積分重用清單。
            CollectFish();
            while (accumulator >= step - 1e-4)
            {
                accumulator -= step;
                // 光照取這一步中點在一天中的時刻。
                var light = LightAt(stepClock + step * 0.5f);
                WaterQualityModel.Step(ref state, inputs, profile, light, step);
                var target = WaterQualityModel.HealthTarget(state, inputs, profile);
                for (var i = 0; i < fishCount; i++)
                {
                    var health = fish[i];
                    if (health == null || health.Dead) continue;
                    health.Value = WaterQualityModel.StepHealth(health.Value, target, health.Hardiness, profile, step);
                    // 死亡（AQ-122）：健康持續低於門檻累計到 deathHours 就死亡；回到門檻以上時重新計算。
                    health.LowHours = health.Value <= profile.deathHealth ? health.LowHours + step : 0f;
                    if (health.LowHours >= profile.deathHours - 1e-4f)
                    {
                        FishCorpse.Kill(health, elapsedHours + step);
                        fish[i] = null;
                        inputs.FishLoad = Mathf.Max(0f, inputs.FishLoad - LoadOf(health));
                        inputs.Corpses += 1f;
                    }
                }
                // 死魚留在缸中的時間；到了而且畫面上已經停留夠久就移除。
                var corpses = FishCorpse.All;
                for (var i = 0; i < corpses.Count; i++)
                {
                    var corpse = corpses[i];
                    if (corpse != null && corpse.School == school) corpse.HoursInTank += step;
                }
                stepClock = Mathf.Repeat(stepClock + step, 24f);
                elapsedHours += step;
            }
            RemoveDecayedCorpses();
        }

        /// <summary>移除留在缸中超過 corpseHours、而且畫面上已停留 minCorpseSeconds 的死魚（AQ-122）。</summary>
        private void RemoveDecayedCorpses()
        {
            var corpses = FishCorpse.All;
            for (var i = corpses.Count - 1; i >= 0; i--)
            {
                var corpse = corpses[i];
                if (corpse == null || corpse.School != school) continue;
                if (corpse.HoursInTank >= profile.corpseHours && corpse.RealAge >= profile.minCorpseSeconds) corpse.Remove();
            }
        }

        /// <summary>一條魚的生物負荷（體長相對於標準魚，已除以承載量）。</summary>
        private float LoadOf(FishHealth health) =>
            health.TryGetComponent<FishMotor>(out var motor) && motor.Profile != null
                ? motor.BodyLength / profile.referenceBodyLength / Capacity
                : 0f;

        /// <summary>水質被動作（餵食、換水、耗材、刷玻璃）改變時觸發（AQ-115）。</summary>
        public event Action<string> ActionApplied;

        /// <summary>餵食 portions 份（1 份 = 一天的食量）。</summary>
        public void Feed(float portions)
        {
            WaterQualityModel.Feed(ref state, profile, portions);
            ActionApplied?.Invoke("feed");
        }

        /// <summary>換水（AQ-115）：換掉 fraction 比例的水。</summary>
        public void ChangeWater(float fraction)
        {
            WaterQualityModel.ChangeWater(ref state, fraction);
            ActionApplied?.Invoke("water");
        }

        /// <summary>除藻劑（AQ-115）。</summary>
        public void RemoveAlgae(float strength)
        {
            WaterQualityModel.RemoveAlgae(ref state, strength);
            ActionApplied?.Invoke("algae");
        }

        /// <summary>活性碳（AQ-115）：之後幾天持續吸附單寧。</summary>
        public void AddCarbon(float strength)
        {
            WaterQualityModel.AddCarbon(ref state, strength);
            ActionApplied?.Invoke("carbon");
        }

        /// <summary>刷玻璃（AQ-115）。</summary>
        public void ScrubGlass()
        {
            WaterQualityModel.ScrubGlass(ref state);
            ActionApplied?.Invoke("glass");
        }

        /// <summary>
        /// 積分時刻跟著日夜週期：日夜週期的 Update 先執行（它已經前進了這一幀），所以這一幀的起點是目前時刻減去 hours。
        /// 第一次或有人直接改了時刻（Inspector）時重新對齊；之後沿著固定步長前進，不受幀的切法影響。
        /// </summary>
        private void SyncClock(float hours)
        {
            var clock = dayCycle != null ? Mathf.Repeat(dayCycle.Hour - hours, 24f) : fallbackHour;
            var expected = Mathf.Repeat(stepClock + (float)accumulator, 24f);
            var drift = Mathf.Abs(Mathf.DeltaAngle(clock * 15f, expected * 15f)) / 15f;
            if (!clockSynced || drift > 0.5f)
            {
                stepClock = Mathf.Repeat(clock - (float)accumulator, 24f);
                clockSynced = true;
            }
            if (dayCycle == null) fallbackHour = Mathf.Repeat(fallbackHour + hours, 24f);
        }

        private float LightAt(float hour)
        {
            // 光照跟著燈具開關與定時（關燈時水草與藻類沒有光）。
            if (dayCycle != null && dayCycle.Profile != null) return Mathf.Clamp01(dayCycle.LightIntensityAt(Mathf.Repeat(hour, 24f)));
            return lightProfile != null ? Mathf.Clamp01(lightProfile.Evaluate(Mathf.Repeat(hour, 24f)).Intensity) : 1f;
        }

        /// <summary>從場景收集外部條件；不配置記憶體。</summary>
        public WaterQualityInputs GatherInputs()
        {
            var inputs = new WaterQualityInputs { Filtration = filtration, Aeration = aeration, LightScale = lightScale };
            if (profile == null) return inputs;
            if (school != null)
            {
                var load = 0f;
                for (var i = 0; i < school.Count; i++)
                {
                    var t = school.FishAt(i);
                    if (t != null && t.TryGetComponent<FishMotor>(out var motor) && motor.Profile != null)
                        // 每條魚的實際體長（AQ-146 個體差異）。
                        load += motor.BodyLength * motor.Profile.LoadFactor / profile.referenceBodyLength;
                }
                inputs.FishLoad = load / Capacity;
            }
            if (plants != null) inputs.PlantCover = Mathf.Clamp01(plants.Count / profile.plantCapacity);
            var wood = 0f;
            var hardscape = HardscapeObject.Active;
            for (var i = 0; i < hardscape.Count; i++)
            {
                var item = hardscape[i];
                if (item != null && item.Profile != null && item.Profile.Kind == HardscapeKind.Wood &&
                    (hardscapeRoot == null || item.transform.IsChildOf(hardscapeRoot)))
                    wood += item.Pose.Scale;
            }
            inputs.Wood = wood;
            // 還沒移除的死魚（AQ-122）：腐敗增加養分。
            var corpses = FishCorpse.All;
            for (var i = 0; i < corpses.Count; i++)
            {
                var corpse = corpses[i];
                if (corpse != null && corpse.School == school) inputs.Corpses += 1f;
            }
            return inputs;
        }

        /// <summary>
        /// 評分的輸入（AQ-129）：魚的健康、目前水質、負載、水草覆蓋與種類、造景物件與材質。只讀取，不改變狀態。
        /// </summary>
        public AquariumRatingInputs GatherRatingInputs()
        {
            var inputs = profile != null ? GatherInputs() : default;
            var rating = new AquariumRatingInputs
            {
                Water = state,
                FishLoad = inputs.FishLoad,
                PlantCover = inputs.PlantCover,
                AverageHealth = 1f,
                MinimumHealth = 1f,
            };
            if (school != null)
            {
                var sum = 0f;
                for (var i = 0; i < school.Count; i++)
                {
                    var t = school.FishAt(i);
                    if (t == null) continue;
                    var value = t.TryGetComponent<FishHealth>(out var health) ? health.Value : 1f;
                    sum += value;
                    rating.MinimumHealth = Mathf.Min(rating.MinimumHealth, value);
                    rating.FishCount++;
                }
                if (rating.FishCount > 0) rating.AverageHealth = sum / rating.FishCount;
            }
            if (plants != null)
                for (var i = 0; i < plants.Species.Count; i++)
                    if (plants.CountOf(i) > 0) rating.PlantSpecies++;
            bool rock = false, wood = false;
            var hardscape = HardscapeObject.Active;
            for (var i = 0; i < hardscape.Count; i++)
            {
                var item = hardscape[i];
                if (item == null || item.Profile == null || (hardscapeRoot != null && !item.transform.IsChildOf(hardscapeRoot))) continue;
                rating.HardscapeCount++;
                if (item.Profile.Kind == HardscapeKind.Wood) wood = true;
                else rock = true;
            }
            rating.HardscapeKinds = (rock ? 1 : 0) + (wood ? 1 : 0);
            return rating;
        }

        /// <summary>缸中每條魚的健康元件；沒有的（例如 Build 場景時建立的示範魚）補上。</summary>
        private void CollectFish()
        {
            fishCount = 0;
            if (school == null) return;
            if (fish.Length < school.Count) fish = new FishHealth[Mathf.Max(8, school.Count * 2)];
            for (var i = 0; i < school.Count; i++)
            {
                var t = school.FishAt(i);
                if (t == null) continue;
                if (!t.TryGetComponent<FishHealth>(out var health)) health = t.gameObject.AddComponent<FishHealth>();
                fish[fishCount++] = health;
            }
        }
    }
}

using System.Collections.Generic;
using Aquarium.Tank;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 缸內導航的共用調校值。距離以體長倍數表示，換魚體大小不必重調。
    /// 這些是導航手法的參數，不是物種特徵，所以放在 FishSchool 而不是 FishProfile。
    /// </summary>
    [System.Serializable]
    public struct FishNavigationSettings
    {
        [Tooltip("魚中心與缸壁的最小留白，以體長倍數表示")]
        [Min(0f)] public float ClearanceBodyLengths;

        [Tooltip("視為抵達目標點的距離，以體長倍數表示")]
        [Min(0f)] public float ArrivalBodyLengths;

        [Tooltip("目標點與邊界的內縮距離，以體長倍數表示")]
        [Min(0f)] public float TargetInsetBodyLengths;

        [Tooltip("目標點最長存活秒數，逾時就重選")]
        [Min(0.1f)] public float TargetLifetime;

        [Tooltip("往前探測幾秒的路徑來判斷是否要提前轉向")]
        [Min(0f)] public float LookAheadSeconds;

        [Tooltip("開始閃避缸壁的距離，以體長倍數表示")]
        [Min(0f)] public float AvoidanceBodyLengths;

        [Tooltip("閃避力的權重。必須明顯高於其他 steering，否則魚會被推進玻璃")]
        [Min(1f)] public float AvoidanceWeight;

        [Tooltip("俯仰上限（度）。魚不像鳥那樣垂直爬升")]
        [Range(0f, 60f)] public float MaxPitch;

        [Tooltip("航向雜訊強度，讓路徑不是筆直的線段")]
        [Min(0f)] public float HeadingNoise;

        [Tooltip("航向雜訊的變化頻率")]
        [Min(0f)] public float NoiseFrequency;

        public static FishNavigationSettings Default => new FishNavigationSettings
        {
            ClearanceBodyLengths = 1.1f,
            ArrivalBodyLengths = 1.8f,
            TargetInsetBodyLengths = 0.7f,
            TargetLifetime = 4f,
            LookAheadSeconds = 0.8f,
            AvoidanceBodyLengths = 1.5f,
            AvoidanceWeight = 4f,
            MaxPitch = 25f,
            HeadingNoise = 0.12f,
            NoiseFrequency = 0.25f,
        };
    }

    /// <summary>
    /// 場景中唯一的群游管理器。每幀依序做四件事：
    ///
    /// <list type="number">
    /// <item>推進每條魚的衝刺滑行節奏（steering 要用本幀的速度）</item>
    /// <item><b>gather</b>（Update，主執行緒）：把 Transform 讀進 SoA 的 NativeArray、烘參數</item>
    /// <item><b>steer</b>（Burst Job，工作執行緒）：網格建表 → 每條魚平行計算期望航向與速度上限</item>
    /// <item><b>scatter</b>（LateUpdate，主執行緒）：等 Job 完成，寫回 FishMotor、移動、硬性夾制</item>
    /// </list>
    ///
    /// steer 在 Update 排程、LateUpdate 才取結果，中間主執行緒可以做其他事；
    /// 魚的移動仍在同一幀、渲染之前完成。Editor 驗證的 <see cref="Simulate"/> 則排程後立即完成。
    ///
    /// NativeArray 只在容量不足時成長，執行期不配置記憶體。
    /// 釋放時機：OnDisable／OnDestroy；編輯模式的臨時 School 由驗證腳本呼叫 <see cref="ReleaseBuffers"/>；
    /// 另外在 assembly reload 前統一釋放所有殘留的緩衝區，避免洩漏警告。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FishSchool : MonoBehaviour
    {
        private const int InitialCapacity = 16;
        private static readonly ProfilerMarker UpdateMarker = new ProfilerMarker("Aquarium.FishSchool.Update");
        private static readonly ProfilerMarker LateUpdateMarker = new ProfilerMarker("Aquarium.FishSchool.LateUpdate");
        private static readonly ProfilerMarker SteerMarker = new ProfilerMarker("Aquarium.FishSchool.Steer");

        /// <summary>
        /// 主執行緒花在 steer 上的時間（排程加上等待 Job 完成）。
        /// Editor 驗證排程後立即等待，所以等於 Job 的實際耗時；Play 模式中 Job 通常在
        /// LateUpdate 之前就跑完，這個值會接近 0。
        /// </summary>
        public double LastSteerMilliseconds { get; private set; }

        /// <summary>上一幀 Update 與 LateUpdate 在主執行緒上的 GC 配置量。</summary>
        public long LastUpdateAllocatedBytes { get; private set; }

        private static FishSchool active;

        /// <summary>場景中的 FishSchool。FishAgent 用它來註冊，不必自己搜尋。</summary>
        public static FishSchool Active
        {
            get
            {
                if (active == null) active = FindAnyObjectByType<FishSchool>();
                return active;
            }
        }

        [SerializeField] private SwimBounds swimBounds;
        [SerializeField] private FishNavigationSettings navigation = FishNavigationSettings.Default;

        [Header("除錯繪製")]
        [Tooltip("所有魚都畫出速度向量，長度正比於速度")]
        [SerializeField] private bool drawVelocities;

        [Tooltip("畫出水域與每條魚目前的導航目標點")]
        [SerializeField] private bool drawTargets = true;

        [Tooltip("為 focusFishIndex 指定的魚畫出感知半徑")]
        [SerializeField] private bool drawNeighborRadius;

        [Tooltip("為 focusFishIndex 指定的魚畫出分離半徑")]
        [SerializeField] private bool drawSeparationRadius;

        [Tooltip("連線到實際納入計算的鄰居")]
        [SerializeField] private bool drawNeighborLinks;

        [Tooltip("上面三個半徑類開關要觀察哪一條魚")]
        [Min(0)] [SerializeField] private int focusFishIndex;

        [Tooltip("速度向量的長度倍率，魚很小所以預設放大")]
        [Min(0.01f)] [SerializeField] private float velocityGizmoScale = 2f;

        [Header("效能")]
        [Tooltip("魚數達 FishNeighborGrid.MinFishCount 條以上時以空間網格查詢鄰居（AQ-24），以下走全配對（較快）。關閉則一律全配對，只用於對照驗證與效能比較")]
        [SerializeField] private bool useSpatialGrid = true;

        /// <summary>是否以空間網格查詢鄰居。供 Editor 驗證比較兩種查詢的結果與耗時。</summary>
        internal bool UseSpatialGrid
        {
            get => useSpatialGrid;
            set => useSpatialGrid = value;
        }

        /// <summary>目前註冊的魚數。</summary>
        public int Count => count;

        /// <summary>硬性夾回缸內的累計次數。正常游動應為 0。</summary>
        public int HardClampCount { get; private set; }

        public SwimBounds SwimBounds => swimBounds;

        // 主執行緒專用的管理端參照。
        [System.NonSerialized] private FishAgent[] agents;
        [System.NonSerialized] private Transform[] transforms;
        [System.NonSerialized] private FishMotor[] motors;
        [System.NonSerialized] private FishProfile[] profiles;

        // SoA：每個索引對應一條魚，全部是 Persistent 的 NativeArray，給 Burst Job 讀寫。
        [System.NonSerialized] private int capacity;
        [System.NonSerialized] private NativeArray<float3> positions;
        [System.NonSerialized] private NativeArray<float3> forwards;
        [System.NonSerialized] private NativeArray<float> speeds;
        [System.NonSerialized] private NativeArray<FishSteeringParams> parameters;
        [System.NonSerialized] private NativeArray<FishNavState> navStates;
        [System.NonSerialized] private NativeArray<float3> desiredForwards;
        [System.NonSerialized] private NativeArray<float> speedLimits;
        [System.NonSerialized] private NativeArray<int> neighborCounts;

        // 鄰居暫存區：每條魚一段、段長 FishSteering.NeighborStride。
        // Job 結束後保留內容，除錯繪製用它畫出「實際納入計算的鄰居」。
        [System.NonSerialized] private NativeArray<int> neighborIndices;
        [System.NonSerialized] private NativeArray<float> neighborSqrDistances;

        // 鄰居查詢的空間網格（AQ-24）。cellFish 隨魚數成長；cellStart 只在格子數變多時成長。
        // 未啟用網格時仍保留最小尺寸：Job 的每個 NativeArray 欄位都必須是已配置的。
        [System.NonSerialized] private NativeArray<int> cellStart;
        [System.NonSerialized] private NativeArray<int> cellFish;
        [System.NonSerialized] private FishNeighborGrid grid;

        [System.NonSerialized] private NativeArray<FishObstacleData> obstacleData;

        // 出現過的物種，索引即 FishSteeringParams.SpeciesId。種類數很少，線性搜尋即可。
        [System.NonSerialized] private FishProfile[] speciesCatalog;
        [System.NonSerialized] private int speciesCount;

        [System.NonSerialized] private int count;
        [System.NonSerialized] private SwimObstacle[] obstacles = new SwimObstacle[8];
        [System.NonSerialized] private int obstacleCount;
        [System.NonSerialized] private readonly StartleEvent[] startles = new StartleEvent[16];
        [System.NonSerialized] private int nextStartle;
        [System.NonSerialized] private uint startleSequence;
        [System.NonSerialized] private float simulationTime;

        // 已排程、尚未取回結果的 steer。
        [System.NonSerialized] private JobHandle steerHandle;
        [System.NonSerialized] private bool steerPending;
        [System.NonSerialized] private float pendingDeltaTime;
        [System.NonSerialized] private FishWaterVolume pendingWater;
        [System.NonSerialized] private long pendingAllocatedBytes;

        public float GetStartleLevel(int index)
        {
            CompletePending();
            return BuffersValid() && index >= 0 && index < count ? navStates[index].StartleLevel : 0f;
        }

        public void EmitStartle(Vector3 origin, float radius, float strength = 1f)
        {
            if (!float.IsFinite(origin.x) || !float.IsFinite(origin.y) || !float.IsFinite(origin.z) ||
                !float.IsFinite(radius) || !float.IsFinite(strength) || radius <= 0f) return;
            startles[nextStartle] = new StartleEvent(origin, radius, Mathf.Clamp01(strength), simulationTime, ++startleSequence);
            nextStartle = (nextStartle + 1) % startles.Length;
        }

        private void UpdateStartle(int index, float dt)
        {
            var state = navStates[index];
            state.StartleLevel *= Mathf.Exp(-profiles[index].StartleDecayRate * dt);
            var lastSeen = state.LastStartleSequence;
            var position = transforms[index].position;
            for (var e = 0; e < startles.Length; e++)
            {
                var stimulus = startles[e];
                if (stimulus.Sequence == 0 || stimulus.Sequence <= state.LastStartleSequence ||
                    simulationTime - stimulus.StartTime > .15f) continue;
                lastSeen = System.Math.Max(lastSeen, stimulus.Sequence);
                var offset = position - stimulus.Origin;
                // 二次衰減：半徑內大部分範圍都維持明顯的驚嚇，只在邊緣快速落到 0。
                // 線性衰減會讓缸中段的魚只分到 0.2～0.3，看起來幾乎沒有反應。
                var normalized = Mathf.Clamp01(offset.magnitude / stimulus.Radius);
                var level = stimulus.Strength * (1f - normalized * normalized);
                if (level <= state.StartleLevel) continue;
                state.StartleLevel = level;
                state.FleeDirection = offset.sqrMagnitude > 1e-10f ? offset.normalized : transforms[index].forward;
            }
            state.LastStartleSequence = lastSeen;
            navStates[index] = state;
            motors[index].StartleLevel = state.StartleLevel;
        }

        /// <summary>
        /// 登記障礙物。只寫管理端清單，不配置 NativeArray（障礙物資料在每幀 gather 時才烘進去），
        /// 所以編輯模式建場景時呼叫也不會留下需要釋放的緩衝區。
        /// </summary>
        public void RegisterObstacle(SwimObstacle obstacle)
        {
            if (obstacle == null) return;
            for (var i = 0; i < obstacleCount; i++) if (obstacles[i] == obstacle) return;
            if (obstacleCount == obstacles.Length) System.Array.Resize(ref obstacles, obstacles.Length * 2);
            obstacles[obstacleCount++] = obstacle;
        }

        public void UnregisterObstacle(SwimObstacle obstacle)
        {
            for (var i = 0; i < obstacleCount; i++)
            {
                if (obstacles[i] != obstacle) continue;
                obstacles[i] = obstacles[--obstacleCount];
                obstacles[obstacleCount] = null;
                return;
            }
        }

        public void Configure(SwimBounds bounds)
        {
            swimBounds = bounds;
        }

        /// <summary>取出第 index 條魚的導航狀態，供除錯繪製與 Editor 驗證使用。</summary>
        public bool TryGetDebugInfo(int index, out Vector3 position, out Vector3 target, out int targetChangeCount)
        {
            CompletePending();
            if (!BuffersValid() || index < 0 || index >= count)
            {
                position = default;
                target = default;
                targetChangeCount = 0;
                return false;
            }
            position = positions[index];
            target = navStates[index].Target;
            targetChangeCount = navStates[index].TargetChangeCount;
            return true;
        }

        /// <summary>第 index 條魚上一幀實際納入計算的鄰居數，供驗證與調參使用。</summary>
        public int GetNeighborCount(int index)
        {
            CompletePending();
            return BuffersValid() && index >= 0 && index < count ? neighborCounts[index] : 0;
        }

        /// <summary>
        /// 登記一條魚。一般由 <see cref="FishAgent.OnEnable"/> 呼叫；
        /// 執行期生成的魚（階段 8 的商店）與 Editor 驗證也走同一個入口。
        /// </summary>
        public int Register(FishAgent agent)
        {
            EnsureBuffers();
            // Job 正在讀寫陣列時不能改動，先等它完成。
            CompletePending();
            if (agent.Index >= 0 && agent.Index < count && agents[agent.Index] == agent) return agent.Index;

            var profile = agent.Profile;
            if (profile == null)
            {
                Debug.LogWarning($"[Aquarium] {agent.name} 的 FishMotor 沒有 FishProfile，不納入群游。", agent);
                return -1;
            }

            if (count == capacity) Grow(capacity * 2);

            var index = count;
            var agentTransform = agent.transform;
            agents[index] = agent;
            transforms[index] = agentTransform;
            motors[index] = agent.Motor;
            profiles[index] = profile;
            positions[index] = agentTransform.position;
            forwards[index] = agentTransform.forward;
            speeds[index] = 0f;
            parameters[index] = BakeParameters(profile, agentTransform);
            navStates[index] = FishNavState.Create(agent.Seed);
            desiredForwards[index] = agentTransform.forward;
            speedLimits[index] = float.PositiveInfinity;
            neighborCounts[index] = 0;
            count++;
            agent.Index = index;
            return index;
        }

        /// <summary>註銷一條魚，並以最後一個槽位填補空缺。</summary>
        public void Unregister(FishAgent agent)
        {
            // 緩衝區已釋放（School 先被停用）時只需清掉魚身上的索引。
            if (!BuffersValid())
            {
                agent.Index = -1;
                return;
            }
            CompletePending();
            var index = agent.Index;
            if (index < 0 || index >= count || agents[index] != agent) return;

            // 以最後一個槽位填補空缺，維持陣列前段連續，不需要搬動其餘元素。
            var last = --count;
            if (index != last)
            {
                agents[index] = agents[last];
                transforms[index] = transforms[last];
                motors[index] = motors[last];
                profiles[index] = profiles[last];
                positions[index] = positions[last];
                forwards[index] = forwards[last];
                speeds[index] = speeds[last];
                parameters[index] = parameters[last];
                navStates[index] = navStates[last];
                desiredForwards[index] = desiredForwards[last];
                speedLimits[index] = speedLimits[last];
                neighborCounts[index] = neighborCounts[last];
                agents[index].Index = index;
            }
            agents[last] = null;
            transforms[last] = null;
            motors[last] = null;
            profiles[last] = null;
            agent.Index = -1;
        }

        private void OnEnable()
        {
            active = this;
            EnsureBuffers();
        }

        private void OnDisable() => ReleaseBuffers();

        private void OnDestroy() => ReleaseBuffers();

        private void Update()
        {
            using (UpdateMarker.Auto())
            {
                var before = System.GC.GetAllocatedBytesForCurrentThread();
                BeginSimulation(Time.deltaTime);
                pendingAllocatedBytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
            }
        }

        private void LateUpdate()
        {
            using (LateUpdateMarker.Auto())
            {
                var before = System.GC.GetAllocatedBytesForCurrentThread();
                EndSimulation();
                LastUpdateAllocatedBytes = pendingAllocatedBytes + System.GC.GetAllocatedBytesForCurrentThread() - before;
                pendingAllocatedBytes = 0;
            }
        }

        /// <summary>完整推進一步並立即取回結果。Editor 驗證以固定步長重現整群的移動。</summary>
        internal void Simulate(float deltaTime)
        {
            BeginSimulation(deltaTime);
            EndSimulation();
        }

        /// <summary>推進速度節奏、gather，並排程 steer Job。</summary>
        private void BeginSimulation(float deltaTime)
        {
            EnsureBuffers();
            CompletePending();
            for (var i = count - 1; i >= 0; i--)
            {
                if (motors[i] == null || motors[i].Profile == null) Unregister(agents[i]);
                else profiles[i] = motors[i].Profile;
            }
            if (count == 0) return;

            if (deltaTime <= 0f) return;

            // ① 先推進速度節奏。階段 1 的順序是「先更新速度再導航」，
            //    steering 的探測距離依賴本幀速度，順序反過來會讓魚晚一幀才開始轉彎。
            for (var i = 0; i < count; i++)
            {
                UpdateStartle(i, deltaTime);
                motors[i].TickSpeed(deltaTime);
            }
            simulationTime += deltaTime;

            // 沒有水域資訊時不做 steering，讓魚沿現有航向自由游，與 AQ-16 的約定一致。
            if (swimBounds == null)
            {
                for (var i = 0; i < count; i++)
                {
                    motors[i].SpeedLimit = float.PositiveInfinity;
                    motors[i].TickMotion(deltaTime);
                }
                return;
            }

            var water = new FishWaterVolume(swimBounds.WorldBounds);

            // ② gather：唯一讀 Transform 的地方。
            //    參數每幀重烘，Inspector 中調整 FishProfile 才會立即反映在行為上。
            for (var i = 0; i < count; i++)
            {
                var agentTransform = transforms[i];
                positions[i] = agentTransform.position;
                forwards[i] = agentTransform.forward;
                speeds[i] = motors[i].Speed;
                parameters[i] = BakeParameters(profiles[i], agentTransform, navStates[i].StartleLevel);
            }
            BakeObstacles();

            // ③ steer：網格建表 → 每條魚平行計算，以 dependency 串接。
            var gridActive = useSpatialGrid && count >= FishNeighborGrid.MinFishCount;
            if (gridActive) PrepareGrid(water);

            var steerStart = System.Diagnostics.Stopwatch.GetTimestamp();
            var dependency = default(JobHandle);
            if (gridActive)
            {
                dependency = new FishGridBuildJob
                {
                    Count = count,
                    Grid = grid,
                    Positions = positions,
                    CellStart = cellStart,
                    CellFish = cellFish,
                }.Schedule();
            }
            steerHandle = new FishSteerJob
            {
                Count = count,
                DeltaTime = deltaTime,
                Water = water,
                ObstacleCount = obstacleCount,
                UseGrid = gridActive,
                Grid = grid,
                Positions = positions,
                Forwards = forwards,
                Speeds = speeds,
                Parameters = parameters,
                Obstacles = obstacleData,
                CellStart = cellStart,
                CellFish = cellFish,
                NavStates = navStates,
                DesiredForwards = desiredForwards,
                SpeedLimits = speedLimits,
                NeighborCounts = neighborCounts,
                NeighborIndices = neighborIndices,
                NeighborSqrDistances = neighborSqrDistances,
            }.Schedule(count, 8, dependency);
            JobHandle.ScheduleBatchedJobs();
            LastSteerMilliseconds = ElapsedMilliseconds(steerStart);

            steerPending = true;
            pendingDeltaTime = deltaTime;
            pendingWater = water;
        }

        /// <summary>等 steer Job 完成，scatter：寫回結果、執行移動，最後夾回缸內作為保險。</summary>
        private void EndSimulation()
        {
            if (!steerPending) return;
            var waitStart = System.Diagnostics.Stopwatch.GetTimestamp();
            using (SteerMarker.Auto()) steerHandle.Complete();
            steerPending = false;
            LastSteerMilliseconds += ElapsedMilliseconds(waitStart);

            var water = pendingWater;
            var deltaTime = pendingDeltaTime;
            for (var i = 0; i < count; i++)
            {
                var motor = motors[i];
                motor.DesiredForward = desiredForwards[i];
                motor.SpeedLimit = speedLimits[i];
                motor.TickMotion(deltaTime);

                var extents = water.InsetExtents(parameters[i].ClearanceRadius);
                var position = transforms[i].position;
                if (FishSteering.ClampToBounds(ref position, water.Center - extents, water.Center + extents))
                {
                    transforms[i].position = position;
                    HardClampCount++;
                    // 外部移動或改變邊界後重新選點，平常不依賴這個保險轉向。
                    var nav = navStates[i];
                    nav.TargetAge = parameters[i].TargetLifetime;
                    navStates[i] = nav;
                }
            }
        }

        private static double ElapsedMilliseconds(long start) =>
            (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        /// <summary>有排程中的 Job 就等它完成。任何主執行緒存取 NativeArray 之前都要先呼叫。</summary>
        private void CompletePending()
        {
            if (!steerPending) return;
            steerHandle.Complete();
            // 結果留給 EndSimulation 套用；這裡只保證陣列可以安全讀寫。
        }

        /// <summary>把障礙物烘成 Job 可讀的資料。已被刪除的障礙物順便移出清單。</summary>
        private void BakeObstacles()
        {
            for (var i = obstacleCount - 1; i >= 0; i--)
            {
                if (obstacles[i] != null) continue;
                obstacles[i] = obstacles[--obstacleCount];
                obstacles[obstacleCount] = null;
            }
            if (!obstacleData.IsCreated || obstacleData.Length < obstacleCount)
                Resize(ref obstacleData, Mathf.Max(8, obstacleCount), 0);
            for (var i = 0; i < obstacleCount; i++) obstacleData[i] = obstacles[i].Bake();
        }

        /// <summary>
        /// 依水域與目前最大的感知半徑決定網格尺寸，並確保緩衝區夠大。
        /// 格子涵蓋完整水域（不扣留白），硬夾回之前短暫出界的魚會落在邊緣格子。
        /// </summary>
        private void PrepareGrid(in FishWaterVolume water)
        {
            var maxRadius = 0f;
            for (var i = 0; i < count; i++) maxRadius = Mathf.Max(maxRadius, parameters[i].NeighborRadius);
            grid = new FishNeighborGrid(water.Center - water.Extents, water.Extents * 2f, maxRadius);
            var needed = grid.CellCount + 1;
            if (cellStart.Length < needed) Resize(ref cellStart, needed, 0);
        }

        private FishSteeringParams BakeParameters(FishProfile profile, Transform agentTransform, float startleLevel = 0f)
        {
            var scale = agentTransform.lossyScale;
            var maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            return new FishSteeringParams(profile, navigation, maxScale, GetSpeciesIndex(profile), startleLevel);
        }

        /// <summary>取得物種索引，沒出現過就登錄一筆。</summary>
        private int GetSpeciesIndex(FishProfile profile)
        {
            for (var i = 0; i < speciesCount; i++)
            {
                if (speciesCatalog[i] == profile) return i;
            }
            // 不假設 EnsureBuffers 已配置過：熱重載後 speciesCatalog 可能是 null 或空陣列，
            // 空陣列乘 2 仍是 0，曾導致每幀丟出 IndexOutOfRangeException。
            if (speciesCatalog == null || speciesCount >= speciesCatalog.Length)
            {
                System.Array.Resize(ref speciesCatalog, Mathf.Max(8, speciesCount * 2));
            }
            speciesCatalog[speciesCount] = profile;
            return speciesCount++;
        }

        /// <summary>
        /// 建立或復原緩衝區。
        ///
        /// Play 模式中重新編譯會觸發 domain reload：非序列化欄位全部歸零（NativeArray 也是），
        /// 而既有元件的 OnEnable 不會再執行一次，註冊表會是空的。
        /// 緩衝區無效時重建，並主動掃描場景把魚補回來（AQ-12 的同類問題）。
        /// </summary>
        private void EnsureBuffers()
        {
            if (BuffersValid()) return;
            ReleaseBuffers();
            Grow(InitialCapacity);
            nextStartle = 0;
            startleSequence = 0;
            simulationTime = 0f;
            System.Array.Clear(startles, 0, startles.Length);
            count = 0;
            speciesCount = 0;
            if (obstacles == null) obstacles = new SwimObstacle[8];

            // 只在 Play 模式補掃描。編輯模式沒有東西在跑，不需要復原，
            // 掃描反而會把開啟中場景的魚收進 Editor 驗證用的臨時 School。
            if (!Application.isPlaying) return;
            foreach (var obstacle in FindObjectsByType<SwimObstacle>())
                if (obstacle.isActiveAndEnabled && (obstacle.School == null || obstacle.School == this)) RegisterObstacle(obstacle);
            var found = FindObjectsByType<FishAgent>();
            foreach (var agent in found)
            {
                // 明確指定給別的 School 的魚不接手。
                if (agent.isActiveAndEnabled && (agent.School == null || agent.School == this)) Register(agent);
            }
        }

        /// <summary>所有緩衝區都存在且容量足以容納目前的魚數。</summary>
        private bool BuffersValid()
        {
            return capacity > 0 && count <= capacity &&
                   agents != null && agents.Length == capacity &&
                   transforms != null && transforms.Length == capacity &&
                   motors != null && motors.Length == capacity &&
                   profiles != null && profiles.Length == capacity &&
                   positions.IsCreated && positions.Length == capacity &&
                   neighborIndices.IsCreated && neighborIndices.Length == capacity * FishSteering.NeighborStride &&
                   cellFish.IsCreated && cellStart.IsCreated && obstacleData.IsCreated &&
                   speciesCatalog != null && speciesCount <= speciesCatalog.Length &&
                   obstacles != null && obstacleCount <= obstacles.Length;
        }

        /// <summary>
        /// 等 Job 完成並釋放所有 NativeArray。可重複呼叫。
        /// 編輯模式不會執行 OnDisable／OnDestroy，驗證腳本建立的臨時 School 要明確呼叫這個方法。
        /// </summary>
        internal void ReleaseBuffers()
        {
            if (steerPending)
            {
                steerHandle.Complete();
                steerPending = false;
            }
            Dispose(ref positions);
            Dispose(ref forwards);
            Dispose(ref speeds);
            Dispose(ref parameters);
            Dispose(ref navStates);
            Dispose(ref desiredForwards);
            Dispose(ref speedLimits);
            Dispose(ref neighborCounts);
            Dispose(ref neighborIndices);
            Dispose(ref neighborSqrDistances);
            Dispose(ref cellStart);
            Dispose(ref cellFish);
            Dispose(ref obstacleData);
            capacity = 0;
            count = 0;
            TrackAllocation(this, false);
        }

        private void Grow(int newCapacity)
        {
            // 容量不足時才成長；Job 正在使用陣列時不能搬動。
            CompletePending();
            var keep = count;
            System.Array.Resize(ref agents, newCapacity);
            System.Array.Resize(ref transforms, newCapacity);
            System.Array.Resize(ref motors, newCapacity);
            System.Array.Resize(ref profiles, newCapacity);
            Resize(ref positions, newCapacity, keep);
            Resize(ref forwards, newCapacity, keep);
            Resize(ref speeds, newCapacity, keep);
            Resize(ref parameters, newCapacity, keep);
            Resize(ref navStates, newCapacity, keep);
            Resize(ref desiredForwards, newCapacity, keep);
            Resize(ref speedLimits, newCapacity, keep);
            Resize(ref neighborCounts, newCapacity, keep);
            Resize(ref neighborIndices, newCapacity * FishSteering.NeighborStride, 0);
            Resize(ref neighborSqrDistances, newCapacity * FishSteering.NeighborStride, 0);
            Resize(ref cellFish, newCapacity, 0);
            if (!cellStart.IsCreated) Resize(ref cellStart, 1, 0);
            if (!obstacleData.IsCreated) Resize(ref obstacleData, 8, 0);
            if (speciesCatalog == null || speciesCatalog.Length == 0) speciesCatalog = new FishProfile[8];
            capacity = newCapacity;
            TrackAllocation(this, true);
        }

        /// <summary>重新配置為指定長度，保留前 keep 個元素。</summary>
        private static void Resize<T>(ref NativeArray<T> array, int length, int keep) where T : struct
        {
            var resized = new NativeArray<T>(length, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            if (array.IsCreated)
            {
                var copy = Mathf.Min(keep, Mathf.Min(array.Length, length));
                if (copy > 0) NativeArray<T>.Copy(array, resized, copy);
                array.Dispose();
            }
            array = resized;
        }

        private static void Dispose<T>(ref NativeArray<T> array) where T : struct
        {
            if (array.IsCreated) array.Dispose();
            array = default;
        }

        // ------------------------------------------------------------------
        // 洩漏保險：記錄持有 NativeArray 的 School，在 assembly reload 前統一釋放。
        // 編輯模式中被刪除、卻沒人呼叫 ReleaseBuffers 的 School（例如重建場景前的舊場景）
        // 會在這裡被清掉，不會在 domain reload 時冒出洩漏警告。

        private static readonly List<FishSchool> allocated = new List<FishSchool>();

        private static void TrackAllocation(FishSchool school, bool holding)
        {
            var index = allocated.IndexOf(school);
            if (holding && index < 0) allocated.Add(school);
            else if (!holding && index >= 0) allocated.RemoveAt(index);
        }

        private static void ReleaseAll()
        {
            for (var i = allocated.Count - 1; i >= 0; i--)
            {
                // 被刪除的元件 == null 為真，但 C# 物件仍在，照樣可以釋放它持有的 NativeArray。
                if (!ReferenceEquals(allocated[i], null)) allocated[i].ReleaseBuffers();
            }
            allocated.Clear();
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void HookAssemblyReload()
        {
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= ReleaseAll;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += ReleaseAll;
        }
#endif

        /// <summary>
        /// 專案關閉了 Domain Reload（Enter Play Mode Options），static 欄位會從上一次 Play
        /// 或編輯模式的驗證殘留下來，進 Play 前必須手動歸零。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => active = null;

        // 只在 Gizmos 回呼中繪製，不影響執行期效能。
        private void OnDrawGizmos()
        {
            if (!drawVelocities) return;
            CompletePending();
            if (!BuffersValid()) return;
            Gizmos.color = new Color(0.2f, 1f, 0.6f);
            for (var i = 0; i < count; i++)
            {
                // 速度向量：方向用目前航向，長度正比於速度。
                Gizmos.DrawRay(positions[i], forwards[i] * (speeds[i] * velocityGizmoScale));
            }
        }

        private void OnDrawGizmosSelected()
        {
            if (swimBounds != null)
            {
                var bounds = swimBounds.WorldBounds;
                Gizmos.color = Color.cyan;
                Gizmos.DrawWireCube(bounds.center, bounds.size);
            }
            CompletePending();
            if (!BuffersValid() || count == 0) return;

            if (drawTargets)
            {
                Gizmos.color = Color.yellow;
                for (var i = 0; i < count; i++)
                {
                    Gizmos.DrawLine(positions[i], navStates[i].Target);
                    Gizmos.DrawWireSphere(navStates[i].Target, 0.01f);
                }
            }

            DrawFishGizmos(focusFishIndex);
        }

        internal void DrawFishGizmos(int index)
        {
            CompletePending();
            if (!BuffersValid() || count == 0) return;
            var focus = Mathf.Clamp(index, 0, count - 1);
            Vector3 focusPosition = positions[focus];
            var focusParams = parameters[focus];
            if (drawNeighborRadius)
            {
                Gizmos.color = new Color(0.3f, 0.6f, 1f, 0.9f);
                Gizmos.DrawWireSphere(focusPosition, focusParams.NeighborRadius);
            }
            if (drawSeparationRadius)
            {
                Gizmos.color = new Color(1f, 0.4f, 0.3f, 0.9f);
                Gizmos.DrawWireSphere(focusPosition, focusParams.SeparationRadius);
            }
            if (drawNeighborLinks)
            {
                Gizmos.color = new Color(1f, 1f, 1f, 0.5f);
                // 直接畫出上一次 steer 在暫存區留下的鄰居，就是實際納入計算的那幾條。
                var offset = focus * FishSteering.NeighborStride;
                for (var n = 0; n < neighborCounts[focus]; n++)
                {
                    Gizmos.DrawLine(focusPosition, positions[neighborIndices[offset + n]]);
                }
            }
        }
    }
}

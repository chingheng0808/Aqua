using Aquarium.Tank;
using UnityEngine;
using Unity.Profiling;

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
    /// <item><b>gather</b>：把 Transform 讀進 SoA 陣列</item>
    /// <item><b>steer</b>：<see cref="FishSteering.Steer"/> 純陣列運算，不碰任何 UnityEngine.Object</item>
    /// <item><b>scatter</b>：把結果寫回 FishMotor，執行移動與硬性夾制</item>
    /// </list>
    ///
    /// 這個形狀就是 Job System 要的形狀：第 1、2、4 步留在主執行緒碰 Transform，
    /// 最重的第 3 步之後可整段換成 IJobParallelFor（見 AQ-25）。
    /// 陣列只在容量不足時成長，執行期不配置記憶體。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FishSchool : MonoBehaviour
    {
        private const int InitialCapacity = 16;
        private static readonly ProfilerMarker UpdateMarker = new ProfilerMarker("Aquarium.FishSchool.Update");
        private static readonly ProfilerMarker SteerMarker = new ProfilerMarker("Aquarium.FishSchool.Steer");
        public double LastSteerMilliseconds { get; private set; }
        public long LastUpdateAllocatedBytes { get; private set; }

        /// <summary>單條魚最多納入幾個鄰居，對應 FishProfile.MaxNeighbors 的上限。</summary>
        private const int MaxNeighborCapacity = 32;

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

        /// <summary>目前註冊的魚數。</summary>
        public int Count => count;

        /// <summary>硬性夾回缸內的累計次數。正常游動應為 0。</summary>
        public int HardClampCount { get; private set; }

        public SwimBounds SwimBounds => swimBounds;

        // SoA：每個索引對應一條魚。agents／transforms／motors／profiles 是主執行緒專用的
        // 管理端參照，其餘全部是之後可一對一換成 NativeArray 的值型別陣列。
        [System.NonSerialized] private FishAgent[] agents;
        [System.NonSerialized] private Transform[] transforms;
        [System.NonSerialized] private FishMotor[] motors;
        [System.NonSerialized] private FishProfile[] profiles;

        [System.NonSerialized] private Vector3[] positions;
        [System.NonSerialized] private Vector3[] forwards;
        [System.NonSerialized] private float[] speeds;
        [System.NonSerialized] private FishSteeringParams[] parameters;
        [System.NonSerialized] private FishNavState[] navStates;
        [System.NonSerialized] private Vector3[] desiredForwards;
        [System.NonSerialized] private float[] speedLimits;
        [System.NonSerialized] private int[] neighborCounts;

        // 鄰居查詢的暫存區，容量等於 FishProfile.MaxNeighbors 的上限。
        // 配置一次重複使用，每幀不得再配置。
        [System.NonSerialized] private int[] scratchIndices;
        [System.NonSerialized] private float[] scratchSqrDistances;

        // 出現過的物種，索引即 FishSteeringParams.SpeciesId。種類數很少，線性搜尋即可。
        [System.NonSerialized] private FishProfile[] speciesCatalog;
        [System.NonSerialized] private int speciesCount;

        [System.NonSerialized] private int count;
        [System.NonSerialized] private SwimObstacle[] obstacles = new SwimObstacle[8];
        [System.NonSerialized] private FishObstacleData[] obstacleData = new FishObstacleData[8];
        [System.NonSerialized] private int obstacleCount;
        [System.NonSerialized] private readonly StartleEvent[] startles = new StartleEvent[16];
        [System.NonSerialized] private int nextStartle;
        [System.NonSerialized] private uint startleSequence;
        [System.NonSerialized] private float simulationTime;

        public float GetStartleLevel(int index) => navStates != null && index >= 0 && index < count ? navStates[index].StartleLevel : 0f;

        public void EmitStartle(Vector3 origin, float radius, float strength = 1f)
        {
            if (!float.IsFinite(origin.x) || !float.IsFinite(origin.y) || !float.IsFinite(origin.z) ||
                !float.IsFinite(radius) || !float.IsFinite(strength) || radius <= 0f) return;
            startles[nextStartle] = new StartleEvent(origin, radius, Mathf.Clamp01(strength), simulationTime, ++startleSequence);
            nextStartle = (nextStartle + 1) % startles.Length;
        }

        private void UpdateStartle(int index, float dt)
        {
            ref var state = ref navStates[index];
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
            motors[index].StartleLevel = state.StartleLevel;
        }

        public void RegisterObstacle(SwimObstacle obstacle)
        {
            // 必須先建好緩衝區：否則之後第一次 Register 觸發的重建會把這裡登記的障礙物清掉
            // （編輯模式不會執行 OnEnable，Editor 驗證就是這條路徑）。
            EnsureBuffers();
            for (var i = 0; i < obstacleCount; i++) if (obstacles[i] == obstacle) return;
            if (obstacleCount == obstacles.Length)
            {
                System.Array.Resize(ref obstacles, obstacles.Length * 2);
                System.Array.Resize(ref obstacleData, obstacles.Length);
            }
            obstacles[obstacleCount++] = obstacle;
        }

        public void UnregisterObstacle(SwimObstacle obstacle)
        {
            if (obstacles == null) return;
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
            if (navStates == null || index < 0 || index >= count)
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
        public int GetNeighborCount(int index) =>
            neighborCounts != null && index >= 0 && index < count ? neighborCounts[index] : 0;

        /// <summary>
        /// 登記一條魚。一般由 <see cref="FishAgent.OnEnable"/> 呼叫；
        /// 執行期生成的魚（階段 8 的商店）與 Editor 驗證也走同一個入口。
        /// </summary>
        public int Register(FishAgent agent)
        {
            EnsureBuffers();
            if (agent.Index >= 0 && agent.Index < count && agents[agent.Index] == agent) return agent.Index;

            var profile = agent.Profile;
            if (profile == null)
            {
                Debug.LogWarning($"[Aquarium] {agent.name} 的 FishMotor 沒有 FishProfile，不納入群游。", agent);
                return -1;
            }

            if (count == agents.Length) Grow(agents.Length * 2);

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
            count++;
            agent.Index = index;
            return index;
        }

        /// <summary>註銷一條魚，並以最後一個槽位填補空缺。</summary>
        public void Unregister(FishAgent agent)
        {
            if (agents == null) return;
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

        private void Update()
        {
            using (UpdateMarker.Auto())
            {
                var before = System.GC.GetAllocatedBytesForCurrentThread();
                Simulate(Time.deltaTime);
                LastUpdateAllocatedBytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
            }
        }

        // 保持模擬步驟獨立，Editor 驗證可用固定步長重現整群的移動。
        internal void Simulate(float deltaTime)
        {
            EnsureBuffers();
            for (var i = count - 1; i >= 0; i--)
            {
                if (motors[i].Profile == null) Unregister(agents[i]);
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

            for (var i = 0; i < obstacleCount; i++) obstacleData[i] = obstacles[i].Bake();

            // ③ steer：純陣列運算。這一段之後整個換成 Job。
            var steerStart = System.Diagnostics.Stopwatch.GetTimestamp();
            using (SteerMarker.Auto())
            FishSteering.Steer(count, positions, forwards, speeds, parameters, navStates,
                desiredForwards, speedLimits, neighborCounts,
                scratchIndices, scratchSqrDistances, water, deltaTime, obstacleData, obstacleCount);
            LastSteerMilliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - steerStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

            // ④ scatter：寫回結果、執行移動，最後夾回缸內作為保險。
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
                    navStates[i].TargetAge = parameters[i].TargetLifetime;
                }
            }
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
        /// Play 模式中重新編譯會觸發 domain reload：非序列化欄位全部歸零，
        /// 而既有元件的 OnEnable 不會再執行一次，註冊表會是空的。
        /// 以 agents == null 為哨兵重建，並主動掃描場景把魚補回來（AQ-12 的同類問題）。
        /// </summary>
        private void EnsureBuffers()
        {
            // Unity 熱重載可能保留 UnityObject 陣列與 count，卻重設未序列化的值型別陣列。
            // 不能只檢查 agents；所有模擬緩衝區都有效才能沿用註冊表。
            if (BuffersValid()) return;
            Grow(Mathf.Max(InitialCapacity, agents != null ? agents.Length : 0));
            obstacles = new SwimObstacle[8];
            obstacleData = new FishObstacleData[8];
            obstacleCount = 0;
            nextStartle = 0;
            startleSequence = 0;
            simulationTime = 0f;
            System.Array.Clear(startles, 0, startles.Length);
            count = 0;
            speciesCount = 0;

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

        /// <summary>所有緩衝區都存在且容量足以容納目前的魚數與物種數。</summary>
        private bool BuffersValid()
        {
            if (agents == null || count > agents.Length) return false;
            var capacity = agents.Length;
            return transforms != null && transforms.Length == capacity &&
                   motors != null && motors.Length == capacity &&
                   profiles != null && profiles.Length == capacity &&
                   positions != null && positions.Length == capacity &&
                   forwards != null && forwards.Length == capacity &&
                   speeds != null && speeds.Length == capacity &&
                   parameters != null && parameters.Length == capacity &&
                   navStates != null && navStates.Length == capacity &&
                   desiredForwards != null && desiredForwards.Length == capacity &&
                   speedLimits != null && speedLimits.Length == capacity &&
                   neighborCounts != null && neighborCounts.Length == capacity &&
                   scratchIndices != null && scratchIndices.Length == MaxNeighborCapacity &&
                   scratchSqrDistances != null && scratchSqrDistances.Length == MaxNeighborCapacity &&
                   speciesCatalog != null && speciesCount <= speciesCatalog.Length &&
                   obstacles != null && obstacleData != null && obstacleData.Length == obstacles.Length &&
                   obstacleCount <= obstacles.Length;
        }

        /// <summary>
        /// 專案關閉了 Domain Reload（Enter Play Mode Options），static 欄位會從上一次 Play
        /// 或編輯模式的驗證殘留下來，進 Play 前必須手動歸零。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => active = null;

        private void Grow(int capacity)
        {
            System.Array.Resize(ref agents, capacity);
            System.Array.Resize(ref transforms, capacity);
            System.Array.Resize(ref motors, capacity);
            System.Array.Resize(ref profiles, capacity);
            System.Array.Resize(ref positions, capacity);
            System.Array.Resize(ref forwards, capacity);
            System.Array.Resize(ref speeds, capacity);
            System.Array.Resize(ref parameters, capacity);
            System.Array.Resize(ref navStates, capacity);
            System.Array.Resize(ref desiredForwards, capacity);
            System.Array.Resize(ref speedLimits, capacity);
            System.Array.Resize(ref neighborCounts, capacity);
            if (scratchIndices == null || scratchIndices.Length == 0)
            {
                scratchIndices = new int[MaxNeighborCapacity];
                scratchSqrDistances = new float[MaxNeighborCapacity];
            }
            if (speciesCatalog == null || speciesCatalog.Length == 0) speciesCatalog = new FishProfile[8];
        }

        // 只在 Gizmos 回呼中繪製，不影響執行期效能。
        private void OnDrawGizmos()
        {
            if (!drawVelocities || navStates == null) return;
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
            if (navStates == null || count == 0) return;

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
            if (navStates == null || count == 0) return;
            var focus = Mathf.Clamp(index, 0, count - 1);
            var focusPosition = positions[focus];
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
                var neighbors = FishSteering.FindNeighbors(focus, count, positions, parameters,
                    scratchIndices, scratchSqrDistances);
                for (var n = 0; n < neighbors; n++)
                {
                    Gizmos.DrawLine(focusPosition, positions[scratchIndices[n]]);
                }
            }
        }
    }
}

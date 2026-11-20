using System.Collections.Generic;
using Aquarium.Plants;
using Aquarium.Tank;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Jobs;

namespace Aquarium.Fish
{
    /// <summary>
    /// 缸內導航的共用調校值。距離以體長倍數表示，換魚體大小不必重調。
    /// 這些是導航手法的參數，不是物種特徵，所以放在 FishSchool 而不是 FishProfile。
    /// </summary>
    [System.Serializable]
    public struct FishNavigationSettings
    {
        [Tooltip("魚中心與缸壁（水平方向）及障礙物的最小留白，以體長倍數表示")]
        [Min(0f)] public float ClearanceBodyLengths;

        [Tooltip("魚身水平時的上下半高（含背鰭、尾鰭），以體長倍數表示。決定魚能多貼近底砂與水面")]
        [Min(0f)] public float BodyHalfHeightBodyLengths;

        [Tooltip("貼著底砂或水面時仍能使用的俯仰角（度）。設 0 會讓貼底的魚抬不起頭、離不開底砂")]
        [Range(0f, 30f)] public float BoundaryPitch;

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

        [Tooltip("開始閃避底砂與水面的距離，以體長倍數表示。比缸壁小，底棲魚才能貼著底砂游；俯衝時另有前方探測與限速保護")]
        [Min(0f)] public float VerticalAvoidanceBodyLengths;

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
            // Fish_Basic 含尾鰭下緣約 0.22 BL、背鰭 0.25 BL；孔雀魚網格的尾鰭達 0.31 BL。
            BodyHalfHeightBodyLengths = 0.32f,
            BoundaryPitch = 6f,
            ArrivalBodyLengths = 1.8f,
            TargetInsetBodyLengths = 0.7f,
            TargetLifetime = 4f,
            LookAheadSeconds = 0.8f,
            AvoidanceBodyLengths = 1.5f,
            VerticalAvoidanceBodyLengths = 0.2f,
            AvoidanceWeight = 4f,
            MaxPitch = 25f,
            HeadingNoise = 0.12f,
            NoiseFrequency = 0.25f,
        };
    }

    /// <summary>
    /// 場景中唯一的群游管理器。Update 在主執行緒只做檢查與排程，整條管線以 Job dependency 串接：
    ///
    /// <list type="number">
    /// <item><b>gather</b>（<see cref="FishGatherJob"/>，唯讀 Transform）：受驚衰減、衝刺滑行節奏、當幀參數</item>
    /// <item><b>steer</b>（<see cref="FishGridBuildJob"/> → <see cref="FishSteerJob"/>）：期望航向與速度上限</item>
    /// <item><b>motion</b>（<see cref="FishMotionJob"/>，寫 Transform）：轉向、移動、擺尾相位、硬性夾制</item>
    /// <item>LateUpdate（主執行緒）：等 Job 完成，把擺尾參數推給 shader</item>
    /// </list>
    ///
    /// 全部在 Update 排程、LateUpdate 才取結果，中間主執行緒可以做其他事；
    /// 魚的移動仍在同一幀、渲染之前完成。Editor 驗證的 <see cref="Simulate"/> 則排程後立即完成。
    ///
    /// 物種參數只在 FishProfile 或導航設定變更時重烘（AQ-26），受驚造成的調變由 Job 每幀套上。
    /// NativeArray 只在容量不足時成長，執行期不配置記憶體。
    /// 釋放時機：OnDisable／OnDestroy；編輯模式的臨時 School 由驗證腳本呼叫 <see cref="ReleaseBuffers"/>；
    /// 另外在 assembly reload 前統一釋放所有殘留的緩衝區，避免洩漏警告。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FishSchool : MonoBehaviour
    {
        private const int InitialCapacity = 16;
        private const int StartleCapacity = 16;
        private static readonly ProfilerMarker UpdateMarker = new ProfilerMarker("Aquarium.FishSchool.Update");
        private static readonly ProfilerMarker LateUpdateMarker = new ProfilerMarker("Aquarium.FishSchool.LateUpdate");
        private static readonly ProfilerMarker SteerMarker = new ProfilerMarker("Aquarium.FishSchool.Steer");

        /// <summary>
        /// 主執行緒花在 Job 管線上的時間（gather → steer → motion 的排程加上等待完成）。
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
        [Tooltip("底砂高度場；設定後魚的底部邊界跟隨坡地（AQ-54），留空時底部是平面。")]
        [SerializeField] private SubstrateHeightfield substrate;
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

        [Header("水草軟障礙（AQ-74）")]
        [Tooltip("水草清單；未指定時沒有軟障礙（不自動搜尋，驗證用的暫時魚群才不會受場景水草影響）")]
        [SerializeField] private PlantField plants;
        [Tooltip("在茂密水草冠層以下時，往稀疏處與冠層上方偏移的權重；0 = 關閉")]
        [Min(0f)] [SerializeField] private float plantAvoidWeight = 1.6f;
        [Tooltip("完全在茂密水草中時，速度上限是爆發速度的幾倍")]
        [Range(0.1f, 1f)] [SerializeField] private float plantSpeedFactor = 0.45f;

        [Header("進食（AQ-121）")]
        [Tooltip("飼料；未指定時魚不進食（不自動搜尋，驗證用的暫時魚群才不會受場景的飼料影響）")]
        [SerializeField] private Water.FoodFlakes food;
        [Tooltip("察覺飼料的距離（公尺）")]
        [Min(0f)] [SerializeField] private float feedDetectRadius = 0.45f;
        [Tooltip("魚中心離飼料小於「頭尾力臂 + 這個距離」就算吃到（公尺）")]
        [Min(0.001f)] [SerializeField] private float feedEatDistance = 0.012f;
        [Tooltip("追飼料時的興奮程度，以受驚的速度加成套在游速上（0.3 以上會變成強制衝刺）")]
        [Range(0f, 0.29f)] [SerializeField] private float feedExcitement = 0.25f;
        [Tooltip("每條魚一餐最多吃幾片；吃飽後要消化一段時間才會再追飼料。一份飼料約 20 片，示範缸 19 條魚：" +
                 "一片時中上層的魚吃不完，剩下的沉到底砂給鼠魚")]
        [Min(1f)] [SerializeField] private float feedCapacity = 1f;
        [Tooltip("開飯訊號（倒飼料）期間察覺飼料的距離（公尺）：涵蓋整個魚缸，對面的魚也會游過來")]
        [Min(0f)] [SerializeField] private float feedCallRadius = 1.5f;
        [Tooltip("開飯訊號時離落點較遠的魚衝過去的興奮程度（0.3 以上為連續衝刺）；接近落點後回到 feedExcitement")]
        [Range(0f, 1f)] [SerializeField] private float feedCallExcitement = 0.4f;
        [Tooltip("消化一片飼料所需的秒數")]
        [Min(1f)] [SerializeField] private float digestSeconds = 120f;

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
        public SubstrateHeightfield Substrate => substrate;

        // 主執行緒專用的管理端參照。
        [System.NonSerialized] private FishAgent[] agents;
        // 每條魚的健康元件（AQ-113），可為 null（沒有水質系統的場景）；每幀讀一次寫進 vitality。
        [System.NonSerialized] private FishHealth[] healths;
        [System.NonSerialized] private Transform[] transforms;
        [System.NonSerialized] private FishMotor[] motors;
        [System.NonSerialized] private FishProfile[] profiles;
        // 各條魚上次烘參數時的 FishProfile.Version，不同就重烘。
        [System.NonSerialized] private int[] bakedVersions;
        [System.NonSerialized] private int navigationVersion;
        [System.NonSerialized] private int bakedNavigationVersion;
        [System.NonSerialized] private float maxNeighborRadius;
        [System.NonSerialized] private float lastDeltaTime;
        /// <summary>每條魚這一步吃到的飼料槽位（AQ-121），沒吃到為 −1。</summary>
        [System.NonSerialized] private NativeArray<int> eaten;
        /// <summary>從 FoodFlakes 複製來的飼料位置與槽位，steer Job 只讀這份。</summary>
        [System.NonSerialized] private NativeArray<Unity.Mathematics.float4> foodPoints;
        [System.NonSerialized] private NativeArray<int> foodSlots;
        /// <summary>這一步的 steer 有讀飼料，Job 完成後要處理吃掉的飼料。</summary>
        [System.NonSerialized] private bool feedingScheduled;
        private const int FoodCapacity = 256;
        /// <summary>登記後還沒放進夾制範圍的魚（AQ-120）。</summary>
        private readonly List<FishAgent> unsettled = new List<FishAgent>();

        // 與上面的陣列同順序；Unregister 的「以最後一個槽位填補」正好對應 RemoveAtSwapBack。
        [System.NonSerialized] private TransformAccessArray transformAccess;

        // SoA：每個索引對應一條魚，全部是 Persistent 的 NativeArray，給 Burst Job 讀寫。
        [System.NonSerialized] private int capacity;
        [System.NonSerialized] private NativeArray<float3> positions;
        [System.NonSerialized] private NativeArray<float3> forwards;
        [System.NonSerialized] private NativeArray<float> speeds;
        [System.NonSerialized] private NativeArray<FishSteeringParams> baseParameters;
        [System.NonSerialized] private NativeArray<FishSteeringParams> parameters;
        [System.NonSerialized] private NativeArray<FishMotorParams> motorParams;
        [System.NonSerialized] private NativeArray<FishMotorState> motorStates;
        [System.NonSerialized] private NativeArray<int> clamped;
        [System.NonSerialized] private NativeArray<FishNavState> navStates;
        [System.NonSerialized] private NativeArray<float3> desiredForwards;
        [System.NonSerialized] private NativeArray<float> speedLimits;
        // 每條魚的健康（AQ-113）：由 FishHealth 寫入，限制速度並傳給 shader 讓體色變淡。
        [System.NonSerialized] private NativeArray<float> vitality;
        [System.NonSerialized] private NativeArray<int> neighborCounts;
        // 逆流姿態（AQ-40）：參數每步由 FishMotor 讀出，狀態由 FishCurrentJob 推進後寫回 FishMotor。
        [System.NonSerialized] private NativeArray<FishCurrentParams> currentParams;
        [System.NonSerialized] private NativeArray<FishCurrentState> currentStates;
        // 沒有流場時交給 Job 的佔位網格：Job 的 NativeArray 欄位都必須是已配置的。
        [System.NonSerialized] private NativeArray<float3> flowPlaceholder;
        // 沒有高度場時交給 Job 的佔位高度，理由同上。
        [System.NonSerialized] private NativeArray<float> floorPlaceholder;
        // 沒有水草時交給 steer Job 的空覆蓋格（Job 內的 NativeArray 必須已配置）。
        [System.NonSerialized] private NativeArray<float2> coverPlaceholder;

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
        // 烘焙時的群組暫存（AQ-102），與 obstacles 同長度，只在容量不足時重新配置。
        [System.NonSerialized] private Object[] obstacleGroupOwners = new Object[8];
        [System.NonSerialized] private int[] obstacleGroups = new int[8];
        [System.NonSerialized] private int obstacleCount;
        // 受驚事件的環形緩衝，gather Job 直接讀。
        [System.NonSerialized] private NativeArray<StartleEvent> startles;
        [System.NonSerialized] private int nextStartle;
        [System.NonSerialized] private uint startleSequence;
        [System.NonSerialized] private float simulationTime;

        // 已排程、尚未取回結果的 gather → steer → motion 管線。
        [System.NonSerialized] private JobHandle pendingHandle;
        [System.NonSerialized] private bool pending;
        [System.NonSerialized] private long pendingAllocatedBytes;

        public float GetStartleLevel(int index)
        {
            CompletePending();
            return BuffersValid() && index >= 0 && index < count ? navStates[index].StartleLevel : 0f;
        }

        /// <summary>第 index 條魚本幀的期望航向，供 FishMotor.DesiredForward 與除錯使用。</summary>
        internal Vector3 GetDesiredForward(int index)
        {
            CompletePending();
            return BuffersValid() && index >= 0 && index < count ? (Vector3)desiredForwards[index] : Vector3.zero;
        }

        /// <summary>第 index 條魚的運動狀態，供 FishMotor 的 Speed、IsBursting 等屬性讀取。</summary>
        internal bool TryGetMotorState(int index, out FishMotorState state)
        {
            CompletePending();
            if (BuffersValid() && index >= 0 && index < count)
            {
                state = motorStates[index];
                return true;
            }
            state = default;
            return false;
        }

        public void EmitStartle(Vector3 origin, float radius, float strength = 1f)
        {
            if (!float.IsFinite(origin.x) || !float.IsFinite(origin.y) || !float.IsFinite(origin.z) ||
                !float.IsFinite(radius) || !float.IsFinite(strength) || radius <= 0f) return;
            EnsureBuffers();
            // gather Job 正在讀事件緩衝時不能寫入。
            CompletePending();
            startles[nextStartle] = new StartleEvent(origin, radius, Mathf.Clamp01(strength), simulationTime, ++startleSequence);
            nextStartle = (nextStartle + 1) % startles.Length;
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

        public void Configure(SwimBounds bounds, SubstrateHeightfield floor = null)
        {
            swimBounds = bounds;
            substrate = floor;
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
            transformAccess.Add(agentTransform);
            motors[index] = agent.Motor;
            positions[index] = agentTransform.position;
            forwards[index] = agentTransform.forward;
            // 接手 FishMotor 目前的運動狀態，註冊前後游動連續。
            motorStates[index] = agent.Motor.ExportState();
            speeds[index] = motorStates[index].Speed;
            currentParams[index] = agent.Motor.FlowParams;
            currentStates[index] = agent.Motor.FlowPose;
            Bake(index, profile);
            parameters[index] = baseParameters[index];
            navStates[index] = FishNavState.Create(agent.Seed);
            desiredForwards[index] = agentTransform.forward;
            speedLimits[index] = float.PositiveInfinity;
            healths[index] = agent.TryGetComponent<FishHealth>(out var health) ? health : null;
            vitality[index] = health != null ? health.Value : 1f;
            neighborCounts[index] = 0;
            clamped[index] = 0;
            count++;
            agent.Index = index;
            RefreshMaxNeighborRadius();
            unsettled.Add(agent);
            Wallpaper.WallpaperChangeBus.Notify();
            return index;
        }

        /// <summary>
        /// 新登記的魚（讀檔、購買、場景初始）在第一次模擬前放進硬性夾制的範圍（AQ-120）：
        /// 俯仰收回一般上限、位置依留白與底砂移進範圍內。這是擺放，不是導航失誤，不計入 <see cref="HardClampCount"/>。
        /// 例如存檔時正吸附缸壁的鼠魚（抬頭 60°、貼著玻璃），讀檔後行為從滑行開始，用一般留白一定會被夾回。
        /// </summary>
        private void SettleRegistered(in FishWaterVolume water)
        {
            foreach (var agent in unsettled)
            {
                if (agent == null || agent.Index < 0 || agent.Index >= count || agents[agent.Index] != agent) continue;
                var index = agent.Index;
                var steering = baseParameters[index];
                var fishTransform = transforms[index];
                quaternion rotation = fishTransform.rotation;
                var tangent = steering.MaxPitchTangent;
                FishMotion.ClampPitch(ref rotation, tangent / math.sqrt(1f + tangent * tangent));
                var position = FishMotionJob.ClampInside(water, steering, fishTransform.position, FishMotion.Forward(rotation));
                fishTransform.SetPositionAndRotation(position, rotation);
                positions[index] = position;
                forwards[index] = FishMotion.Forward(rotation);
                desiredForwards[index] = forwards[index];
            }
            unsettled.Clear();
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

            // 運動狀態交還給 FishMotor，回到單魚模式時不會從頭開始。
            if (motors[index] != null)
            {
                motors[index].ImportState(motorStates[index]);
                motors[index].FlowPose = currentStates[index];
            }

            // 以最後一個槽位填補空缺，維持陣列前段連續，不需要搬動其餘元素。
            var last = --count;
            transformAccess.RemoveAtSwapBack(index);
            if (index != last)
            {
                agents[index] = agents[last];
                healths[index] = healths[last];
                transforms[index] = transforms[last];
                motors[index] = motors[last];
                profiles[index] = profiles[last];
                bakedVersions[index] = bakedVersions[last];
                positions[index] = positions[last];
                forwards[index] = forwards[last];
                speeds[index] = speeds[last];
                baseParameters[index] = baseParameters[last];
                parameters[index] = parameters[last];
                motorParams[index] = motorParams[last];
                motorStates[index] = motorStates[last];
                currentParams[index] = currentParams[last];
                currentStates[index] = currentStates[last];
                navStates[index] = navStates[last];
                desiredForwards[index] = desiredForwards[last];
                speedLimits[index] = speedLimits[last];
                vitality[index] = vitality[last];
                neighborCounts[index] = neighborCounts[last];
                clamped[index] = clamped[last];
                agents[index].Index = index;
            }
            agents[last] = null;
            transforms[last] = null;
            motors[last] = null;
            profiles[last] = null;
            agent.Index = -1;
            RefreshMaxNeighborRadius();
            Wallpaper.WallpaperChangeBus.Notify();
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
                var before = Aquarium.Settings.ManagedAllocationCounter.Read();
                BeginSimulation(Time.deltaTime);
                pendingAllocatedBytes = Aquarium.Settings.ManagedAllocationCounter.Delta(before);
            }
        }

        private void LateUpdate()
        {
            using (LateUpdateMarker.Auto())
            {
                var before = Aquarium.Settings.ManagedAllocationCounter.Read();
                EndSimulation();
                LastUpdateAllocatedBytes = pendingAllocatedBytes >= 0 && before >= 0 ? pendingAllocatedBytes + Aquarium.Settings.ManagedAllocationCounter.Delta(before) : -1;
                pendingAllocatedBytes = 0;
            }
        }

        /// <summary>第 index 條魚的 Transform（觀賞攝影機挑選拍攝目標用，AQ-79）。</summary>
        public Transform FishAt(int index) => index >= 0 && index < count ? transforms[index] : null;

        /// <summary>第 index 條魚的健康（AQ-113，0～1）。</summary>
        public float GetVitality(int index)
        {
            CompletePending();
            return BuffersValid() && index >= 0 && index < count ? vitality[index] : 1f;
        }

        /// <summary>魚在登記之後才加上 FishHealth 時（例如水質系統替示範魚補上）由 FishHealth 呼叫。</summary>
        internal void AttachHealth(FishAgent agent, FishHealth health)
        {
            if (!BuffersValid() || agent == null) return;
            var index = agent.Index;
            if (index >= 0 && index < count && agents[index] == agent) healths[index] = health;
        }

        /// <summary>登記中的障礙物數量與第 index 個障礙物（放魚時避開造景物用，AQ-118）。</summary>
        public int ObstacleCount => obstacleCount;
        public SwimObstacle ObstacleAt(int index) => index >= 0 && index < obstacleCount ? obstacles[index] : null;

        /// <summary>指定作為軟障礙的水草清單（AQ-74）；null = 關閉。</summary>
        public void SetPlants(PlantField plantField) => plants = plantField;

        /// <summary>
        /// 魚推開水草用（AQ-74）：寫入每條魚這一幀開始時的位置與體長（xyz, w）、前進方向與速度（xyz, w），
        /// 回傳寫入的條數（不超過陣列長度）。會先等排程中的 Job 完成。
        /// </summary>
        public int WriteBodies(NativeArray<float4> positionLength, NativeArray<float4> forwardSpeed)
        {
            CompletePending();
            if (!positions.IsCreated || !parameters.IsCreated) return 0;
            var n = math.min(count, math.min(positionLength.Length, forwardSpeed.Length));
            for (var i = 0; i < n; i++)
            {
                positionLength[i] = new float4(positions[i], parameters[i].BodyLength);
                forwardSpeed[i] = new float4(forwards[i], speeds[i]);
            }
            return n;
        }

        /// <summary>完整推進一步並立即取回結果。Editor 驗證以固定步長重現整群的移動。</summary>
        internal void Simulate(float deltaTime)
        {
            BeginSimulation(deltaTime);
            EndSimulation();
        }

        /// <summary>檢查參數是否需要重烘，然後排程 gather → steer → motion。</summary>
        private void BeginSimulation(float deltaTime)
        {
            lastDeltaTime = deltaTime;
            // 開飯訊號以模擬時間倒數（遊戲暫停或加速時跟著變）。
            feedCallRemaining = Mathf.Max(0f, feedCallRemaining - deltaTime);
            EnsureBuffers();
            CompletePending();
            // 主執行緒每幀唯一的逐魚工作：確認魚還在，以及 Profile 是否換過或被修改過。
            var rebaked = false;
            var navigationChanged = bakedNavigationVersion != navigationVersion;
            for (var i = count - 1; i >= 0; i--)
            {
                var motor = motors[i];
                var profile = motor != null ? motor.Profile : null;
                if (profile == null)
                {
                    Unregister(agents[i]);
                    continue;
                }
                if (navigationChanged || profile != profiles[i] || profile.Version != bakedVersions[i])
                {
                    Bake(i, profile);
                    rebaked = true;
                }
                // 水流姿態參數在 FishMotor 的 Inspector，每步讀一次即時生效（只是欄位讀取）。
                currentParams[i] = motor.FlowParams;
                // 健康（AQ-113）：同樣只是欄位讀取，Inspector 改數值即時生效。
                var health = healths[i];
                vitality[i] = health != null ? health.Value : 1f;
            }
            bakedNavigationVersion = navigationVersion;
            if (rebaked) RefreshMaxNeighborRadius();
            if (count == 0) return;

            if (deltaTime <= 0f) return;

            var steerStart = System.Diagnostics.Stopwatch.GetTimestamp();

            // 沒有水域資訊時不做 steering，讓魚沿現有航向自由游，與 AQ-16 的約定一致。
            var hasSteering = swimBounds != null;
            // 坡地底砂（AQ-54）：高度場的取樣器交給 steer 與 motion Job，完成前不重建高度。
            var floor = hasSteering && substrate != null ? substrate.CreateSampler() : default;
            if (!floor.Valid) floor = new HeightfieldSampler { Heights = floorPlaceholder };
            var water = hasSteering ? new FishWaterVolume(swimBounds.WorldBounds, floor) : new FishWaterVolume(default, floor);
            if (hasSteering) SettleRegistered(water);
            else unsettled.Clear();

            // ① gather：唯讀 Transform，推進受驚與速度節奏，套上當幀的受驚調變。
            var handle = new FishGatherJob
            {
                DeltaTime = deltaTime,
                SimulationTime = simulationTime,
                Startles = startles,
                MotorParams = motorParams,
                BaseParameters = baseParameters,
                MotorStates = motorStates,
                NavStates = navStates,
                Parameters = parameters,
                Positions = positions,
                Forwards = forwards,
                Speeds = speeds,
            }.ScheduleReadOnly(transformAccess, 16);
            simulationTime += deltaTime;

            // 水草覆蓋格（AQ-74）：茂密水草是軟障礙物。
            var plantField = hasSteering && plantAvoidWeight > 0f ? plants : null;
            var cover = plantField != null ? plantField.CreateCoverSampler() : default;
            var coverValid = cover.Valid;
            if (!coverValid) cover = new PlantCoverSampler { Cells = coverPlaceholder };
            cover.AvoidWeight = plantAvoidWeight;
            cover.SpeedFactor = plantSpeedFactor;
            if (hasSteering)
            {
                BakeObstacles();

                // ② steer：網格建表 → 每條魚平行計算。
                var gridActive = useSpatialGrid && count >= FishNeighborGrid.MinFishCount;
                if (gridActive)
                {
                    PrepareGrid(water);
                    handle = new FishGridBuildJob
                    {
                        Count = count,
                        Grid = grid,
                        Positions = positions,
                        CellStart = cellStart,
                        CellFish = cellFish,
                    }.Schedule(handle);
                }
                // 進食（AQ-121）：飼料位置複製到自己的緩衝區，Job 執行期間 FoodFlakes 照常更新也不衝突。
                var foodCount = food != null && food.isActiveAndEnabled ? food.CopyFood(foodPoints, foodSlots) : 0;
                feedingScheduled = true;
                handle = new FishSteerJob
                {
                    Food = new FishFoodSampler
                    {
                        Points = foodPoints,
                        Slots = foodSlots,
                        Count = foodCount,
                        DetectRadius = feedCallRemaining > 0f ? Mathf.Max(feedDetectRadius, feedCallRadius) : feedDetectRadius,
                        EatDistance = feedEatDistance,
                        Excitement = feedExcitement,
                        Capacity = feedCapacity,
                        DigestRate = 1f / digestSeconds,
                        CallActive = feedCallRemaining > 0f,
                        CallPoint = feedCallPoint,
                        CallExcitement = feedCallExcitement,
                    },
                    Eaten = eaten,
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
                    Cover = cover,
                    CellStart = cellStart,
                    CellFish = cellFish,
                    NavStates = navStates,
                    DesiredForwards = desiredForwards,
                    SpeedLimits = speedLimits,
                    Vitality = vitality,
                    NeighborCounts = neighborCounts,
                    NeighborIndices = neighborIndices,
                    NeighborSqrDistances = neighborSqrDistances,
                }.Schedule(count, 8, handle);
            }

            // ③ motion：轉向、前進、擺尾相位與硬性夾制，直接寫回 Transform。
            pendingHandle = new FishMotionJob
            {
                DeltaTime = deltaTime,
                HasSteering = hasSteering,
                Water = water,
                MotorParams = motorParams,
                Parameters = parameters,
                DesiredForwards = desiredForwards,
                SpeedLimits = speedLimits,
                MotorStates = motorStates,
                NavStates = navStates,
                Clamped = clamped,
            }.Schedule(transformAccess, handle);

            // ④ 逆流姿態（AQ-40）：motion 後唯讀 Transform，在 Job 內取樣流場。
            var flowField = Water.WaterFlowField.Find(hasSteering ? swimBounds.WorldBounds.center : transforms[0].position);
            var flow = flowField != null ? flowField.CreateSampler() : default;
            if (!flow.Valid) flow = new Water.FlowGridSampler { Previous = flowPlaceholder, Current = flowPlaceholder };
            pendingHandle = new FishCurrentJob
            {
                DeltaTime = deltaTime,
                Flow = flow,
                Params = currentParams,
                States = currentStates,
            }.ScheduleReadOnly(transformAccess, 16, pendingHandle);
            if (flow.Valid) flowField.AddReader(pendingHandle);
            if (coverValid) plantField.AddCoverReader(pendingHandle);
            if (floor.Valid) substrate.AddReader(pendingHandle);
            JobHandle.ScheduleBatchedJobs();
            LastSteerMilliseconds = ElapsedMilliseconds(steerStart);
            pending = true;
        }

        /// <summary>等整條 Job 管線完成，累計硬性夾制，並把擺尾參數推給 shader。</summary>
        private void EndSimulation()
        {
            if (!pending) return;
            var waitStart = System.Diagnostics.Stopwatch.GetTimestamp();
            using (SteerMarker.Auto()) pendingHandle.Complete();
            pending = false;
            LastSteerMilliseconds += ElapsedMilliseconds(waitStart);

            // 吃掉的飼料（AQ-121）：同一片被兩條魚同時吃到時，Consume 只算第一次。
            if (feedingScheduled && food != null)
                for (var i = 0; i < count; i++)
                    if (eaten[i] >= 0) food.Consume(eaten[i]);
            feedingScheduled = false;

            // MaterialPropertyBlock 只能在主執行緒設定，這是 scatter 唯一留在主執行緒的部分。
            for (var i = 0; i < count; i++)
            {
                HardClampCount += clamped[i];
                var state = motorStates[i];
                motors[i].FlowPose = currentStates[i];
                motors[i].PushToShader(state.Phase, motorParams[i].WaveAmplitude, state.TurnBend, vitality[i], state.TailTurnBend);
                EmitSandPuffs(i);
            }
        }

        /// <summary>
        /// 翻土揚沙（AQ-98）：底棲魚頭朝下翻土時，每 0.35 秒從吻部噴出幾顆細砂。
        /// 場景沒有 SandPuffs 時不做事；nav 狀態在 Job 完成後才讀，時間以模擬時間計算，與幀率無關。
        /// </summary>
        private void EmitSandPuffs(int index)
        {
            var puffs = Water.SandPuffs.Active;
            if (puffs == null) return;
            var nav = navStates[index];
            if (nav.Behavior != FishBehavior.Forage || nav.BehaviorPhase != 1) return;
            const float interval = 0.35f;
            if (math.floor(nav.Elapsed / interval) == math.floor((nav.Elapsed - lastDeltaTime) / interval)) return;
            var fish = transforms[index];
            puffs.Emit(fish.position + fish.forward * baseParameters[index].PitchReach, 3);
        }

        /// <summary>第 index 條魚的底棲行為（AQ-98）：目前狀態與翻土、吸附缸壁、上浮換氣的累計次數。驗證用。</summary>
        [System.NonSerialized] private float feedCallRemaining;
        [System.NonSerialized] private Vector3 feedCallPoint;

        /// <summary>開飯訊號是否還有效（驗證用）。</summary>
        public bool FeedCallActive => feedCallRemaining > 0f;

        /// <summary>
        /// 開飯訊號（倒飼料）：seconds 秒內，還沒吃飽的中上層魚會游到 point 下方等飼料，並從整缸察覺飼料。
        /// 以模擬時間倒數（暫停或加速時跟著遊戲時間）。
        /// </summary>
        public void CallToFood(Vector3 point, float seconds)
        {
            feedCallPoint = point;
            feedCallRemaining = Mathf.Max(feedCallRemaining, seconds);
        }

        /// <summary>飼料（AQ-121）；null = 不進食。</summary>
        public Water.FoodFlakes Food
        {
            get => food;
            set => food = value;
        }

        /// <summary>目前的受驚程度（0～1，AQ-127 個體資訊卡用）。</summary>
        public float StartleLevelOf(int index)
        {
            CompletePending();
            return BuffersValid() && index >= 0 && index < count ? navStates[index].StartleLevel : 0f;
        }

        /// <summary>進食狀態（AQ-121）：吃掉的片數、這一步是否在追飼料、飽足度。</summary>
        public bool TryGetFeedInfo(int index, out int feedCount, out bool feeding, out float satiety)
        {
            CompletePending();
            feedCount = 0;
            feeding = false;
            satiety = 0f;
            if (!BuffersValid() || index < 0 || index >= count) return false;
            var nav = navStates[index];
            feedCount = nav.FeedCount;
            feeding = nav.FeedLevel > 0f;
            satiety = nav.Satiety;
            return true;
        }

        public bool TryGetBehaviorInfo(int index, out int behavior, out int phase, out int forageCount, out int clingCount, out int breatheCount)
        {
            CompletePending();
            behavior = phase = forageCount = clingCount = breatheCount = 0;
            if (!BuffersValid() || index < 0 || index >= count) return false;
            var nav = navStates[index];
            behavior = nav.Behavior;
            phase = nav.BehaviorPhase;
            forageCount = nav.ForageCount;
            clingCount = nav.ClingCount;
            breatheCount = nav.BreatheCount;
            return true;
        }

        private static double ElapsedMilliseconds(long start) =>
            (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        /// <summary>有排程中的 Job 就等它完成。任何主執行緒存取 NativeArray 之前都要先呼叫。</summary>
        private void CompletePending()
        {
            if (!pending) return;
            pendingHandle.Complete();
            // shader 推送留給 EndSimulation；這裡只保證陣列可以安全讀寫。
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
            if (obstacleGroups.Length < obstacleCount)
            {
                System.Array.Resize(ref obstacleGroups, obstacles.Length);
                System.Array.Resize(ref obstacleGroupOwners, obstacles.Length);
            }

            // 依群組重排（AQ-102）：同一個造景物的避障盒相鄰，steering 逐組合併推力，Job 內不必配置暫存。
            var groupCount = 0;
            for (var i = 0; i < obstacleCount; i++)
            {
                var owner = obstacles[i].GroupOwner;
                var group = 0;
                while (group < groupCount && obstacleGroupOwners[group] != owner) group++;
                if (group == groupCount) obstacleGroupOwners[groupCount++] = owner;
                obstacleGroups[i] = group;
            }
            var write = 0;
            for (var group = 0; group < groupCount; group++)
            for (var i = 0; i < obstacleCount; i++)
            {
                if (obstacleGroups[i] != group) continue;
                var data = obstacles[i].Bake();
                data.Group = group;
                obstacleData[write++] = data;
            }
            System.Array.Clear(obstacleGroupOwners, 0, groupCount);
        }

        /// <summary>
        /// 依水域與目前最大的感知半徑決定網格尺寸，並確保緩衝區夠大。
        /// 格子涵蓋完整水域（不扣留白），硬夾回之前短暫出界的魚會落在邊緣格子。
        /// </summary>
        private void PrepareGrid(in FishWaterVolume water)
        {
            grid = new FishNeighborGrid(water.Center - water.Extents, water.Extents * 2f, maxNeighborRadius);
            var needed = grid.CellCount + 1;
            if (cellStart.Length < needed) Resize(ref cellStart, needed, 0);
        }

        /// <summary>
        /// 把第 index 條魚的 FishProfile 烘成 Job 用的參數。只在註冊、換 Profile、
        /// Profile 或導航設定被修改時呼叫，不是每幀（AQ-26）。
        /// 物件縮放也在這時讀取，執行期改變魚的縮放不會被偵測到。
        /// </summary>
        private void Bake(int index, FishProfile profile)
        {
            var scale = transforms[index].lossyScale;
            var maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            profiles[index] = profile;
            bakedVersions[index] = profile.Version;
            // 個體差異（AQ-146）：體長與速度依每條魚的常態分布值縮放。
            var values = motors[index] != null ? motors[index].Individual : FishIndividual.Neutral;
            baseParameters[index] = new FishSteeringParams(profile, navigation, maxScale, GetSpeciesIndex(profile), 0f, values.Size, values.Speed);
            motorParams[index] = new FishMotorParams(profile, values.Size, values.Speed);
        }

        /// <summary>網格格子邊長取所有魚中最大的感知半徑；感知半徑不受受驚影響，只在重烘時更新。</summary>
        private void RefreshMaxNeighborRadius()
        {
            maxNeighborRadius = 0f;
            for (var i = 0; i < count; i++) maxNeighborRadius = Mathf.Max(maxNeighborRadius, baseParameters[i].NeighborRadius);
        }

        /// <summary>Inspector 修改導航設定時，下一步重烘所有魚的參數。</summary>
        private void OnValidate() => navigationVersion++;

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
                   bakedVersions != null && bakedVersions.Length == capacity &&
                   transformAccess.isCreated && transformAccess.length == count &&
                   positions.IsCreated && positions.Length == capacity &&
                   currentParams.IsCreated && currentParams.Length == capacity &&
                   currentStates.IsCreated && currentStates.Length == capacity && flowPlaceholder.IsCreated &&
                   floorPlaceholder.IsCreated && coverPlaceholder.IsCreated &&
                   startles.IsCreated &&
                   neighborIndices.IsCreated && neighborIndices.Length == capacity * FishSteering.NeighborStride &&
                   cellFish.IsCreated && cellStart.IsCreated && obstacleData.IsCreated &&
                   eaten.IsCreated && eaten.Length == capacity && foodPoints.IsCreated && foodSlots.IsCreated &&
                   speciesCatalog != null && speciesCount <= speciesCatalog.Length &&
                   obstacles != null && obstacleCount <= obstacles.Length;
        }

        /// <summary>
        /// 等 Job 完成並釋放所有 NativeArray。可重複呼叫。
        /// 編輯模式不會執行 OnDisable／OnDestroy，驗證腳本建立的臨時 School 要明確呼叫這個方法。
        /// </summary>
        internal void ReleaseBuffers()
        {
            if (pending)
            {
                pendingHandle.Complete();
                pending = false;
            }
            if (transformAccess.isCreated) transformAccess.Dispose();
            transformAccess = default;
            Dispose(ref positions);
            Dispose(ref forwards);
            Dispose(ref speeds);
            Dispose(ref baseParameters);
            Dispose(ref parameters);
            Dispose(ref motorParams);
            Dispose(ref motorStates);
            Dispose(ref currentParams);
            Dispose(ref currentStates);
            Dispose(ref flowPlaceholder);
            Dispose(ref floorPlaceholder);
            Dispose(ref coverPlaceholder);
            Dispose(ref clamped);
            Dispose(ref startles);
            Dispose(ref navStates);
            Dispose(ref desiredForwards);
            Dispose(ref speedLimits);
            Dispose(ref vitality);
            Dispose(ref neighborCounts);
            Dispose(ref neighborIndices);
            Dispose(ref neighborSqrDistances);
            Dispose(ref cellStart);
            Dispose(ref cellFish);
            Dispose(ref obstacleData);
            Dispose(ref eaten);
            Dispose(ref foodPoints);
            Dispose(ref foodSlots);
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
            System.Array.Resize(ref healths, newCapacity);
            System.Array.Resize(ref transforms, newCapacity);
            System.Array.Resize(ref motors, newCapacity);
            System.Array.Resize(ref profiles, newCapacity);
            System.Array.Resize(ref bakedVersions, newCapacity);
            if (!transformAccess.isCreated) transformAccess = new TransformAccessArray(newCapacity);
            else transformAccess.capacity = newCapacity;
            Resize(ref positions, newCapacity, keep);
            Resize(ref forwards, newCapacity, keep);
            Resize(ref speeds, newCapacity, keep);
            Resize(ref baseParameters, newCapacity, keep);
            Resize(ref parameters, newCapacity, keep);
            Resize(ref motorParams, newCapacity, keep);
            Resize(ref motorStates, newCapacity, keep);
            Resize(ref currentParams, newCapacity, keep);
            Resize(ref currentStates, newCapacity, keep);
            if (!flowPlaceholder.IsCreated) Resize(ref flowPlaceholder, 8, 0);
            if (!floorPlaceholder.IsCreated) Resize(ref floorPlaceholder, 4, 0);
            if (!coverPlaceholder.IsCreated) Resize(ref coverPlaceholder, 1, 0);
            Resize(ref clamped, newCapacity, keep);
            if (!startles.IsCreated) Resize(ref startles, StartleCapacity, 0);
            Resize(ref navStates, newCapacity, keep);
            Resize(ref desiredForwards, newCapacity, keep);
            Resize(ref speedLimits, newCapacity, keep);
            Resize(ref vitality, newCapacity, keep);
            Resize(ref neighborCounts, newCapacity, keep);
            Resize(ref neighborIndices, newCapacity * FishSteering.NeighborStride, 0);
            Resize(ref neighborSqrDistances, newCapacity * FishSteering.NeighborStride, 0);
            Resize(ref cellFish, newCapacity, 0);
            if (!cellStart.IsCreated) Resize(ref cellStart, 1, 0);
            if (!obstacleData.IsCreated) Resize(ref obstacleData, 8, 0);
            Resize(ref eaten, newCapacity, 0);
            if (!foodPoints.IsCreated) Resize(ref foodPoints, FoodCapacity, 0);
            if (!foodSlots.IsCreated) Resize(ref foodSlots, FoodCapacity, 0);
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

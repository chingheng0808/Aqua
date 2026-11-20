using Unity.Burst;
using Unity.Collections;
using Aquarium.Water;
using Unity.Mathematics;
using UnityEngine.Jobs;

namespace Aquarium.Fish
{
    /// <summary>
    /// gather（AQ-26）：唯讀取出 Transform，推進受驚衰減與衝刺滑行節奏，
    /// 並由基準參數調變出當幀的 steering 參數。以 ScheduleReadOnly 排程。
    ///
    /// 注意：IJobParallelForTransform 以「階層根節點」為單位分配工作執行緒，
    /// 測試場景的魚都掛在同一個 Fish 節點下，所以實際上只在一條工作執行緒上跑；
    /// 已經是 Burst 且不佔主執行緒，魚數不大時不值得為此打散階層。
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct FishGatherJob : IJobParallelForTransform
    {
        public float DeltaTime;
        /// <summary>本步推進前的模擬時間，判斷受驚事件是否仍有效。</summary>
        public float SimulationTime;

        [ReadOnly] public NativeArray<StartleEvent> Startles;
        [ReadOnly] public NativeArray<FishMotorParams> MotorParams;
        [ReadOnly] public NativeArray<FishSteeringParams> BaseParameters;

        public NativeArray<FishMotorState> MotorStates;
        public NativeArray<FishNavState> NavStates;
        public NativeArray<FishSteeringParams> Parameters;
        public NativeArray<float3> Positions;
        public NativeArray<float3> Forwards;
        public NativeArray<float> Speeds;

        public void Execute(int index, TransformAccess transform)
        {
            float3 position = transform.position;
            var forward = FishMotion.Forward(transform.rotation);
            var motorParams = MotorParams[index];

            var nav = NavStates[index];
            UpdateStartle(ref nav, position, forward, motorParams.StartleDecayRate);
            NavStates[index] = nav;

            // 先推進速度節奏再 steer：steering 的探測距離依賴本幀速度，
            // 順序反過來會讓魚晚一幀才開始轉彎。
            var state = MotorStates[index];
            // 追飼料時（AQ-121）以進食的興奮程度提高游速；只用在速度節奏，不影響群游緊密度與轉向。
            FishMotion.TickSpeed(ref state, motorParams, math.max(nav.StartleLevel, nav.FeedLevel), DeltaTime);
            MotorStates[index] = state;

            Positions[index] = position;
            Forwards[index] = forward;
            Speeds[index] = state.Speed;
            // 底棲行為（AQ-98）調整留白與俯仰上限；motion Job 的硬性夾制讀同一份參數，兩邊一致。
            Parameters[index] = BaseParameters[index].WithStartle(nav.StartleLevel).WithBehavior(nav, forward.y);
        }

        private void UpdateStartle(ref FishNavState state, float3 position, float3 forward, float decayRate)
        {
            state.StartleLevel *= math.exp(-decayRate * DeltaTime);
            var lastSeen = state.LastStartleSequence;
            for (var e = 0; e < Startles.Length; e++)
            {
                var stimulus = Startles[e];
                if (stimulus.Sequence == 0 || stimulus.Sequence <= state.LastStartleSequence ||
                    SimulationTime - stimulus.StartTime > .15f) continue;
                lastSeen = math.max(lastSeen, stimulus.Sequence);
                var offset = position - (float3)stimulus.Origin;
                // 二次衰減：半徑內大部分範圍都維持明顯的驚嚇，只在邊緣快速落到 0。
                // 線性衰減會讓缸中段的魚只分到 0.2～0.3，看起來幾乎沒有反應。
                var normalized = math.saturate(math.length(offset) / stimulus.Radius);
                var level = stimulus.Strength * (1f - normalized * normalized);
                if (level <= state.StartleLevel) continue;
                state.StartleLevel = level;
                state.FleeDirection = math.lengthsq(offset) > 1e-10f ? math.normalize(offset) : forward;
            }
            state.LastStartleSequence = lastSeen;
        }
    }

    /// <summary>
    /// scatter（AQ-26）：依 steer 結果轉向、限速、前進、推進擺尾相位，
    /// 最後把魚夾回缸內作為保險，直接寫回 Transform。
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct FishMotionJob : IJobParallelForTransform
    {
        public float DeltaTime;
        /// <summary>沒有水域資訊時不 steer，魚沿現有航向自由游，也不夾制。</summary>
        public bool HasSteering;
        public FishWaterVolume Water;

        [ReadOnly] public NativeArray<FishMotorParams> MotorParams;
        [ReadOnly] public NativeArray<FishSteeringParams> Parameters;
        [ReadOnly] public NativeArray<float3> DesiredForwards;
        [ReadOnly] public NativeArray<float> SpeedLimits;

        public NativeArray<FishMotorState> MotorStates;
        public NativeArray<FishNavState> NavStates;
        /// <summary>本步是否觸發硬性夾制，主執行緒累加成 HardClampCount。</summary>
        public NativeArray<int> Clamped;

        public void Execute(int index, TransformAccess transform)
        {
            var state = MotorStates[index];
            var motorParams = MotorParams[index];
            var nav = NavStates[index];
            quaternion rotation = transform.rotation;

            var previousForward = FishMotion.Forward(rotation);
            var desired = HasSteering ? DesiredForwards[index] : previousForward;
            FishMotion.TickHeading(ref state, ref rotation, desired, motorParams, nav.StartleLevel, DeltaTime);
            if (HasSteering && motorParams.TurnRampSeconds > 0f)
            {
                var steering = Parameters[index];
                var pitchLimit = steering.MaxPitchTangent * math.rsqrt(1f + steering.MaxPitchTangent * steering.MaxPitchTangent);
                if (FishMotion.ClampPitch(ref rotation, pitchLimit)) state.HeadingRate.y = 0f;
            }
            if (HasSteering) state.Speed = math.min(state.Speed, SpeedLimits[index]);
            var step = state.Speed * DeltaTime;
            var position = (float3)transform.position + FishMotion.Forward(rotation) * step;
            FishMotion.TickPhase(ref state, motorParams, DeltaTime);

            var clamped = 0;
            if (HasSteering)
            {
                var steering = Parameters[index];
                var heading = FishMotion.Forward(rotation);
                var limited = ClampInside(Water, steering, position, heading);
                var correction = limited - position;
                if (math.lengthsq(correction) > 1e-12f)
                {
                    position = limited;
                    // 底砂接觸（AQ-120）：貼底的魚在起伏的底砂上前進或轉身時，身體被底砂往上托，這是沿著底砂滑動，
                    // 不是導航失誤 —— 只要抬升不超過魚體本步實際移動的距離（前進距離加上頭尾掃過的弧長），
                    // 就照樣修正位置但不計入硬夾回。缸壁、水面與超過這個距離的抬升仍算硬夾回。
                    var turn = math.acos(math.clamp(math.dot(previousForward, heading), -1f, 1f));
                    var contact = step + steering.PitchReach * turn;
                    var floorContact = math.lengthsq(correction.xz) <= 1e-12f && correction.y > 0f && correction.y <= contact + 1e-5f;
                    if (!floorContact)
                    {
                        clamped = 1;
                        // 外部移動或改變邊界後重新選點，平常不依賴這個保險轉向。
                        nav.TargetAge = steering.TargetLifetime;
                        NavStates[index] = nav;
                    }
                }
                // 姿態的保險：steering 已依離底距離限制俯仰並提早減速，這裡只修正離散步長的些微超出。
                // 放平身體而不是把魚往上推，所以不算硬夾回。
                if (FishMotion.ClampPitch(ref rotation, Water.MaxPitchSine(position.y, Water.FloorAt(position, steering.PitchReach), steering)))
                    state.HeadingRate.y = 0f;
            }

            transform.SetPositionAndRotation(position, rotation);
            MotorStates[index] = state;
            Clamped[index] = clamped;
        }

        /// <summary>
        /// 硬性夾制的範圍：缸壁與水面依留白內縮；坡地（AQ-54）只保證魚體不穿進底砂 —— 中心、頭、尾三點各自的下緣
        /// （該點高度減半身高，頭尾依俯仰上下位移）不低於各自底下的底砂。比 steering 的留白寬，
        /// 魚沿上坡游時 steering 的些微延遲不會觸發硬夾回。
        /// 先前把三點中最高的底砂配上最大的頭尾下沉（AQ-120 前），在陡的起伏上會把貼底爬坡的鼠魚整條抬離底砂約 1 cm 並持續夾回；
        /// 逐點計算與驗證的「魚體下緣」定義一致，也一定不比先前嚴。
        /// 新登記的魚也以此放進範圍內（<see cref="FishSchool"/>，AQ-120），兩邊規則一致。
        /// </summary>
        internal static float3 ClampInside(in FishWaterVolume water, in FishSteeringParams steering, float3 position, float3 heading)
        {
            var extents = water.InsetExtents(steering.Clearance);
            var limited = math.clamp(position, water.Center - extents, water.Center + extents);
            if (water.HasFloor)
            {
                var floor = water.BodyFloorAt(limited, heading, steering.PitchReach) + steering.BodyHalfHeight;
                limited.y = math.max(limited.y, math.min(floor, water.Center.y + extents.y));
            }
            return limited;
        }
    }

    /// <summary>
    /// 逆流姿態（AQ-40）：motion 之後唯讀 Transform，在 Job 內取樣流場網格並推進姿態，
    /// 取代主執行緒逐魚 WaterFlowField.GetVelocity。公式與單魚模式共用 FishCurrentResponse.Tick。
    /// 流場以 WaterFlowField.AddReader 登記這個 Job，下一次烘焙前會先等它完成。
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct FishCurrentJob : IJobParallelForTransform
    {
        public float DeltaTime;
        public FlowGridSampler Flow;
        [ReadOnly] public NativeArray<FishCurrentParams> Params;
        public NativeArray<FishCurrentState> States;

        public void Execute(int index, TransformAccess transform)
        {
            quaternion rotation = transform.rotation;
            // 世界流速轉到魚的本地座標；與 Transform.InverseTransformDirection 相同，不含縮放。
            var localFlow = math.mul(math.conjugate(rotation), Flow.Sample(transform.position));
            var state = States[index];
            FishCurrentResponse.Tick(ref state, localFlow, Params[index], DeltaTime);
            States[index] = state;
        }
    }
}

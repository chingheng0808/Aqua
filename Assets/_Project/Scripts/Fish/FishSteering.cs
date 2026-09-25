using Aquarium.Tank;
using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 一條魚的 steering 參數，由 FishProfile 與 FishSchool 的導航設定在註冊時烘出來。
    /// 刻意只放數值型別：blittable，日後可直接搬進 NativeArray。
    /// </summary>
    internal readonly struct FishSteeringParams
    {
        public readonly float BodyLength;
        /// <summary>魚中心與缸壁之間要保留的距離，已含半身、尾鰭擺幅與物件縮放。</summary>
        public readonly float ClearanceRadius;
        public readonly float BurstSpeed;
        public readonly float BurstAcceleration;
        /// <summary>最大角速度（度／秒）。</summary>
        public readonly float MaxTurnRate;
        public readonly float ArrivalDistance;
        public readonly float TargetInset;
        public readonly float TargetLifetime;
        public readonly float LookAheadSeconds;
        public readonly float AvoidanceDistance;
        public readonly float AvoidanceWeight;
        /// <summary>俯仰上限的正切值，直接拿來乘水平分量。</summary>
        public readonly float MaxPitchTangent;
        public readonly float HeadingNoise;
        public readonly float NoiseFrequency;

        /// <summary>
        /// 物種索引，由 <see cref="FishSchool"/> 為每份不同的 FishProfile 配發。
        /// 只有同種魚才互相對齊與聚集。用密集小整數而不是 Unity 的物件 id：
        /// 後者在 6000.6 已淘汰，而且不適合放進 Job。
        /// </summary>
        public readonly int SpeciesId;
        public readonly float NeighborRadius;
        public readonly float SeparationRadius;
        public readonly float SeparationWeight;
        public readonly float AlignmentWeight;
        public readonly float CohesionWeight;
        public readonly float SchoolingTightness;
        public readonly int MaxNeighbors;

        /// <summary>偏好泳層，0 = 缸底、1 = 水面。實際高度在 steer 時才換算。</summary>
        public readonly float PreferredDepthMin;
        public readonly float PreferredDepthMax;
        public readonly float DepthWeight;

        public FishSteeringParams(FishProfile profile, in FishNavigationSettings settings, float scale, int speciesIndex, float startleLevel = 0f)
        {
            var bodyLength = profile.BodyLength;
            BodyLength = bodyLength;
            // 預留半身加尾鰭及 shader 的最大側向位移，避免只有魚中心留在缸內。
            ClearanceRadius = Mathf.Max(
                settings.ClearanceBodyLengths * bodyLength,
                bodyLength * 0.9f + profile.WaveAmplitude + profile.MaxTurnBend) * scale;
            BurstSpeed = profile.BurstSpeed * Mathf.Lerp(1f, profile.FleeSpeedMultiplier, startleLevel);
            BurstAcceleration = profile.BurstAcceleration;
            MaxTurnRate = profile.MaxTurnRate * (1f + startleLevel);
            ArrivalDistance = Mathf.Max(0.01f, settings.ArrivalBodyLengths * bodyLength);
            TargetInset = Mathf.Max(0f, settings.TargetInsetBodyLengths * bodyLength);
            TargetLifetime = Mathf.Max(0.1f, settings.TargetLifetime);
            LookAheadSeconds = Mathf.Max(0f, settings.LookAheadSeconds);
            AvoidanceDistance = Mathf.Max(0.001f, settings.AvoidanceBodyLengths * bodyLength);
            AvoidanceWeight = Mathf.Max(1f, settings.AvoidanceWeight);
            MaxPitchTangent = Mathf.Tan(Mathf.Clamp(settings.MaxPitch, 0f, 60f) * Mathf.Deg2Rad);
            HeadingNoise = Mathf.Max(0f, settings.HeadingNoise);
            NoiseFrequency = Mathf.Max(0f, settings.NoiseFrequency);

            var tightness = Mathf.Clamp01(profile.SchoolingTightness + profile.StartleTightnessBoost * startleLevel);
            SpeciesId = speciesIndex;
            NeighborRadius = profile.NeighborRadius * scale;
            SeparationRadius = profile.SeparationRadius * scale * Mathf.Lerp(1.2f, 0.85f, tightness);
            SeparationWeight = profile.SeparationWeight;
            AlignmentWeight = profile.AlignmentWeight;
            CohesionWeight = profile.CohesionWeight;
            SchoolingTightness = tightness;
            MaxNeighbors = profile.MaxNeighbors;
            PreferredDepthMin = profile.PreferredDepthMin;
            PreferredDepthMax = profile.PreferredDepthMax;
            DepthWeight = profile.DepthWeight;
        }
    }

    /// <summary>
    /// 一條魚的導航狀態。用可變 struct 把目標點、計時與亂數種子收在單一陣列裡，
    /// 而不是四個平行陣列 —— 之後換成 NativeArray 時只需換一個型別。
    /// </summary>
    internal struct FishNavState
    {
        public Vector3 Target;
        public float TargetAge;
        public float Elapsed;
        public uint Random;
        public uint NoiseSeed;
        public int TargetChangeCount;
        public float StartleLevel;
        public Vector3 FleeDirection;
        public uint LastStartleSequence;

        public static FishNavState Create(int seed)
        {
            return new FishNavState
            {
                Target = Vector3.zero,
                // 首次 Steer 必定重選目標，不必在註冊時就知道缸的邊界。
                TargetAge = float.PositiveInfinity,
                Elapsed = 0f,
                Random = (uint)(seed * 747796405 + 2891336453) | 1u,
                NoiseSeed = (uint)(seed * 374761393 + 668265263) | 1u,
                TargetChangeCount = 0,
            };
        }
    }

    /// <summary>軸對齊的水域，以中心與半尺寸表示。</summary>
    internal readonly struct FishWaterVolume
    {
        public readonly Vector3 Center;
        public readonly Vector3 Extents;

        public FishWaterVolume(Bounds bounds)
        {
            Center = bounds.center;
            Extents = bounds.extents;
        }

        /// <summary>扣掉魚體留白後，魚中心可活動的半尺寸。</summary>
        public Vector3 InsetExtents(float clearance) =>
            Vector3.Max(Vector3.zero, Extents - Vector3.one * Mathf.Max(0f, clearance));
    }

    /// <summary>
    /// 群游 steering 的純運算層。
    ///
    /// 本檔所有函式都是 static，參數只有陣列與 blittable struct：
    /// 不碰 Transform、不碰 MonoBehaviour、不用 List，執行期不配置任何記憶體。
    ///
    /// 這是 AQ-25 改寫成 Burst + Job System 時唯一需要搬動的地方。
    /// <see cref="Steer"/> 的參數列表即為未來 IJobParallelFor 的欄位清單，
    /// 每條魚只寫自己的 desiredForwards[i] 與 speedLimits[i]，沒有跨索引寫入。
    ///
    /// Job 化切點（AQ-23 檢查結果）：
    /// <list type="bullet">
    /// <item>必須先跑（主執行緒）：FishSchool 的 gather —— 讀 Transform、烘 FishSteeringParams 與 FishObstacleData</item>
    /// <item>必須先跑（獨立 Job）：AQ-24 的空間網格建表；目前 O(n²) 全配對不需要建表</item>
    /// <item>可 IJobParallelFor：<see cref="SteerOne"/>，每條魚只寫自己的索引</item>
    /// <item>要改的地方只有 scratchIndices / scratchSqrDistances：目前全體共用一份，平行化時改為每個工作執行緒一份</item>
    /// <item>Vector3 換 float3、Mathf 換 math 不需改演算法；亂數與雜訊已是自含整數運算</item>
    /// </list>
    /// </summary>
    internal static class FishSteering
    {
        /// <summary>
        /// 計算所有魚的期望航向與速度上限。
        /// 純讀 positions / forwards / speeds，純寫 desiredForwards / speedLimits；
        /// navStates 是每條魚自己的可變狀態，索引互不重疊。
        /// </summary>
        internal static void Steer(
            int count,
            Vector3[] positions,
            Vector3[] forwards,
            float[] speeds,
            FishSteeringParams[] parameters,
            FishNavState[] navStates,
            Vector3[] desiredForwards,
            float[] speedLimits,
            int[] neighborCounts,
            int[] scratchIndices,
            float[] scratchSqrDistances,
            in FishWaterVolume water,
            float deltaTime, FishObstacleData[] obstacles, int obstacleCount)
        {
            for (var i = 0; i < count; i++)
            {
                SteerOne(i, count, positions, forwards, speeds, parameters, navStates,
                    desiredForwards, speedLimits, neighborCounts,
                    scratchIndices, scratchSqrDistances, water, deltaTime, obstacles, obstacleCount);
            }
        }

        // 這個方法就是未來 IJobParallelFor.Execute(int index) 的內容。
        private static void SteerOne(
            int i,
            int count,
            Vector3[] positions,
            Vector3[] forwards,
            float[] speeds,
            FishSteeringParams[] parameters,
            FishNavState[] navStates,
            Vector3[] desiredForwards,
            float[] speedLimits,
            int[] neighborCounts,
            int[] scratchIndices,
            float[] scratchSqrDistances,
            in FishWaterVolume water,
            float deltaTime, FishObstacleData[] obstacles, int obstacleCount)
        {
            var p = parameters[i];
            var position = positions[i];
            var forward = forwards[i];
            var speed = speeds[i];
            ref var nav = ref navStates[i];

            var extents = water.InsetExtents(p.ClearanceRadius);
            var min = water.Center - extents;
            var max = water.Center + extents;

            // 偏好泳層換算成世界座標的高度區間。
            // DepthWeight 為 0 代表不在意水深，此時整個水域都是偏好泳層。
            var bandLow = min.y;
            var bandHigh = max.y;
            if (p.DepthWeight > 0f)
            {
                var bottom = water.Center.y - water.Extents.y;
                var height = water.Extents.y * 2f;
                bandLow = bottom + p.PreferredDepthMin * height;
                bandHigh = bottom + p.PreferredDepthMax * height;
            }

            nav.Elapsed += deltaTime;
            nav.TargetAge += deltaTime;

            var reach = Mathf.Max(p.ArrivalDistance, Mathf.Min(speed * 0.5f, extents.magnitude * 0.25f));
            if ((nav.Target - position).sqrMagnitude < reach * reach ||
                nav.TargetAge >= p.TargetLifetime ||
                !Contains(min, max, nav.Target))
            {
                PickTarget(ref nav, position, min, max, extents, bandLow, bandHigh, p);
            }

            // 個體巡游。緊密成群時大幅讓位給鄰居 —— 真實的魚在群裡是跟著同伴走，
            // 不是各自奔向自己的目標點；權重不歸零，否則整群會失去漫遊的動力。
            // 0.7 時 tightness 0.9 仍保留 0.37，各自的目標點會把群體拉散。
            var wanderWeight = 1f - 0.85f * p.SchoolingTightness;
            var direction = (nav.Target - position).normalized * wanderWeight;
            var noiseTime = nav.Elapsed * p.NoiseFrequency;
            direction += new Vector3(
                ValueNoise(nav.NoiseSeed, noiseTime) - 0.5f,
                (ValueNoise(nav.NoiseSeed ^ 0x9E3779B9u, noiseTime + 9f) - 0.5f) * 0.4f,
                ValueNoise(nav.NoiseSeed ^ 0x85EBCA6Bu, noiseTime + 27f) - 0.5f) * p.HeadingNoise;

            int neighborCount;
            direction += Schooling(i, count, positions, forwards, speeds, parameters, p, position, nav.StartleLevel,
                scratchIndices, scratchSqrDistances, out neighborCount, out var neighborSpeedLimit);
            neighborCounts[i] = neighborCount;

            if (nav.StartleLevel > 0f)
                direction += FleeAlongWalls(nav.FleeDirection, position, min, max, p, nav.NoiseSeed) * (nav.StartleLevel * 3f);
            direction += DepthPull(p, position, bandLow, bandHigh);

            // 納入接下來短時間內的加速，避免滑行低速時開始衝刺卻來不及轉彎。
            var projectedSpeed = Mathf.Min(p.BurstSpeed, speed + p.BurstAcceleration * 0.25f);
            var turnRate = Mathf.Max(0.01f, p.MaxTurnRate * Mathf.Deg2Rad);
            // 探測過遠會同時碰到相對的牆，導致高速魚在原地反覆選方向。
            var maxProbe = Mathf.Min(extents.x, Mathf.Min(extents.y, extents.z)) * 1.1f;
            var lookAhead = Mathf.Min(maxProbe,
                projectedSpeed * p.LookAheadSeconds + projectedSpeed / turnRate * 0.5f);
            var predicted = position + forward * lookAhead;
            var wall = new Vector3(
                WallWeight(predicted.x - min.x, p.AvoidanceDistance) - WallWeight(max.x - predicted.x, p.AvoidanceDistance),
                WallWeight(predicted.y - min.y, p.AvoidanceDistance) - WallWeight(max.y - predicted.y, p.AvoidanceDistance),
                WallWeight(predicted.z - min.z, p.AvoidanceDistance) - WallWeight(max.z - predicted.z, p.AvoidanceDistance));
            var obstacleLimit = float.PositiveInfinity;
            var obstacleForce = AvoidObstacles(position, forward, projectedSpeed, p, nav.NoiseSeed,
                obstacles, obstacleCount, deltaTime, ref direction, out obstacleLimit);
            direction += obstacleForce;
            // 缸壁最後處理，障礙物的切線也不能把魚推進玻璃。
            var urgency = Mathf.Clamp01(wall.magnitude);
            var wallNormal = wall.normalized;
            direction -= wallNormal * Mathf.Min(0f, Vector3.Dot(direction, wallNormal)) * urgency;
            direction += wall * p.AvoidanceWeight;

            // 正面朝牆時給側向轉彎一個確定方向，避免 180 度方向的旋轉軸不穩定。
            if (Vector3.Dot(direction.normalized, forward) < -0.85f)
            {
                direction += Vector3.Cross(Vector3.up, forward) * ((nav.NoiseSeed & 1u) == 0u ? 0.6f : -0.6f);
            }

            var horizontal = new Vector3(direction.x, 0f, direction.z);
            if (horizontal.sqrMagnitude < 1e-8f)
            {
                horizontal = Vector3.ProjectOnPlane(forward, Vector3.up);
                if (horizontal.sqrMagnitude < 1e-8f) horizontal = Vector3.forward;
                direction.x = horizontal.x;
                direction.z = horizontal.z;
            }
            var verticalLimit = horizontal.magnitude * p.MaxPitchTangent;
            direction.y = Mathf.Clamp(direction.y, -verticalLimit, verticalLimit);

            desiredForwards[i] = direction.normalized;
            speedLimits[i] = Mathf.Min(neighborSpeedLimit, Mathf.Min(obstacleLimit, SpeedLimit(position, forward, min, max, p, deltaTime)));
        }

        /// <summary>前向多點與擴張半徑形成探測錐；正對中心時以穩定的左右偏向解開對稱。</summary>
        private static Vector3 AvoidObstacles(Vector3 position, Vector3 forward, float speed,
            in FishSteeringParams p, uint seed, FishObstacleData[] obstacles, int count,
            float dt, ref Vector3 cruise, out float speedLimit)
        {
            speedLimit = float.PositiveInfinity;
            var force = Vector3.zero;
            var turnRate = Mathf.Max(.01f, p.MaxTurnRate * Mathf.Deg2Rad);
            var reach = Mathf.Max(p.BodyLength * 2f, speed * p.LookAheadSeconds + speed / turnRate);
            for (var o = 0; o < count; o++)
            {
                var obstacle = obstacles[o];
                var distance = obstacle.Distance(position, out var normal) - p.ClearanceRadius;
                var toward = -Vector3.Dot(forward, normal);
                if (toward > .001f)
                    speedLimit = Mathf.Min(speedLimit, Mathf.Max(0f, distance) * Mathf.Min(turnRate * .6f, .7f / dt) / toward);
                var weight = 0f;
                for (var sample = 0; sample <= 4; sample++)
                {
                    var fraction = sample / 4f;
                    var probe = position + forward * (reach * fraction);
                    var probeDistance = obstacle.Distance(probe, out _) - p.ClearanceRadius;
                    var influence = p.AvoidanceDistance * (1f + fraction * .5f);
                    weight = Mathf.Max(weight, Mathf.Clamp01(1f - probeDistance / influence) * (1f - .35f * fraction));
                }
                if (weight <= 0f) continue;
                var side = Vector3.Cross(Vector3.up, forward).normalized;
                if (side.sqrMagnitude < .001f) side = Vector3.right;
                var sideDot = Vector3.Dot(side, normal);
                side *= Mathf.Abs(sideDot) > .05f ? Mathf.Sign(sideDot) : ((seed & 1u) == 0u ? 1f : -1f);
                // 投影成障礙物表面的切線，持續繞行而不是停在正前方。
                var tangent = Vector3.Cross(normal, Vector3.Cross(side, normal)).normalized;
                cruise -= normal * Mathf.Min(0f, Vector3.Dot(cruise, normal)) * weight;
                force += (normal + tangent * 1.2f) * (weight * p.AvoidanceWeight);
            }
            return force;
        }

        /// <summary>
        /// Boids 三法則。只和同種魚成群，並取最近的 MaxNeighbors 條計算。
        ///
        /// 鄰居查詢目前是 O(n²) 全配對。刻意抽成獨立方法，換成空間網格時只動這裡（AQ-24）。
        /// scratch 陣列由呼叫端提供以避免每幀配置；改成 IJobParallelFor 時要改為每個工作執行緒一份。
        /// </summary>
        private static Vector3 Schooling(
            int i, int count, Vector3[] positions, Vector3[] forwards, float[] speeds,
            FishSteeringParams[] parameters, in FishSteeringParams p, Vector3 position, float startleLevel,
            int[] scratchIndices, float[] scratchSqrDistances, out int neighborCount, out float speedLimit)
        {
            speedLimit = float.PositiveInfinity;
            neighborCount = FindNeighbors(i, count, positions, parameters, scratchIndices, scratchSqrDistances);
            if (neighborCount == 0) return Vector3.zero;

            var separation = Vector3.zero;
            var alignment = Vector3.zero;
            var center = Vector3.zero;
            // 分離只作用在略大於分離半徑的範圍。範圍過大（原本 1.8 倍）會把整群撐成
            // 間距 2.5 體長的鬆散一片，緊密度 0.9 與 0 在空間上看不出差別。
            var separationReach = p.SeparationRadius * SeparationReachScale;
            for (var n = 0; n < neighborCount; n++)
            {
                var j = scratchIndices[n];
                var offset = positions[j] - position;
                var distance = Mathf.Sqrt(scratchSqrDistances[n]);
                alignment += forwards[j];
                center += positions[j];
                if (distance < separationReach && p.SeparationRadius > 0f)
                {
                    // 保留距離權重，不再正規化合力；重疊時使用反對稱方向拆開。
                    var away = distance > 1e-6f ? -offset / distance
                        : (i < j ? Vector3.right : Vector3.left);
                    // 預留轉向距離，抵達分離半徑前就開始讓路；近距離迎面時先減速再轉。
                    // 以相對速度計算接近速率：鄰居若也朝同方向游開（整群一起逃竄或巡游），
                    // 可用的接近預算要加上它離開的速度。只看自己的航向會讓後排的魚被前排卡住，
                    // 受驚時一半的時間被限速，逃竄看起來軟弱無力。
                    var closing = -Vector3.Dot(forwards[i], away);
                    if (closing > .01f)
                    {
                        var receding = -Vector3.Dot(forwards[j], away) * speeds[j];
                        // 受驚時放寬預算：整群轉向逃竄時魚與魚的相對方向會重新排列，
                        // 維持平時的限速會讓群體中間的魚被鄰居卡到幾乎停住。
                        var budget = Mathf.Max(0f, distance - p.BodyLength * .8f) * p.MaxTurnRate * Mathf.Deg2Rad * .6f
                            * (1f + 4f * startleLevel);
                        speedLimit = Mathf.Min(speedLimit, Mathf.Max(0f, budget + receding) / closing);
                    }
                    // 硬核排斥：間距低於 0.75 倍分離半徑才出現，越近越強。
                    // 只靠 reach/d − 1 在近距離增長太慢（0.6 倍半徑時只有 1），
                    // 魚多時群體內部的擠壓會把魚壓到穿模；平常約 1 倍半徑的平衡間距不受影響。
                    var coreRadius = p.SeparationRadius * .75f;
                    var core = Mathf.Clamp01((coreRadius - distance) / coreRadius);
                    separation += away * Mathf.Min(6f,
                        separationReach / Mathf.Max(distance, p.SeparationRadius * 0.1f) - 1f + core * 4f);
                }
            }

            var inverseCount = 1f / neighborCount;
            alignment *= inverseCount;
            center *= inverseCount;

            var tightness = p.SchoolingTightness;
            // 分離是避免碰撞，不是群游傾向：tightness = 0 的獨居魚也不該互相穿過，
            // 所以只讓強度隨緊密度增加，不歸零。獨居時保留較弱的推力就夠了，
            // 太強會在狹窄的泳層裡把魚推出去。對齊與聚集才由緊密度完全控制。
            // 聚集以分離半徑為尺度：質心在兩倍分離半徑外就全力靠攏。
            // 原本以感知半徑為尺度，質心只差幾公分時拉力近乎為零，魚群聚不起來。
            return separation * (p.SeparationWeight * (1f + 3.05f * tightness))
                + SafeNormalize(alignment) * (p.AlignmentWeight * tightness * 1.5f)
                + Vector3.ClampMagnitude((center - position) / Mathf.Max(p.SeparationRadius * 2f, 1e-4f), 1f)
                    * (p.CohesionWeight * tightness);
        }

        /// <summary>
        /// 分離力的作用範圍，以分離半徑的倍數表示。
        /// 緊密群游時，群體內部的魚被外圍的聚集力擠壓，間距會落在約 0.9～1 倍分離半徑。
        /// 調大會讓間距變大、群體變鬆（1.8 倍時約 2.5 體長，看不出群游）。
        /// </summary>
        private const float SeparationReachScale = 1.2f;

        /// <summary>最近鄰查詢切點：AQ-24 可替換成網格，Gizmos 共用完全相同的篩選。</summary>
        internal static int FindNeighbors(int i, int count, Vector3[] positions,
            FishSteeringParams[] parameters, int[] scratchIndices, float[] scratchSqrDistances)
        {
            var p = parameters[i];
            var position = positions[i];
            var neighborCount = 0;
            if (p.NeighborRadius <= 0f) return 0;

            var capacity = Mathf.Min(p.MaxNeighbors, scratchIndices.Length);
            var radiusSqr = p.NeighborRadius * p.NeighborRadius;
            var worstSlot = -1;
            for (var j = 0; j < count; j++)
            {
                if (j == i) continue;
                if (parameters[j].SpeciesId != p.SpeciesId) continue;
                var sqr = (positions[j] - position).sqrMagnitude;
                if (sqr > radiusSqr) continue;

                if (neighborCount < capacity)
                {
                    scratchIndices[neighborCount] = j;
                    scratchSqrDistances[neighborCount] = sqr;
                    neighborCount++;
                    if (neighborCount == capacity) worstSlot = FarthestSlot(scratchSqrDistances, capacity);
                }
                else if (sqr < scratchSqrDistances[worstSlot])
                {
                    // 額滿之後只留更近的，避免密集區的平均值被遠處的魚稀釋。
                    scratchIndices[worstSlot] = j;
                    scratchSqrDistances[worstSlot] = sqr;
                    worstSlot = FarthestSlot(scratchSqrDistances, capacity);
                }
            }
            return neighborCount;
        }

        private static int FarthestSlot(float[] sqrDistances, int length)
        {
            var slot = 0;
            for (var n = 1; n < length; n++)
            {
                if (sqrDistances[n] > sqrDistances[slot]) slot = n;
            }
            return slot;
        }

        /// <summary>
        /// 逃離方向沿著缸壁滑開。
        ///
        /// 直接用「遠離敲擊點」的方向，魚群若離對面的玻璃不遠，會正對著牆全速衝過去：
        /// 避牆力把逃離力消掉、靠牆限速又把速度卡住，逃竄只剩一半的速度。
        /// 這裡依離牆距離削減朝牆的分量，削掉多少就補回多少側向分量，
        /// 方向會隨著接近牆面連續地轉向側面，魚貼著牆全速逃開。
        /// 側向一律朝空間較大（靠缸中央）的一側，同一群的魚會選到同一側，不會被拆成兩半。
        /// </summary>
        private static Vector3 FleeAlongWalls(Vector3 flee, Vector3 position, Vector3 min, Vector3 max,
            in FishSteeringParams p, uint seed)
        {
            // 範圍依逃竄速度計算：要在撞牆前轉過去，需要約 1.5 倍探測時間的路程。
            var range = Mathf.Max(Mathf.Max(p.AvoidanceDistance * 2f, p.BodyLength * 4f),
                p.BurstSpeed * p.LookAheadSeconds * 1.5f);
            var slid = flee;
            for (var axis = 0; axis < 3; axis++)
            {
                var component = flee[axis];
                if (Mathf.Abs(component) < 1e-5f) continue;
                var distance = component > 0f ? max[axis] - position[axis] : position[axis] - min[axis];
                slid[axis] = component * Mathf.Clamp01(distance / range);
            }

            var lost = Mathf.Clamp01(1f - slid.sqrMagnitude);
            if (lost <= 1e-4f) return flee;
            var side = Vector3.Cross(Vector3.up, flee);
            side.y = 0f;
            if (side.sqrMagnitude < 1e-6f) side = Vector3.right;
            side.Normalize();
            var toCenter = Vector3.Dot(side, (min + max) * 0.5f - position);
            var sign = Mathf.Abs(toCenter) > 1e-4f ? Mathf.Sign(toCenter) : ((seed & 2u) == 0u ? 1f : -1f);
            return (slid + side * (sign * Mathf.Sqrt(lost))).normalized;
        }

        /// <summary>
        /// 泳層偏好。在偏好區間內完全不施力，超出後在數個體長之內平滑增強。
        /// 刻意不硬夾 y 座標 —— 那會讓魚貼著一個看不見的平面滑行。
        /// </summary>
        private static Vector3 DepthPull(in FishSteeringParams p, Vector3 position, float low, float high)
        {
            if (p.DepthWeight <= 0f) return Vector3.zero;
            var softness = Mathf.Max(p.BodyLength * 4f, 1e-4f);
            if (position.y < low)
            {
                return Vector3.up * (p.DepthWeight * Mathf.Clamp01((low - position.y) / softness));
            }
            if (position.y > high)
            {
                return Vector3.down * (p.DepthWeight * Mathf.Clamp01((position.y - high) / softness));
            }
            return Vector3.zero;
        }

        private static Vector3 SafeNormalize(Vector3 value) =>
            value.sqrMagnitude > 1e-12f ? value.normalized : Vector3.zero;

        /// <summary>
        /// 轉向速率有限時必須保留轉彎時間，極高的速度不能只靠更遠的探測距離處理。
        /// 回傳無限大代表不限速。
        /// </summary>
        private static float SpeedLimit(
            Vector3 position, Vector3 forward, Vector3 min, Vector3 max,
            in FishSteeringParams p, float deltaTime)
        {
            var limit = float.PositiveInfinity;
            var rate = Mathf.Min(p.MaxTurnRate * Mathf.Deg2Rad * 0.7f, 0.8f / Mathf.Max(deltaTime, 1e-5f));
            for (var axis = 0; axis < 3; axis++)
            {
                var component = forward[axis];
                if (Mathf.Abs(component) < 0.0001f) continue;
                var distance = component > 0f ? max[axis] - position[axis] : position[axis] - min[axis];
                limit = Mathf.Min(limit, Mathf.Max(0f, distance) * rate / Mathf.Abs(component));
            }
            return limit;
        }

        /// <summary>把位置夾回可活動範圍，回傳是否真的動到。</summary>
        internal static bool ClampToBounds(ref Vector3 position, Vector3 min, Vector3 max)
        {
            var clamped = new Vector3(
                Mathf.Clamp(position.x, min.x, max.x),
                Mathf.Clamp(position.y, min.y, max.y),
                Mathf.Clamp(position.z, min.z, max.z));
            if ((clamped - position).sqrMagnitude <= 1e-12f) return false;
            position = clamped;
            return true;
        }

        private static void PickTarget(
            ref FishNavState nav, Vector3 position, Vector3 min, Vector3 max, Vector3 extents,
            float bandLow, float bandHigh, in FishSteeringParams p)
        {
            var inset = Vector3.Min(extents * 0.4f, Vector3.one * p.TargetInset);
            var low = min + inset;
            var high = max - inset;

            // 目標點的高度限制在偏好泳層內。
            // 少了這一步，選點會把魚往整缸各處拉，與泳層拉力直接對打 ——
            // 底棲魚會被拉到中層，泳層偏好等於失效。
            //
            // 高度刻意不套用 targetInset：內縮是為了避免選到貼牆的點，
            // 但底棲魚的目標點本來就該貼著底部，兩者相疊會把可用區間壓成空集合。
            low.y = Mathf.Max(min.y, bandLow);
            high.y = Mathf.Min(max.y, bandHigh);
            if (low.y > high.y)
            {
                // 魚體留白讓偏好泳層整段不可達，改取最接近的可用高度。
                var reachable = Mathf.Clamp((bandLow + bandHigh) * 0.5f, min.y, max.y);
                low.y = reachable;
                high.y = reachable;
            }
            // 選離目前位置較遠的點；限制嘗試次數，狹小魚缸也不會卡在迴圈內。
            var bestDistance = -1f;
            for (var attempt = 0; attempt < 6; attempt++)
            {
                var candidate = new Vector3(
                    Mathf.Lerp(low.x, high.x, NextFloat01(ref nav.Random)),
                    Mathf.Lerp(low.y, high.y, NextFloat01(ref nav.Random)),
                    Mathf.Lerp(low.z, high.z, NextFloat01(ref nav.Random)));
                var distance = (candidate - position).sqrMagnitude;
                if (distance > bestDistance)
                {
                    nav.Target = candidate;
                    bestDistance = distance;
                }
                if (distance > p.ArrivalDistance * p.ArrivalDistance * 4f) break;
            }
            nav.TargetAge = 0f;
            nav.TargetChangeCount++;
        }

        private static bool Contains(Vector3 min, Vector3 max, Vector3 point) =>
            point.x >= min.x && point.x <= max.x &&
            point.y >= min.y && point.y <= max.y &&
            point.z >= min.z && point.z <= max.z;

        private static float WallWeight(float distance, float avoidanceDistance) =>
            Mathf.SmoothStep(1f, 0f, Mathf.Clamp01(distance / avoidanceDistance));

        // ------------------------------------------------------------------
        // 亂數與雜訊：都是自含的整數運算，沒有 System.Random 物件也沒有 Mathf.PerlinNoise，
        // 兩者都不能在 Burst 的 Job 中使用。

        private static uint NextUInt(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }

        private static float NextFloat01(ref uint state) => (NextUInt(ref state) >> 8) * (1f / 16777216f);

        private static float Hash01(uint seed, int cell)
        {
            var h = seed ^ (uint)cell * 2654435761u;
            h ^= h >> 15;
            h *= 2246822519u;
            h ^= h >> 13;
            h *= 3266489917u;
            h ^= h >> 16;
            return (h >> 8) * (1f / 16777216f);
        }

        /// <summary>一維值雜訊，取代 Mathf.PerlinNoise。輸出 0～1 且沿 t 連續。</summary>
        private static float ValueNoise(uint seed, float t)
        {
            var floor = Mathf.Floor(t);
            var cell = (int)floor;
            var f = t - floor;
            f = f * f * (3f - 2f * f); // smoothstep，一階導數連續，航向才不會有折點
            return Mathf.Lerp(Hash01(seed, cell), Hash01(seed, cell + 1), f);
        }
    }
}

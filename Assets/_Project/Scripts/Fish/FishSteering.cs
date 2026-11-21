using Aquarium.Plants;
using Aquarium.Tank;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 一條魚的 steering 參數。FishProfile 與導航設定只在變更時於主執行緒烘一次（AQ-26）；
    /// 受驚程度每幀不同，由 Job 以 <see cref="WithStartle"/> 從基準值調變出當幀的參數。
    /// 只放數值型別：blittable，直接放在 NativeArray 裡給 Burst Job 讀。
    /// </summary>
    internal struct FishSteeringParams
    {
        public readonly float BodyLength;
        /// <summary>
        /// 魚中心與缸壁（水平方向）及障礙物之間要保留的距離，已含半身、尾鰭擺幅與物件縮放。
        /// 吸附缸壁時由 <see cref="WithBehavior"/> 縮小（AQ-98）：身體豎起、腹部貼玻璃，水平方向只剩頭部伸出的距離。
        /// </summary>
        public float ClearanceRadius { get; private set; }
        /// <summary>魚身水平時，魚中心與底砂、水面之間的實體距離：上下半高（含鰭），已含物件縮放。</summary>
        public readonly float BodyHalfHeight;
        /// <summary>俯仰時頭尾上下位移的力臂：|sin 俯仰| × PitchReach 就是頭或尾多沉下去（翹起來）的距離。</summary>
        public readonly float PitchReach;
        /// <summary>
        /// 魚中心與底砂、水面之間的最小留白，也就是導航選點與硬性夾制用的上下邊界。
        /// 比 <see cref="BodyHalfHeight"/> 多留一段邊界俯仰角的頭尾位移，魚貼著邊界時仍能抬頭離開。
        /// </summary>
        public readonly float VerticalClearance;
        /// <summary>當幀的衝刺速度上限，已含受驚加成。</summary>
        public float BurstSpeed { get; private set; }
        public readonly float BurstAcceleration;
        /// <summary>當幀的最大角速度（度／秒），已含受驚加成。</summary>
        public float MaxTurnRate { get; private set; }
        public readonly float ArrivalDistance;
        public readonly float TargetInset;
        public readonly float TargetLifetime;
        public readonly float LookAheadSeconds;
        public readonly float AvoidanceDistance;
        /// <summary>
        /// 底砂與水面的閃避距離，比缸壁的 <see cref="AvoidanceDistance"/> 小得多：
        /// 平行底砂游動時前方探測點不會更靠近底砂，用缸壁的距離會把底棲魚整層往上推。
        /// </summary>
        public readonly float VerticalAvoidanceDistance;
        public readonly float AvoidanceWeight;
        /// <summary>俯仰上限的正切值，直接拿來乘水平分量。翻土、吸附缸壁、上浮換氣時由 <see cref="WithBehavior"/> 放寬（AQ-98）。</summary>
        public float MaxPitchTangent { get; private set; }
        public readonly float HeadingNoise;
        public readonly float NoiseFrequency;

        /// <summary>
        /// 物種索引，由 <see cref="FishSchool"/> 為每份不同的 FishProfile 配發。
        /// 只有同種魚才互相對齊與聚集。用密集小整數而不是 Unity 的物件 id：
        /// 後者在 6000.6 已淘汰，而且不適合放進 Job。
        /// </summary>
        public readonly int SpeciesId;
        public readonly float NeighborRadius;
        /// <summary>當幀的分離半徑，隨受驚後的緊密度縮放。</summary>
        public float SeparationRadius { get; private set; }
        public readonly float SeparationWeight;
        public readonly float AlignmentWeight;
        public readonly float CohesionWeight;
        /// <summary>當幀的群游緊密度，已含受驚加成。</summary>
        public float SchoolingTightness { get; private set; }
        public readonly int MaxNeighbors;

        /// <summary>偏好泳層，0 = 缸底、1 = 水面。實際高度在 steer 時才換算。</summary>
        public readonly float PreferredDepthMin;
        public readonly float PreferredDepthMax;
        public readonly float DepthWeight;

        // 底棲行為（AQ-98），由 FishProfile 烘入；BottomBehavior 為 false 時其餘欄位不使用。
        public readonly bool BottomBehavior;
        public readonly float2 GlideSeconds;
        /// <summary>滑行時的速度上限（公尺／秒）。</summary>
        public readonly float GlideSpeed;
        /// <summary>滑行結束時下一個行為的累積機率：x 翻土、y 翻土＋吸附、z 翻土＋吸附＋換氣。</summary>
        public readonly float3 BehaviorChances;
        public readonly float2 ForageSeconds;
        public readonly float2 ClingSeconds;
        public readonly float ForagePitchTangent;
        public readonly float ClingPitchTangent;
        /// <summary>翻土時魚中心離底砂的高度：頭朝下 ForagePitch 時吻部剛好碰到底砂。</summary>
        public readonly float ForageHeight;
        /// <summary>吸附缸壁時魚中心離底砂的高度：頭朝上 ClingPitch 時尾端剛好在底砂上。</summary>
        public readonly float ClingHeight;
        /// <summary>吸附缸壁時的水平留白：豎起的身體只剩頭部往玻璃伸出的距離與半個體高。</summary>
        public readonly float ClingClearance;
        private readonly float baseClearanceRadius;
        private readonly float baseMaxPitchTangent;
        /// <summary>未經行為調整的水平留白（AQ-98）：吸附缸壁結束時要先退回這個距離，才能恢復一般留白。</summary>
        public readonly float BaseClearanceRadius => baseClearanceRadius;

        // 受驚調變的基準值。
        private readonly float baseBurstSpeed;
        private readonly float fleeSpeedMultiplier;
        private readonly float baseMaxTurnRate;
        private readonly float baseTightness;
        private readonly float tightnessBoost;
        private readonly float baseSeparationRadius;

        /// <summary>魚中心到尾鰭末端的距離，以體長倍數表示（中心在身體中段，尾鰭再往後延伸）。</summary>
        internal const float TailReachBodyLengths = 0.9f;

        /// <summary>水平方向用 ClearanceRadius、上下用 VerticalClearance 的三軸留白。</summary>
        public readonly float3 Clearance => new float3(ClearanceRadius, VerticalClearance, ClearanceRadius);

        // 建構子讀 FishProfile（managed），只在主執行緒呼叫；Job 只讀烘好的欄位。
        /// <param name="sizeScale">個體體長倍率（AQ-146）：體長、擺幅與所有以體長計的距離一起縮放。</param>
        /// <param name="speedScale">個體個性造成的速度倍率（AQ-146）。</param>
        public FishSteeringParams(FishProfile profile, in FishNavigationSettings settings, float scale, int speciesIndex, float startleLevel = 0f,
            float sizeScale = 1f, float speedScale = 1f)
        {
            var bodyLength = profile.BodyLength * sizeScale;
            BodyLength = bodyLength;
            // 游泳風格（AQ-149）：高身的魚有自己的半高、頭尾距離與俯仰上限。
            var tailReach = profile.TailReachBodyLengths;
            var maxPitch = profile.MaxPitchDegrees(settings.MaxPitch);
            var boundaryPitch = Mathf.Min(settings.BoundaryPitch, maxPitch);
            // 預留半身加尾鰭及 shader 的最大側向位移，避免只有魚中心留在缸內。
            // shader 在擺動之後才乘上體長倍率，所以擺幅與 C 形彎曲也跟著體長縮放。
            // 最小留白（體長倍數）原本以細長魚的頭尾距離 0.9 為準；頭尾距離較短的物種（AQ-149）依比例縮小，預設 0.9 時不變。
            baseClearanceRadius = Mathf.Max(
                settings.ClearanceBodyLengths * bodyLength * (tailReach / TailReachBodyLengths),
                bodyLength * tailReach + (profile.WaveAmplitude + profile.MaxTurnBend) * sizeScale) * scale;
            ClearanceRadius = baseClearanceRadius;
            // 上下方向不能沿用 ClearanceRadius：擺尾與 C 形彎曲都是側向位移，
            // 魚身水平時只需要半個身高，頭尾只有在俯仰時才會上下伸出去。
            // 以體長當留白，底棲魚的中心會浮在底砂上將近一個體長（AQ-50）。
            BodyHalfHeight = Mathf.Max(0f, profile.BodyHalfHeightBodyLengths(settings.BodyHalfHeightBodyLengths)) * bodyLength * scale;
            PitchReach = bodyLength * tailReach * scale;
            VerticalClearance = BodyHalfHeight +
                PitchReach * Mathf.Sin(Mathf.Clamp(boundaryPitch, 0f, 60f) * Mathf.Deg2Rad);
            baseBurstSpeed = profile.BurstSpeed * sizeScale * speedScale;
            fleeSpeedMultiplier = profile.FleeSpeedMultiplier;
            BurstAcceleration = profile.BurstAcceleration * sizeScale * speedScale;
            baseMaxTurnRate = profile.MaxTurnRate;
            ArrivalDistance = Mathf.Max(0.01f, settings.ArrivalBodyLengths * bodyLength);
            TargetInset = Mathf.Max(0f, settings.TargetInsetBodyLengths * bodyLength);
            TargetLifetime = Mathf.Max(0.1f, settings.TargetLifetime);
            LookAheadSeconds = Mathf.Max(0f, settings.LookAheadSeconds);
            AvoidanceDistance = Mathf.Max(0.001f, settings.AvoidanceBodyLengths * bodyLength);
            VerticalAvoidanceDistance = Mathf.Max(0.001f, settings.VerticalAvoidanceBodyLengths * bodyLength);
            AvoidanceWeight = Mathf.Max(1f, settings.AvoidanceWeight);
            baseMaxPitchTangent = Mathf.Tan(Mathf.Clamp(maxPitch, 0f, 60f) * Mathf.Deg2Rad);
            MaxPitchTangent = baseMaxPitchTangent;
            HeadingNoise = Mathf.Max(0f, settings.HeadingNoise);
            NoiseFrequency = Mathf.Max(0f, settings.NoiseFrequency);

            baseTightness = profile.SchoolingTightness;
            tightnessBoost = profile.StartleTightnessBoost;
            SpeciesId = speciesIndex;
            NeighborRadius = profile.NeighborRadius * scale * sizeScale;
            baseSeparationRadius = profile.SeparationRadius * scale * sizeScale;
            SeparationWeight = profile.SeparationWeight;
            AlignmentWeight = profile.AlignmentWeight;
            CohesionWeight = profile.CohesionWeight;
            MaxNeighbors = profile.MaxNeighbors;
            PreferredDepthMin = profile.PreferredDepthMin;
            PreferredDepthMax = profile.PreferredDepthMax;
            DepthWeight = profile.DepthWeight;

            BottomBehavior = profile.BottomBehavior;
            GlideSeconds = profile.GlideSeconds;
            GlideSpeed = profile.BurstSpeed * profile.GlideSpeedFactor;
            BehaviorChances = new float3(profile.ForageChance,
                profile.ForageChance + profile.ClingChance,
                profile.ForageChance + profile.ClingChance + profile.BreatheChance);
            ForageSeconds = profile.ForageSeconds;
            ClingSeconds = profile.ClingSeconds;
            var forageSine = Mathf.Sin(profile.ForagePitch * Mathf.Deg2Rad);
            var clingSine = Mathf.Sin(profile.ClingPitch * Mathf.Deg2Rad);
            ForagePitchTangent = Mathf.Tan(profile.ForagePitch * Mathf.Deg2Rad);
            ClingPitchTangent = Mathf.Tan(profile.ClingPitch * Mathf.Deg2Rad);
            // 多留幾公釐，姿態還沒轉到位時頭尾也不會碰到俯仰夾制。
            ForageHeight = BodyHalfHeight + PitchReach * forageSine + 0.002f * scale;
            ClingHeight = BodyHalfHeight + PitchReach * clingSine + 0.003f * scale;
            ClingClearance = Mathf.Min(baseClearanceRadius,
                Mathf.Max(PitchReach * Mathf.Cos(profile.ClingPitch * Mathf.Deg2Rad), BodyHalfHeight * clingSine) + 0.004f * scale);

            BurstSpeed = 0f;
            MaxTurnRate = 0f;
            SeparationRadius = 0f;
            SchoolingTightness = 0f;
            ApplyStartle(startleLevel);
        }

        /// <summary>
        /// 依底棲行為調整當幀參數（AQ-98）：吸附缸壁的整段（靠近、貼住、離開）依目前俯仰縮小水平留白 ——
        /// 身體豎起時頭尾往水平方向只伸出 PitchReach × cos(俯仰)；翻土、吸附、換氣時放寬俯仰上限。
        /// forwardY 為目前航向的 y 分量（sin 俯仰）。其他行為與非底棲魚原樣回傳。
        /// </summary>
        public readonly FishSteeringParams WithBehavior(in FishNavState nav, float forwardY)
        {
            var result = this;
            result.ClearanceRadius = baseClearanceRadius;
            result.MaxPitchTangent = baseMaxPitchTangent;
            if (!BottomBehavior) return result;
            switch (nav.Behavior)
            {
                // 滑行也放寬到翻土的角度：翻土、吸附、換氣之後能較快回到底層。
                case FishBehavior.Glide:
                case FishBehavior.Forage:
                    result.MaxPitchTangent = math.max(baseMaxPitchTangent, ForagePitchTangent);
                    break;
                case FishBehavior.Cling:
                    // 靠近階段維持一般留白；貼上與離開時才依實際俯仰縮小（貼上時只會越抬越高，離開時俯仰只隨距離放低）。
                    if (nav.BehaviorPhase > 0)
                    {
                        var horizontal = math.sqrt(math.saturate(1f - forwardY * forwardY));
                        result.ClearanceRadius = math.clamp(PitchReach * horizontal + ClingMargin, ClingClearance, baseClearanceRadius);
                    }
                    result.MaxPitchTangent = math.max(baseMaxPitchTangent, ClingPitchTangent);
                    break;
                case FishBehavior.Breathe:
                    result.MaxPitchTangent = math.max(baseMaxPitchTangent, BreathePitchTangent);
                    break;
            }
            return result;
        }

        /// <summary>吸附缸壁時頭尾與玻璃之間保留的距離（公尺）。</summary>
        internal const float ClingMargin = 0.004f;

        /// <summary>上浮換氣時的俯仰上限（50°）：幾乎直線衝向水面。</summary>
        private const float BreathePitchTangent = 1.19175f;

        /// <summary>以基準值套上受驚程度，回傳當幀參數。純數值運算，可在 Burst Job 中呼叫。</summary>
        public readonly FishSteeringParams WithStartle(float startleLevel)
        {
            var result = this;
            result.ApplyStartle(startleLevel);
            return result;
        }

        private void ApplyStartle(float startleLevel)
        {
            var level = math.saturate(startleLevel);
            BurstSpeed = baseBurstSpeed * math.lerp(1f, fleeSpeedMultiplier, level);
            MaxTurnRate = baseMaxTurnRate * (1f + level);
            var tightness = math.saturate(baseTightness + tightnessBoost * level);
            SeparationRadius = baseSeparationRadius * math.lerp(1.2f, 0.85f, tightness);
            SchoolingTightness = tightness;
        }
    }

    /// <summary>底棲行為的狀態（AQ-98）。用整數常數而不是 enum，放在 NativeArray 的 struct 裡最單純。</summary>
    internal static class FishBehavior
    {
        public const int Glide = 0;
        public const int Forage = 1;
        public const int Cling = 2;
        public const int Breathe = 3;
    }

    /// <summary>
    /// 一條魚的導航狀態。用可變 struct 把目標點、計時與亂數種子收在單一陣列裡，
    /// Job 中以「讀出、修改、寫回自己的槽位」更新。
    /// </summary>
    internal struct FishNavState
    {
        public float3 Target;
        public float TargetAge;
        public float Elapsed;
        public uint Random;
        public uint NoiseSeed;
        public int TargetChangeCount;
        public float StartleLevel;
        public float3 FleeDirection;
        public uint LastStartleSequence;
        /// <summary>速度上限連續低於停住門檻的時間（AQ-99）。</summary>
        public float StallTime;
        /// <summary>脫困模式的剩餘時間，大於 0 時期望方向改朝開闊處（AQ-99）。</summary>
        public float EscapeTime;

        // 底棲行為（AQ-98）
        public int Behavior;
        /// <summary>0 = 前往錨點，1 = 執行中（翻土、貼住），2 = 離開（吸附缸壁後退回一般留白）。</summary>
        public int BehaviorPhase;
        /// <summary>目前行為或階段的剩餘秒數；負值代表還沒開始第一段滑行。</summary>
        public float BehaviorTime;
        /// <summary>前往的錨點：翻土處、缸壁上的吸附點或水面換氣點。</summary>
        public float3 BehaviorAnchor;
        /// <summary>翻土時吻部朝向的水平方向；吸附缸壁時朝向玻璃的水平方向。</summary>
        public float3 BehaviorHeading;
        // 事件計數，驗證用。
        public int ForageCount;
        public int ClingCount;
        public int BreatheCount;

        // 進食（AQ-121）
        /// <summary>正在追飼料時的興奮程度（0 = 沒有在進食），gather 以受驚的速度加成套在游速上。</summary>
        public float FeedLevel;
        /// <summary>飽足度：每吃一片 +1，隨時間消化；達到上限就不再追飼料。</summary>
        public float Satiety;
        /// <summary>吃掉的飼料片數，驗證用。</summary>
        public int FeedCount;

        public static FishNavState Create(int seed)
        {
            return new FishNavState
            {
                Target = float3.zero,
                // 首次 Steer 必定重選目標，不必在註冊時就知道缸的邊界。
                TargetAge = float.PositiveInfinity,
                Elapsed = 0f,
                Random = (uint)(seed * 747796405 + 2891336453) | 1u,
                NoiseSeed = (uint)(seed * 374761393 + 668265263) | 1u,
                TargetChangeCount = 0,
                Behavior = FishBehavior.Glide,
                BehaviorTime = -1f,
            };
        }
    }

    /// <summary>
    /// 軸對齊的水域，以中心與半尺寸表示。
    /// 有高度場底砂時（AQ-54），底部改由 <see cref="FloorAt"/> 依位置取樣；沒有時就是平面的 <see cref="Bottom"/>。
    /// </summary>
    internal readonly struct FishWaterVolume
    {
        public readonly float3 Center;
        public readonly float3 Extents;
        /// <summary>底砂高度場；無效時水域底部是平面。</summary>
        public readonly HeightfieldSampler Floor;

        public FishWaterVolume(Bounds bounds) : this(bounds, default) { }

        public FishWaterVolume(Bounds bounds, HeightfieldSampler floor)
        {
            Center = bounds.center;
            Extents = bounds.extents;
            Floor = floor;
        }

        public float Bottom => Center.y - Extents.y;
        public float Top => Center.y + Extents.y;
        public bool HasFloor => Floor.Valid;

        /// <summary>
        /// steering 用的底砂世界高度：魚中心與半徑 reach 圓周上 8 個方向取最高，與朝向無關。
        /// 頭尾在任何朝向都落在這個圓內，魚在坡上原地轉身時邊界不會跳動而觸發硬夾回。
        /// 沒有高度場時回傳平面的 <see cref="Bottom"/>。
        /// </summary>
        public float FloorAt(float3 position, float reach)
        {
            if (!Floor.Valid) return Bottom;
            var xz = position.xz;
            var diagonal = reach * 0.70710678f;
            var h = Floor.SampleHeight(xz);
            h = math.max(h, Floor.SampleHeight(xz + new float2(reach, 0f)));
            h = math.max(h, Floor.SampleHeight(xz - new float2(reach, 0f)));
            h = math.max(h, Floor.SampleHeight(xz + new float2(0f, reach)));
            h = math.max(h, Floor.SampleHeight(xz - new float2(0f, reach)));
            h = math.max(h, Floor.SampleHeight(xz + new float2(diagonal, diagonal)));
            h = math.max(h, Floor.SampleHeight(xz - new float2(diagonal, diagonal)));
            h = math.max(h, Floor.SampleHeight(xz + new float2(diagonal, -diagonal)));
            h = math.max(h, Floor.SampleHeight(xz - new float2(diagonal, -diagonal)));
            return math.max(Bottom, h);
        }

        /// <summary>
        /// 硬性夾制用的底砂世界高度：魚中心不低於這個高度（再加半身高），魚體的中心、頭、尾三點就都不穿進各自底下的底砂。
        /// 頭尾沿前向相距 ± reach，並依俯仰上下位移 ± reach × forward.y：抬頭爬坡時頭在高處但也抬高了，
        /// 不會像「三點最高的底砂 + 最大下沉」那樣把魚整條抬起（AQ-120）。比 <see cref="FloorAt"/> 寬鬆，
        /// steering 的留白足以吸收轉身與離散步長的誤差。
        /// </summary>
        public float BodyFloorAt(float3 position, float3 forward, float reach)
        {
            if (!Floor.Valid) return Bottom;
            var xz = position.xz;
            var along = forward.xz * reach;
            var rise = forward.y * reach;
            var h = Floor.SampleHeight(xz);
            h = math.max(h, Floor.SampleHeight(xz + along) - rise);
            h = math.max(h, Floor.SampleHeight(xz - along) + rise);
            return math.max(Bottom, h);
        }

        /// <summary>扣掉魚體留白（各軸分開）後，魚中心可活動的半尺寸。</summary>
        public float3 InsetExtents(float3 clearance) => math.max(float3.zero, Extents - math.max(float3.zero, clearance));

        /// <summary>
        /// 魚在高度 y 時，不讓頭尾穿進底砂或伸出水面所能容許的最大 |sin 俯仰|。
        /// 頭尾的上下位移是 PitchReach × |sin 俯仰|，要小於魚中心離底砂或水面的距離扣掉半身高。
        /// </summary>
        public float MaxPitchSine(float y, in FishSteeringParams p) => MaxPitchSine(y, Bottom, p);

        /// <summary>同上，底部改用指定的底砂高度（坡地時由 <see cref="FloorAt"/> 取得）。</summary>
        public float MaxPitchSine(float y, float floor, in FishSteeringParams p)
        {
            if (p.PitchReach <= 0f) return 1f;
            var room = math.min(y - floor, Top - y) - p.BodyHalfHeight;
            return math.saturate(room / p.PitchReach);
        }
    }

    /// <summary>
    /// 群游 steering 的純運算層，由 <see cref="FishSteerJob"/> 以 Burst 編譯、平行執行（AQ-25）。
    ///
    /// 本檔所有函式都是 static，參數只有 NativeArray 與 blittable struct：
    /// 不碰 Transform、不碰 MonoBehaviour、不配置任何記憶體。
    ///
    /// 執行順序：
    /// <list type="number">
    /// <item>主執行緒 gather：讀 Transform、烘 FishSteeringParams 與 FishObstacleData</item>
    /// <item><see cref="FishGridBuildJob"/>：網格建表（循序，魚數達門檻才執行）</item>
    /// <item><see cref="FishSteerJob"/>：<see cref="SteerOne"/> 平行執行，每條魚只寫自己的槽位</item>
    /// <item>主執行緒 scatter：寫回 FishMotor、移動、硬性夾制</item>
    /// </list>
    /// 鄰居暫存區是「每條魚一段」（魚數 × <see cref="NeighborStride"/>），平行時彼此不重疊。
    /// </summary>
    internal static class FishSteering
    {
        /// <summary>每條魚在鄰居暫存區中的段長，等於 FishProfile.MaxNeighbors 的上限。</summary>
        public const int NeighborStride = 32;

        /// <summary>
        /// 計算第 i 條魚的期望航向與速度上限，也就是 IJobParallelFor.Execute 的內容。
        /// 讀取所有魚的位置與航向（唯讀），只寫第 i 條魚自己的槽位。
        /// </summary>
        internal static void SteerOne(
            int i,
            int count,
            NativeArray<float3> positions,
            NativeArray<float3> forwards,
            NativeArray<float> speeds,
            NativeArray<FishSteeringParams> parameters,
            NativeArray<FishNavState> navStates,
            NativeArray<float3> desiredForwards,
            NativeArray<float> speedLimits,
            NativeArray<int> neighborCounts,
            NativeArray<int> neighborIndices,
            NativeArray<float> neighborSqrDistances,
            in FishWaterVolume water,
            float deltaTime, NativeArray<FishObstacleData> obstacles, int obstacleCount,
            bool useGrid, in FishNeighborGrid grid, NativeArray<int> cellStart, NativeArray<int> cellFish,
            in PlantCoverSampler cover, in FishFoodSampler food, NativeArray<int> eaten)
        {
            var p = parameters[i];
            var position = positions[i];
            var forward = forwards[i];
            var speed = speeds[i];
            var nav = navStates[i];

            var extents = water.InsetExtents(p.Clearance);
            var min = water.Center - extents;
            var max = water.Center + extents;
            // 平面水域的下緣；坡地時 min.y 再依魚體底下的底砂抬高（AQ-54）。
            var flatMinY = min.y;
            var floor = water.FloorAt(position, p.PitchReach);
            if (water.HasFloor) min.y = LocalMinY(floor, flatMinY, max.y, p);

            // 避牆與限速用的上下邊界再依目前的俯仰加上頭尾的上下位移：
            // 魚朝底砂俯衝時邊界提早出現，魚會先放平身體再貼近底砂。
            // 選點與硬性夾制仍用 min/max（魚身水平時的邊界），不隨姿態跳動。
            var pitchLift = p.BodyHalfHeight + p.PitchReach * math.abs(forward.y);
            var postureMin = min;
            var postureMax = max;
            postureMin.y = math.min(math.max(min.y, floor + pitchLift), water.Center.y);
            postureMax.y = math.max(math.min(max.y, water.Top - pitchLift), water.Center.y);

            // 偏好泳層換算成世界座標的高度區間，以魚所在位置的水深計算。
            // DepthWeight 為 0 代表不在意水深，此時整個水域都是偏好泳層。
            var bandLow = min.y;
            var bandHigh = max.y;
            if (p.DepthWeight > 0f)
            {
                var height = water.HasFloor ? water.Top - floor : water.Extents.y * 2f;
                bandLow = floor + p.PreferredDepthMin * height;
                bandHigh = floor + p.PreferredDepthMax * height;
            }

            nav.Elapsed += deltaTime;
            nav.TargetAge += deltaTime;

            // 底棲行為（AQ-98）：更新狀態機；非滑行狀態由錨點取代一般的選點。
            var behaviorLimit = float.PositiveInfinity;
            var behaviorOverride = false;
            var behaviorDirection = float3.zero;
            if (p.BottomBehavior)
                UpdateBottomBehavior(ref nav, p, position, forward, water, flatMinY, min, max, cover, deltaTime,
                    ref behaviorLimit, ref behaviorOverride, ref behaviorDirection);
            // 進食（AQ-121）：附近有飼料時目標改為最近的一片；吃到就記下槽位，主執行緒移除。
            var feeding = Feed(i, ref nav, p, position, water, min, max, food, eaten, deltaTime);
            var anchored = p.BottomBehavior && nav.Behavior != FishBehavior.Glide;

            var reach = math.max(p.ArrivalDistance, math.min(speed * 0.5f, math.length(extents) * 0.25f));
            if (!anchored && !feeding && (math.lengthsq(nav.Target - position) < reach * reach ||
                nav.TargetAge >= p.TargetLifetime ||
                !TargetInside(water, flatMinY, min, max, nav.Target, p)))
            {
                // 底棲魚的目標點避開水草冠層底下（最多重選幾次）：茂密水草會把魚往上推（AQ-74），目標點到不了，
                // 魚會一直浮在草叢上方；鼠魚本來也是在開闊的底砂上覓食。
                for (var attempt = 0; attempt < (p.BottomBehavior ? BottomTargetAttempts : 1); attempt++)
                {
                    PickTarget(ref nav, position, min, max, extents, bandLow, bandHigh, p);
                    if (water.HasFloor) FitTargetToFloor(ref nav, water, floor, flatMinY, max.y, p);
                    if (!p.BottomBehavior) break;
                    // 貼底滑行：目標點壓到該處底砂上方的最低位置，魚沿著底砂游而不是在偏好泳層裡上下漫遊。
                    nav.Target.y = LocalMinY(water.FloorAt(nav.Target, p.PitchReach), flatMinY, max.y, p);
                    if (!UnderCanopy(cover, nav.Target)) break;
                }
            }

            // 個體巡游。緊密成群時大幅讓位給鄰居 —— 真實的魚在群裡是跟著同伴走，
            // 不是各自奔向自己的目標點；權重不歸零，否則整群會失去漫遊的動力。
            // 0.7 時 tightness 0.9 仍保留 0.37，各自的目標點會把群體拉散。
            // 追飼料時目標優先，群游只在旁邊影響。
            var wanderWeight = feeding ? FeedTargetWeight : 1f - 0.85f * p.SchoolingTightness;
            var direction = math.normalizesafe(nav.Target - position) * wanderWeight;
            var noiseTime = nav.Elapsed * p.NoiseFrequency;
            direction += new float3(
                ValueNoise(nav.NoiseSeed, noiseTime) - 0.5f,
                (ValueNoise(nav.NoiseSeed ^ 0x9E3779B9u, noiseTime + 9f) - 0.5f) * 0.4f,
                ValueNoise(nav.NoiseSeed ^ 0x85EBCA6Bu, noiseTime + 27f) - 0.5f) * p.HeadingNoise;

            var offset = i * NeighborStride;
            var neighborCount = useGrid
                ? FishNeighborSearch.FindNeighbors(i, positions, parameters, grid, cellStart, cellFish,
                    neighborIndices, neighborSqrDistances, offset, NeighborStride)
                : FindNeighbors(i, count, positions, parameters, neighborIndices, neighborSqrDistances, offset, NeighborStride);
            neighborCounts[i] = neighborCount;
            // 搶食與受驚一樣是整群朝同一方向加速：放寬鄰居的讓路限速，後排的魚才不會被前排卡住（Feed 已在上面更新 FeedLevel）。
            direction += Schooling(i, positions, forwards, speeds, p, position, math.max(nav.StartleLevel, nav.FeedLevel),
                neighborIndices, neighborSqrDistances, offset, neighborCount, out var neighborSpeedLimit, feeding ? FeedingSocialScale : 1f);

            if (nav.StartleLevel > 0f)
                direction += FleeAlongWalls(nav.FleeDirection, position, min, max, p, nav.NoiseSeed) * (nav.StartleLevel * 3f);
            // 飼料常在偏好泳層外（水面、底砂），追飼料時不拉回泳層。
            if (!feeding) direction += DepthPull(p, position, bandLow, bandHigh);
            // 貼底滑行（AQ-98）：往該處最低位置拉，底層的閃避力與航向噪音不會讓魚浮在底砂上方一兩公分。
            // 以依姿態計算的下緣（postureMin，與限速相同）為準：坡地上 min.y 可能低於它，魚會被一直往下拉、
            // 頭略朝下貼在限速的邊界上，速度上限變成零而停住。
            if (p.BottomBehavior && nav.Behavior == FishBehavior.Glide)
                direction.y += math.clamp((postureMin.y + p.BodyLength * 0.02f - position.y) / (p.BodyLength * 0.2f), -3f, 0.3f);

            // 納入接下來短時間內的加速，避免滑行低速時開始衝刺卻來不及轉彎。
            var projectedSpeed = math.min(p.BurstSpeed, speed + p.BurstAcceleration * 0.25f);
            var turnRate = math.max(0.01f, math.radians(p.MaxTurnRate));
            // 探測過遠會同時碰到相對的牆，導致高速魚在原地反覆選方向。
            var maxProbe = math.cmin(extents) * 1.1f;
            var lookAhead = math.min(maxProbe,
                projectedSpeed * p.LookAheadSeconds + projectedSpeed / turnRate * 0.5f);
            var predicted = position + forward * lookAhead;
            // 坡地：底部閃避看預測點底下的底砂，魚往上坡游時會提早抬升。
            var predictedMinY = postureMin.y;
            if (water.HasFloor)
            {
                var floorAhead = water.FloorAt(predicted, p.PitchReach);
                predictedMinY = math.min(math.max(LocalMinY(floorAhead, flatMinY, max.y, p), floorAhead + pitchLift), water.Center.y);
            }
            // 底棲魚貼底滑行時（AQ-98）缸底閃避距離縮成 30%：滑行很慢，限速與夾制足以保護；
            // 用一般的距離，閃避會把往下的期望投影掉，魚被撐在底砂上方約半個體長。
            var floorAvoidance = p.BottomBehavior && nav.Behavior == FishBehavior.Glide
                ? p.VerticalAvoidanceDistance * 0.3f : p.VerticalAvoidanceDistance;
            var wall = new float3(
                WallWeight(predicted.x - min.x, p.AvoidanceDistance) - WallWeight(max.x - predicted.x, p.AvoidanceDistance),
                WallWeight(predicted.y - predictedMinY, floorAvoidance) - WallWeight(postureMax.y - predicted.y, p.VerticalAvoidanceDistance),
                WallWeight(predicted.z - min.z, p.AvoidanceDistance) - WallWeight(max.z - predicted.z, p.AvoidanceDistance));
            // 吸附缸壁（AQ-98）：不讓缸壁把魚從要貼的那片玻璃推開；留白已由 WithBehavior 縮小，硬性夾制仍然有效。
            if (p.BottomBehavior && nav.Behavior == FishBehavior.Cling && nav.BehaviorPhase < 2)
            {
                var push = math.dot(wall, nav.BehaviorHeading);
                if (push < 0f) wall -= nav.BehaviorHeading * push;
            }
            var obstacleForce = AvoidObstacles(position, forward, projectedSpeed, p, nav.NoiseSeed,
                obstacles, obstacleCount, deltaTime, ref direction, out var obstacleLimit);
            direction += obstacleForce;
            var plantLimit = PlantCover(cover, position, p, ref direction);
            // 缸壁最後處理，障礙物的切線也不能把魚推進玻璃。
            var urgency = math.saturate(math.length(wall));
            var wallNormal = math.normalizesafe(wall);
            direction -= wallNormal * math.min(0f, math.dot(direction, wallNormal)) * urgency;
            direction += wall * p.AvoidanceWeight;

            // 卡住保險（AQ-99）：各項力剛好互相抵消時（石頭與沉木圍成的口袋、造景物貼近玻璃），
            // 期望方向可能一直指向障礙物或隨航向逐幀翻轉，魚被限速在原地。停住超過 StallSeconds 後
            // 改朝開闊處游一段：方向只看位置、不看航向，所以不會翻轉；魚轉離障礙物後限速自然解除。
            if (nav.EscapeTime > 0f)
            {
                nav.EscapeTime -= deltaTime;
                var escape = EscapeDirection(position, p, obstacles, obstacleCount, min, max, postureMin.y, postureMax.y);
                if (math.lengthsq(escape) > 1e-6f) direction = escape;
            }

            // 翻土、貼住缸壁時直接指定姿態（AQ-98）；俯仰仍受下面的上限與離底距離夾制。
            if (behaviorOverride) direction = behaviorDirection;
            // 吸附缸壁的各階段：離玻璃越近頭越要朝上，頭尾才不會伸出玻璃；離開時也先保持抬頭、退夠遠才放平，
            // 否則放平後留白變大，魚會被硬夾回（留白由 WithBehavior 依實際俯仰計算）。
            if (p.BottomBehavior && nav.Behavior == FishBehavior.Cling)
            {
                var room = math.saturate((DistanceToGlass(position, nav.BehaviorHeading, water) - FishSteeringParams.ClingMargin) / math.max(p.PitchReach, 1e-4f));
                var minTangent = math.sqrt(math.max(0f, 1f - room * room)) / math.max(room, 1e-3f);
                var flat = math.length(new float2(direction.x, direction.z));
                direction.y = math.max(direction.y, flat * minTangent);
            }

            // 正面朝牆時給側向轉彎一個確定方向，避免 180 度方向的旋轉軸不穩定。
            if (math.dot(math.normalizesafe(direction), forward) < -0.85f)
            {
                direction += math.cross(Up, forward) * ((nav.NoiseSeed & 1u) == 0u ? 0.6f : -0.6f);
            }

            var horizontal = new float3(direction.x, 0f, direction.z);
            if (math.lengthsq(horizontal) < 1e-8f)
            {
                horizontal = new float3(forward.x, 0f, forward.z);
                if (math.lengthsq(horizontal) < 1e-8f) horizontal = new float3(0f, 0f, 1f);
                direction.x = horizontal.x;
                direction.z = horizontal.z;
            }
            // 貼近底砂或水面時，期望的俯仰也不能讓頭尾穿出去；越靠近邊界，魚身越平。
            var pitchSine = water.MaxPitchSine(position.y, floor, p);
            var pitchTangent = pitchSine / math.sqrt(math.max(1e-6f, 1f - pitchSine * pitchSine));
            var verticalLimit = math.length(horizontal) * math.min(p.MaxPitchTangent, pitchTangent);
            direction.y = math.clamp(direction.y, -verticalLimit, verticalLimit);

            var speedLimit = math.min(math.min(math.min(neighborSpeedLimit, plantLimit), behaviorLimit),
                math.min(obstacleLimit, SpeedLimit(position, forward, postureMin, postureMax, p, deltaTime)));
            // 只計造景物造成的停住：貼底的鼠魚常被缸底限速壓得很低，那是缸壁投影會自行解開的正常滑行。
            var stalled = obstacleLimit <= speedLimit && speedLimit < p.BurstSpeed * StallSpeedFraction;
            nav.StallTime = stalled ? nav.StallTime + deltaTime : 0f;
            if (nav.StallTime >= StallSeconds)
            {
                nav.EscapeTime = EscapeSeconds;
                nav.StallTime = 0f;
            }

            navStates[i] = nav;
            desiredForwards[i] = math.normalizesafe(direction);
            speedLimits[i] = speedLimit;
        }

        // ------------------------------------------------------------------
        // 進食（AQ-121）

        /// <summary>追飼料時目標方向的權重（一般漫遊是 1 − 0.85 × 緊密度）。</summary>
        private const float FeedTargetWeight = 1.4f;
        /// <summary>中上層的魚只追離底砂至少這麼高的飼料：沉到底的留給底棲魚。</summary>
        private const float MidwaterFoodHeight = 0.06f;
        /// <summary>底棲魚只吃離底砂這個高度以內的飼料。</summary>
        private const float BottomFoodHeight = 0.04f;
        /// <summary>開飯訊號：離落點超過這個水平距離就衝刺過去，接近後在落點下方等待。</summary>
        private const float CallRushDistance = 0.15f;
        /// <summary>搶食時對齊與聚集的強度比例：每條魚各自衝向食物，不被同伴原本的方向拉住（分離維持原樣，避免互撞）。</summary>
        private const float FeedingSocialScale = 0.3f;

        /// <summary>
        /// 找最近、可吃的飼料片並把目標設在那裡（夾進可活動範圍）；到達就吃掉。回傳這一步是否在追飼料。
        /// 受驚、吃飽、底棲魚在翻土以外的行為中（吸附缸壁的留白較小，中途改游會被夾回）時不追。
        /// </summary>
        private static bool Feed(int i, ref FishNavState nav, in FishSteeringParams p, float3 position,
            in FishWaterVolume water, float3 min, float3 max, in FishFoodSampler food, NativeArray<int> eaten, float deltaTime)
        {
            if (eaten.IsCreated) eaten[i] = -1;
            nav.Satiety = math.max(0f, nav.Satiety - food.DigestRate * deltaTime);
            var wasFeeding = nav.FeedLevel > 0f;
            nav.FeedLevel = 0f;
            // 還能再吃下一整片才追：吃完一片後飽足度立刻開始消化，用「小於上限」會馬上又去追下一片。
            var hungry = nav.StartleLevel < 0.3f && nav.Satiety + 1f <= food.Capacity + 1e-3f;
            var eligible = food.Valid && hungry &&
                           (!p.BottomBehavior || nav.Behavior == FishBehavior.Glide || nav.Behavior == FishBehavior.Forage);
            var best = -1;
            var bestAim = float3.zero;
            var bestDistance = food.DetectRadius * food.DetectRadius;
            for (var f = 0; eligible && f < food.Count; f++)
            {
                var point = food.Points[f].xyz;
                var aboveFloor = point.y - water.FloorAt(point, 0f);
                if (p.BottomBehavior ? aboveFloor > BottomFoodHeight : aboveFloor < MidwaterFoodHeight) continue;
                var aim = math.clamp(point, min, max);
                var distance = math.lengthsq(aim - position);
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = f;
                bestAim = aim;
            }
            if (best < 0 && food.CallActive && hungry && !p.BottomBehavior)
            {
                // 開飯訊號：附近還沒有可吃的飼料（還在空中或剛倒下）時，游到落點下方的淺層等待；底棲魚等飼料沉底。
                var call = food.CallPoint;
                call.y = math.min(call.y, max.y) - MidwaterFoodHeight * 0.5f;
                nav.Target = math.clamp(call, min, max);
                nav.TargetAge = 0f;
                var away = math.length((nav.Target - position).xz);
                nav.FeedLevel = away > CallRushDistance ? math.max(food.Excitement, food.CallExcitement) : food.Excitement;
                return true;
            }
            if (best < 0)
            {
                // 吃完或飼料不見了：馬上重選一般的目標點，不要繼續往最後一片飼料的位置游。
                if (wasFeeding) nav.TargetAge = p.TargetLifetime;
                return false;
            }
            // 翻土中看到飼料就改為滑行過去（翻土與滑行的留白相同，不會被夾回）。
            if (p.BottomBehavior && nav.Behavior == FishBehavior.Forage) StartGlide(ref nav, p);
            nav.Target = bestAim;
            nav.TargetAge = 0f;
            nav.FeedLevel = food.Excitement;
            if (math.sqrt(bestDistance) <= p.PitchReach + food.EatDistance)
            {
                if (eaten.IsCreated) eaten[i] = food.Slots[best];
                nav.Satiety += 1f;
                nav.FeedCount++;
            }
            return true;
        }

        // ------------------------------------------------------------------
        // 底棲行為（AQ-98）：貼底滑行 → 翻土／吸附缸壁／上浮換氣 → 回到滑行。
        // 狀態存在 FishNavState，亂數用魚自己的種子，同一條魚每次模擬結果一致。

        private static void UpdateBottomBehavior(ref FishNavState nav, in FishSteeringParams p, float3 position, float3 forward,
            in FishWaterVolume water, float flatMinY, float3 min, float3 max, in PlantCoverSampler cover, float deltaTime,
            ref float speedLimit, ref bool overrideDirection, ref float3 overrideValue)
        {
            if (nav.BehaviorTime < 0f && nav.Behavior == FishBehavior.Glide && nav.BehaviorPhase == 0) StartGlide(ref nav, p);
            // 受驚時中斷，交回一般的逃竄。吸附缸壁要先退回一般留白，否則留白一放大就會被硬夾回。
            if (nav.StartleLevel > 0.3f && nav.Behavior != FishBehavior.Glide)
            {
                if (nav.Behavior == FishBehavior.Cling) BeginClingRelease(ref nav, p, position, water);
                else StartGlide(ref nav, p);
            }
            var arrive = math.max(0.004f, p.BodyLength * 0.2f);
            switch (nav.Behavior)
            {
                case FishBehavior.Glide:
                    speedLimit = p.GlideSpeed;
                    nav.BehaviorTime -= deltaTime;
                    if (nav.BehaviorTime <= 0f && nav.StartleLevel < 0.05f)
                        ChooseNextBehavior(ref nav, p, position, forward, water, flatMinY, min, max, cover);
                    break;

                case FishBehavior.Forage:
                    nav.BehaviorTime -= deltaTime;
                    if (nav.BehaviorPhase == 0)
                    {
                        // 一邊往前滑一邊調整到翻土高度：魚中心在頭朝下時吻部剛好碰到底砂的高度（以吻部底下的底砂計算）。
                        // 錨點跟著魚往前移，只看高度是否到位：固定的錨點在有水流時常被推過頭，魚繞著錨點打轉到不了
                        // （Showcase 過濾器的水流與滑行速度相當）。滑進水草冠層底下就放棄，回到滑行。
                        speedLimit = p.GlideSpeed;
                        var anchor = math.clamp(position + nav.BehaviorHeading * p.BodyLength, min, max);
                        var snoutFloor = water.FloorAt(position + nav.BehaviorHeading * p.PitchReach, p.PitchReach);
                        anchor.y = math.min(math.max(snoutFloor + p.ForageHeight, LocalMinY(snoutFloor, flatMinY, max.y, p)), max.y);
                        nav.BehaviorAnchor = anchor;
                        SetAnchorTarget(ref nav);
                        if (UnderCanopy(cover, anchor) || UnderCanopy(cover, position)) RetrySoon(ref nav, p);
                        else if (math.abs(position.y - anchor.y) < arrive)
                        {
                            nav.BehaviorPhase = 1;
                            nav.BehaviorTime = RandomRange(ref nav.Random, p.ForageSeconds);
                            var flat = new float3(forward.x, 0f, forward.z);
                            nav.BehaviorHeading = math.lengthsq(flat) > 1e-6f ? math.normalize(flat) : new float3(0f, 0f, 1f);
                            nav.ForageCount++;
                        }
                        else if (nav.BehaviorTime <= 0f) StartGlide(ref nav, p);
                    }
                    else
                    {
                        // 停下、頭朝下，吻部左右小幅擺動翻動底砂。
                        speedLimit = p.GlideSpeed * 0.08f;
                        nav.Target = position;
                        nav.TargetAge = 0f;
                        var wiggle = 0.3f * math.sin(nav.Elapsed * 2f * math.PI * 1.6f);
                        var h = nav.BehaviorHeading;
                        var side = new float3(h.z, 0f, -h.x);
                        overrideDirection = true;
                        overrideValue = h * math.cos(wiggle) + side * math.sin(wiggle) - Up * p.ForagePitchTangent;
                        // 被水流推進草叢邊緣也停止翻土。
                        if (nav.BehaviorTime <= 0f || UnderCanopy(cover, position)) StartGlide(ref nav, p);
                    }
                    break;

                case FishBehavior.Cling:
                    if (nav.BehaviorPhase == 0)
                    {
                        // 先游到玻璃前方（一般留白處）、吸附高度的位置：抬頭需要離底砂夠高，貼近玻璃需要先抬頭。
                        speedLimit = p.GlideSpeed;
                        SetAnchorTarget(ref nav);
                        nav.BehaviorTime -= deltaTime;
                        // 比錨點高也算到達（例如錨點底下有造景物，魚降不下去）：在所在的高度吸附。
                        var toAnchor = nav.BehaviorAnchor - position;
                        if (math.length(toAnchor.xz) < arrive && toAnchor.y < arrive)
                        {
                            nav.BehaviorPhase = 1;
                            nav.BehaviorTime = RandomRange(ref nav.Random, p.ClingSeconds);
                            nav.ClingCount++;
                        }
                        else if (nav.BehaviorTime <= 0f) BeginClingRelease(ref nav, p, position, water);
                    }
                    else if (nav.BehaviorPhase == 1)
                    {
                        // 面向玻璃抬頭：留白隨俯仰縮小，魚一邊抬頭一邊慢慢貼上玻璃（腹部朝玻璃），之後只緩慢移動。
                        speedLimit = p.GlideSpeed * 0.15f;
                        nav.Target = position;
                        nav.TargetAge = 0f;
                        overrideDirection = true;
                        overrideValue = nav.BehaviorHeading + Up * p.ClingPitchTangent;
                        nav.BehaviorTime -= deltaTime;
                        if (nav.BehaviorTime <= 0f) BeginClingRelease(ref nav, p, position, water);
                    }
                    else
                    {
                        // 離開：先保持抬頭原地轉身背對玻璃（頭尾在任何偏航下水平伸出的距離都一樣），再往外游；
                        // 退回一般留白之內才恢復滑行，留白放大時不會被硬夾回。
                        SetAnchorTarget(ref nav);
                        // 以正規化的水平方向判斷是否已轉離玻璃（超過 120°）：抬頭 60° 時水平分量只剩 0.5，
                        // 未正規化的點積最多剛好 −0.5，航向漸近時永遠達不到門檻，魚會一直原地轉身（卡在吸附狀態）。
                        // 轉身最多 ReleaseTurnSeconds 秒，之後直接往外游，避免任何原因轉不過去時永遠卡住。
                        nav.BehaviorTime -= deltaTime;
                        var flat = math.normalizesafe(new float3(forward.x, 0f, forward.z));
                        var facing = math.dot(flat, nav.BehaviorHeading);
                        if (facing > -0.5f && nav.BehaviorTime > 0f)
                        {
                            speedLimit = 0f;
                            overrideDirection = true;
                            overrideValue = -nav.BehaviorHeading + Up * p.ClingPitchTangent;
                        }
                        else speedLimit = p.GlideSpeed;
                        if (DistanceToGlass(position, nav.BehaviorHeading, water) >= p.BaseClearanceRadius + 0.001f) StartGlide(ref nav, p);
                    }
                    break;

                case FishBehavior.Breathe:
                    // 直線衝到水面，碰到水面就回到底層。
                    SetAnchorTarget(ref nav);
                    nav.BehaviorTime -= deltaTime;
                    if (position.y >= nav.BehaviorAnchor.y - arrive || nav.BehaviorTime <= 0f) StartGlide(ref nav, p);
                    break;
            }
        }

        private static void SetAnchorTarget(ref FishNavState nav)
        {
            nav.Target = nav.BehaviorAnchor;
            nav.TargetAge = 0f;
        }

        private static void StartGlide(ref FishNavState nav, in FishSteeringParams p)
        {
            nav.Behavior = FishBehavior.Glide;
            nav.BehaviorPhase = 0;
            nav.BehaviorTime = RandomRange(ref nav.Random, p.GlideSeconds);
            // 立刻重選一個貼底的目標點。
            nav.TargetAge = p.TargetLifetime;
        }

        /// <summary>行為因為水草冠層而放棄時，只滑行一小段就重選：魚游出草叢後很快就會開始翻土。</summary>
        private static void RetrySoon(ref FishNavState nav, in FishSteeringParams p)
        {
            StartGlide(ref nav, p);
            nav.BehaviorTime = math.min(nav.BehaviorTime, CanopyRetrySeconds);
        }

        private static void ChooseNextBehavior(ref FishNavState nav, in FishSteeringParams p, float3 position, float3 forward,
            in FishWaterVolume water, float flatMinY, float3 min, float3 max, in PlantCoverSampler cover)
        {
            var roll = NextFloat01(ref nav.Random);
            if (roll < p.BehaviorChances.x)
            {
                // 翻土：就在前方不遠處。錨點放在前方一個體長：抬升到翻土高度的過程在前進途中完成，不必原地繞圈爬升。
                // 前方是水草冠層底下就依序改試兩側與後方；四周都是草叢就繼續滑行，下次再找。
                var flat = math.normalizesafe(new float3(forward.x, 0f, forward.z), new float3(0f, 0f, 1f));
                var side = new float3(flat.z, 0f, -flat.x);
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    var heading = attempt switch
                    {
                        0 => flat,
                        1 => math.normalize(flat + side),
                        2 => math.normalize(flat - side),
                        3 => side,
                        _ => -side,
                    };
                    var anchor = math.clamp(position + heading * p.BodyLength, min, max);
                    var floor = water.FloorAt(anchor, p.PitchReach);
                    anchor.y = math.min(math.max(floor + p.ForageHeight, LocalMinY(floor, flatMinY, max.y, p)), max.y);
                    if (UnderCanopy(cover, anchor)) continue;
                    Begin(ref nav, FishBehavior.Forage, anchor, heading, 6f);
                    return;
                }
                RetrySoon(ref nav, p);
            }
            else if (roll < p.BehaviorChances.y)
            {
                // 吸附缸壁：最近的一片玻璃；錨點在一般留白處、吸附高度，到了再抬頭貼上去。
                var lo = position - (water.Center - water.Extents);
                var hi = water.Center + water.Extents - position;
                var heading = new float3(-1f, 0f, 0f);
                var nearest = lo.x;
                if (hi.x < nearest) { nearest = hi.x; heading = new float3(1f, 0f, 0f); }
                if (lo.z < nearest) { nearest = lo.z; heading = new float3(0f, 0f, -1f); }
                if (hi.z < nearest) { heading = new float3(0f, 0f, 1f); }
                var anchor = math.clamp(position, min, max);
                var glass = math.dot(water.Center, heading) + math.dot(water.Extents, math.abs(heading));
                var along = glass - p.BaseClearanceRadius - 0.005f;
                anchor += heading * (along - math.dot(anchor, heading));
                var floor = water.FloorAt(anchor, p.PitchReach);
                anchor.y = math.min(floor + p.ClingHeight, max.y);
                // 最近的玻璃前是草叢（後景水草通常沿後玻璃種）就不吸附，繼續滑行。
                if (UnderCanopy(cover, anchor)) RetrySoon(ref nav, p);
                else Begin(ref nav, FishBehavior.Cling, anchor, heading, 15f);
            }
            else if (roll < p.BehaviorChances.z)
            {
                // 上浮換氣：往前上方衝到水面。
                var flat = math.normalizesafe(new float3(forward.x, 0f, forward.z), new float3(0f, 0f, 1f));
                var anchor = math.clamp(position + flat * p.BodyLength * 2f, min, max);
                anchor.y = max.y;
                Begin(ref nav, FishBehavior.Breathe, anchor, flat, 10f);
                nav.BreatheCount++;
            }
            else StartGlide(ref nav, p);
        }

        /// <summary>點是否在茂密水草的冠層底下（PlantCover 會把魚往上推、到不了的位置）。</summary>
        private static bool UnderCanopy(in PlantCoverSampler cover, float3 point)
        {
            if (!cover.Valid || cover.AvoidWeight <= 0f) return false;
            var sample = cover.Sample(point.xz);
            return sample.x > CanopyDensity && sample.y > point.y;
        }

        private static void Begin(ref FishNavState nav, int behavior, float3 anchor, float3 heading, float timeout)
        {
            nav.Behavior = behavior;
            nav.BehaviorPhase = 0;
            nav.BehaviorAnchor = anchor;
            nav.BehaviorHeading = heading;
            nav.BehaviorTime = timeout;
        }

        /// <summary>吸附缸壁的最後一段：錨點退到一般留白之內，離開玻璃後才恢復滑行。</summary>
        /// <summary>吸附缸壁結束時原地轉身的時間上限（秒）。鼠魚 80°/s，轉 180° 約 2.3 秒。</summary>
        private const float ReleaseTurnSeconds = 3f;

        private static void BeginClingRelease(ref FishNavState nav, in FishSteeringParams p, float3 position, in FishWaterVolume water)
        {
            nav.BehaviorPhase = 2;
            nav.BehaviorTime = ReleaseTurnSeconds;
            var back = DistanceToGlass(position, nav.BehaviorHeading, water) - (p.BaseClearanceRadius + 0.01f);
            nav.BehaviorAnchor = position + nav.BehaviorHeading * math.min(0f, back);
        }

        /// <summary>魚中心沿 heading（指向玻璃的單位軸向）到那片玻璃的距離。</summary>
        private static float DistanceToGlass(float3 position, float3 heading, in FishWaterVolume water) =>
            math.dot(water.Center, heading) + math.dot(water.Extents, math.abs(heading)) - math.dot(position, heading);

        private static float RandomRange(ref uint state, float2 range) => math.lerp(range.x, range.y, NextFloat01(ref state));

        /// <summary>底棲魚選目標點時，避開水草冠層底下最多嘗試幾次（AQ-98）。</summary>
        private const int BottomTargetAttempts = 4;
        /// <summary>水草密度超過這個值、且冠層高於該點，就算在草叢裡（AQ-98）。</summary>
        private const float CanopyDensity = .2f;
        /// <summary>因為水草冠層放棄行為後，隔多久重選（秒）。</summary>
        private const float CanopyRetrySeconds = 1.5f;

        /// <summary>
        /// 健康造成的速度上限（AQ-113）：以當幀的衝刺速度（已含受驚加成）為基準，健康 0.9 以上為 100%（不受影響）；
        /// 越虛弱越慢，最低為 25%，也就不太能衝刺，巡游速度也跟著下降。
        /// </summary>
        internal static float VitalitySpeedLimit(float burstSpeed, float vitality) =>
            burstSpeed * math.lerp(0.25f, 1f, math.smoothstep(0.1f, 0.9f, vitality));

        /// <summary>造景物造成的速度上限低於爆發速度的這個比例就算停住（AQ-99）。</summary>
        private const float StallSpeedFraction = .05f;
        /// <summary>連續停住多久進入脫困模式（秒）。</summary>
        private const float StallSeconds = 1f;
        /// <summary>脫困模式持續時間（秒）。</summary>
        private const float EscapeSeconds = 2f;

        /// <summary>
        /// 脫困方向：附近造景物（避讓距離內，越深越強）與缸壁的外法線加權和，再加一點向上 ——
        /// 缸內開闊處通常在上方，底棲魚貼著底砂時水平方向常被石頭與沉木包住。
        /// </summary>
        private static float3 EscapeDirection(float3 position, in FishSteeringParams p,
            NativeArray<FishObstacleData> obstacles, int count, float3 min, float3 max, float minY, float maxY)
        {
            var escape = Up * .3f;
            for (var o = 0; o < count; o++)
            {
                var distance = obstacles[o].Distance(position, out var normal) - p.ClearanceRadius;
                escape += normal * math.clamp(1f - distance / p.AvoidanceDistance, 0f, 2f);
            }
            escape += new float3(
                WallWeight(position.x - min.x, p.AvoidanceDistance) - WallWeight(max.x - position.x, p.AvoidanceDistance),
                WallWeight(position.y - minY, p.VerticalAvoidanceDistance) - WallWeight(maxY - position.y, p.VerticalAvoidanceDistance),
                WallWeight(position.z - min.z, p.AvoidanceDistance) - WallWeight(max.z - position.z, p.AvoidanceDistance));
            return escape;
        }

        /// <summary>
        /// 茂密水草是軟障礙物（AQ-74）：魚在冠層以下時，依密度與沒入冠層的深度（一個體長內漸強）
        /// 往密度下降的方向與上方偏移，並把速度上限壓到爆發速度的 SpeedFactor 倍；冠層以上不受影響。回傳速度上限。
        /// </summary>
        private static float PlantCover(in PlantCoverSampler cover, float3 position, in FishSteeringParams p, ref float3 direction)
        {
            if (!cover.Valid || cover.AvoidWeight <= 0f) return float.PositiveInfinity;
            var sample = cover.Sample(position.xz);
            var submerged = math.saturate((sample.y - position.y) / math.max(p.BodyLength, 1e-3f));
            var weight = sample.x * submerged;
            if (weight <= 1e-3f) return float.PositiveInfinity;
            var gradient = cover.Gradient(position.xz);
            var away = math.normalizesafe(new float3(-gradient.x, 0f, -gradient.y));
            direction += (away * 0.6f + Up * 0.5f) * (weight * cover.AvoidWeight);
            return p.BurstSpeed * math.lerp(1f, cover.SpeedFactor, weight);
        }

        private static readonly float3 Up = new float3(0f, 1f, 0f);

        /// <summary>前向多點與擴張半徑形成探測錐；正對中心時以穩定的左右偏向解開對稱。</summary>
        private static float3 AvoidObstacles(float3 position, float3 forward, float speed,
            in FishSteeringParams p, uint seed, NativeArray<FishObstacleData> obstacles, int count,
            float dt, ref float3 cruise, out float speedLimit)
        {
            speedLimit = float.PositiveInfinity;
            var force = float3.zero;
            var turnRate = math.max(.01f, math.radians(p.MaxTurnRate));
            var reach = math.max(p.BodyLength * 2f, speed * p.LookAheadSeconds + speed / turnRate);
            // 逐組合併（AQ-102）：同一個造景物的避障盒在陣列中相鄰，推力取「依權重加權平均的方向 × 組內最大權重」。
            // 單一避障盒的組與原本完全相同；沉木由十幾個小盒子組成，不再同時給魚好幾份推力，方向也在盒子之間連續。
            var group = int.MinValue;
            var groupForce = float3.zero;
            var groupWeight = 0f;
            var groupMax = 0f;
            for (var o = 0; o < count; o++)
            {
                var obstacle = obstacles[o];
                if (obstacle.Group != group)
                {
                    force += FlushGroup(groupForce, groupWeight, groupMax);
                    group = obstacle.Group;
                    groupForce = float3.zero;
                    groupWeight = 0f;
                    groupMax = 0f;
                }
                var distance = obstacle.Distance(position, out var normal) - p.ClearanceRadius;
                var toward = -math.dot(forward, normal);
                if (toward > .001f)
                {
                    var limit = math.max(0f, distance) * math.min(turnRate * .6f, .7f / dt) / toward;
                    // 留白內只靠接近速率限速會得到 0（AQ-99）：魚夾在造景物與玻璃之間、兩邊留白重疊時，
                    // 缸壁最後處理，會把期望方向壓回略朝向造景物，魚永遠停在原地。
                    // 航向接近切線時保留滑行速度，朝內的分量只有 speed × toward，魚能沿表面滑出留白。
                    var slide = p.BurstSpeed * SlideSpeedFraction * math.saturate(1f - toward / SlideMaxToward);
                    speedLimit = math.min(speedLimit, math.max(limit, slide));
                }
                var weight = 0f;
                for (var sample = 0; sample <= 4; sample++)
                {
                    var fraction = sample / 4f;
                    var probe = position + forward * (reach * fraction);
                    var probeDistance = obstacle.Distance(probe, out _) - p.ClearanceRadius;
                    var influence = p.AvoidanceDistance * (1f + fraction * .5f);
                    weight = math.max(weight, math.saturate(1f - probeDistance / influence) * (1f - .35f * fraction));
                }
                if (weight <= 0f) continue;
                var side = math.normalizesafe(math.cross(Up, forward));
                if (math.lengthsq(side) < .001f) side = new float3(1f, 0f, 0f);
                var sideDot = math.dot(side, normal);
                side *= math.abs(sideDot) > .05f ? math.sign(sideDot) : ((seed & 1u) == 0u ? 1f : -1f);
                // 投影成障礙物表面的切線，持續繞行而不是停在正前方。
                // 切線留在水平面（AQ-99）：水平的 side 投影到帶向上分量的法線平面時，切線會大幅朝下，
                // 把貼底的鼠魚壓向底砂、水平方向轉不出去。上下交給法線與缸底閃避，繞行只負責水平繞過造景物；
                // 法線本來就水平時（盒子側面）結果與原本相同，法線朝正上方時 side 本身就是切線。
                var flatNormal = math.normalizesafe(new float3(normal.x, 0f, normal.z));
                var tangent = math.lengthsq(flatNormal) > 0f
                    ? math.normalizesafe(side - flatNormal * math.dot(side, flatNormal))
                    : side;
                cruise -= normal * math.min(0f, math.dot(cruise, normal)) * weight;
                // 已經在留白內時法線優先，越深推得越強，把魚推出留白而不是只沿表面繞行。
                var inside = math.saturate(-distance / math.max(p.ClearanceRadius, 1e-4f));
                // 背對障礙物時 side 與法線幾乎垂直，切線的左右每轉一度就翻一次，期望方向逐幀左右切換，
                // 魚在缸壁留白邊界原地抖動、被限速到 0（AQ-99）。背離時依左右判斷的明確程度淡出切線，
                // 大小隨 |sideDot| 連續歸零，翻面時不會跳動；朝向或平行障礙物時維持原本的繞行。
                var away = math.saturate(-toward / .2f);
                var orbit = 1.2f * math.lerp(1f, math.saturate(math.abs(sideDot) / .3f), away);
                groupForce += (normal * (1f + 2f * inside) + tangent * orbit) * (weight * p.AvoidanceWeight);
                groupWeight += weight;
                groupMax = math.max(groupMax, weight);
            }
            return force + FlushGroup(groupForce, groupWeight, groupMax);
        }

        /// <summary>一組避障盒的合力：加權總和除以權重和（加權平均的方向與大小），再乘組內最大權重。</summary>
        private static float3 FlushGroup(float3 weightedForce, float weightSum, float weightMax) =>
            weightSum > 0f ? weightedForce * (weightMax / weightSum) : float3.zero;

        /// <summary>留白內航向接近切線時保留的滑行速度，以爆發速度的倍數表示（AQ-99）。</summary>
        private const float SlideSpeedFraction = .5f;
        /// <summary>保留滑行速度的航向上限：航向朝向障礙物的分量達到此值（約偏入表面 30°）時滑行速度降為 0。</summary>
        private const float SlideMaxToward = .5f;

        /// <summary>
        /// Boids 三法則。只和同種魚成群，鄰居由呼叫端先查好放在暫存區的 [offset, offset + neighborCount)。
        ///
        /// 鄰居查詢在魚數達 <see cref="FishNeighborGrid.MinFishCount"/> 時走空間網格（AQ-24），
        /// 以下走 O(n²) 全配對。
        /// </summary>
        private static float3 Schooling(
            int i, NativeArray<float3> positions, NativeArray<float3> forwards, NativeArray<float> speeds,
            in FishSteeringParams p, float3 position, float startleLevel,
            NativeArray<int> neighborIndices, NativeArray<float> neighborSqrDistances, int offset, int neighborCount,
            out float speedLimit, float socialScale = 1f)
        {
            speedLimit = float.PositiveInfinity;
            if (neighborCount == 0) return float3.zero;

            var separation = float3.zero;
            var alignment = float3.zero;
            var center = float3.zero;
            // 分離只作用在略大於分離半徑的範圍。範圍過大（原本 1.8 倍）會把整群撐成
            // 間距 2.5 體長的鬆散一片，緊密度 0.9 與 0 在空間上看不出差別。
            var separationReach = p.SeparationRadius * SeparationReachScale;
            var forward = forwards[i];
            for (var n = 0; n < neighborCount; n++)
            {
                var j = neighborIndices[offset + n];
                var toNeighbor = positions[j] - position;
                var distance = math.sqrt(neighborSqrDistances[offset + n]);
                alignment += forwards[j];
                center += positions[j];
                if (distance < separationReach && p.SeparationRadius > 0f)
                {
                    // 保留距離權重，不再正規化合力；重疊時使用反對稱方向拆開。
                    var away = distance > 1e-6f ? -toNeighbor / distance
                        : (i < j ? new float3(1f, 0f, 0f) : new float3(-1f, 0f, 0f));
                    // 預留轉向距離，抵達分離半徑前就開始讓路；近距離迎面時先減速再轉。
                    // 以相對速度計算接近速率：鄰居若也朝同方向游開（整群一起逃竄或巡游），
                    // 可用的接近預算要加上它離開的速度。只看自己的航向會讓後排的魚被前排卡住，
                    // 受驚時一半的時間被限速，逃竄看起來軟弱無力。
                    var closing = -math.dot(forward, away);
                    if (closing > .01f)
                    {
                        var receding = -math.dot(forwards[j], away) * speeds[j];
                        // 受驚時放寬預算：整群轉向逃竄時魚與魚的相對方向會重新排列，
                        // 維持平時的限速會讓群體中間的魚被鄰居卡到幾乎停住。
                        var budget = math.max(0f, distance - p.BodyLength * .8f) * math.radians(p.MaxTurnRate) * .6f
                            * (1f + 4f * startleLevel);
                        speedLimit = math.min(speedLimit, math.max(0f, budget + receding) / closing);
                    }
                    // 硬核排斥：間距低於 0.75 倍分離半徑才出現，越近越強。
                    // 只靠 reach/d − 1 在近距離增長太慢（0.6 倍半徑時只有 1），
                    // 魚多時群體內部的擠壓會把魚壓到穿模；平常約 1 倍半徑的平衡間距不受影響。
                    var coreRadius = p.SeparationRadius * .75f;
                    var core = math.saturate((coreRadius - distance) / coreRadius);
                    separation += away * math.min(6f,
                        separationReach / math.max(distance, p.SeparationRadius * 0.1f) - 1f + core * 4f);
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
                + math.normalizesafe(alignment) * (p.AlignmentWeight * tightness * 1.5f * socialScale)
                + ClampLength((center - position) / math.max(p.SeparationRadius * 2f, 1e-4f), 1f)
                    * (p.CohesionWeight * tightness * socialScale);
        }

        /// <summary>
        /// 分離力的作用範圍，以分離半徑的倍數表示。
        /// 緊密群游時，群體內部的魚被外圍的聚集力擠壓，間距會落在約 0.9～1 倍分離半徑。
        /// 調大會讓間距變大、群體變鬆（1.8 倍時約 2.5 體長，看不出群游）。
        /// </summary>
        private const float SeparationReachScale = 1.2f;

        /// <summary>
        /// O(n²) 全配對的最近鄰查詢，結果寫進暫存區的 [offset, offset + 回傳值)。
        /// 魚數未達網格門檻時是正式路徑；同時是驗證網格版本的參考實作。
        /// </summary>
        internal static int FindNeighbors(int i, int count, NativeArray<float3> positions,
            NativeArray<FishSteeringParams> parameters, NativeArray<int> indices, NativeArray<float> sqrDistances,
            int offset, int stride)
        {
            var p = parameters[i];
            var position = positions[i];
            var neighborCount = 0;
            if (p.NeighborRadius <= 0f) return 0;

            var capacity = math.min(p.MaxNeighbors, stride);
            var radiusSqr = p.NeighborRadius * p.NeighborRadius;
            var worstSlot = -1;
            for (var j = 0; j < count; j++)
            {
                if (j == i) continue;
                if (parameters[j].SpeciesId != p.SpeciesId) continue;
                var sqr = math.lengthsq(positions[j] - position);
                if (sqr > radiusSqr) continue;

                if (neighborCount < capacity)
                {
                    indices[offset + neighborCount] = j;
                    sqrDistances[offset + neighborCount] = sqr;
                    neighborCount++;
                    if (neighborCount == capacity) worstSlot = FarthestSlot(sqrDistances, offset, capacity);
                }
                else if (sqr < sqrDistances[offset + worstSlot])
                {
                    // 額滿之後只留更近的，避免密集區的平均值被遠處的魚稀釋。
                    indices[offset + worstSlot] = j;
                    sqrDistances[offset + worstSlot] = sqr;
                    worstSlot = FarthestSlot(sqrDistances, offset, capacity);
                }
            }
            return neighborCount;
        }

        /// <summary>暫存區 [offset, offset + length) 中距離最遠的槽位（相對 offset）。</summary>
        internal static int FarthestSlot(NativeArray<float> sqrDistances, int offset, int length)
        {
            var slot = 0;
            for (var n = 1; n < length; n++)
            {
                if (sqrDistances[offset + n] > sqrDistances[offset + slot]) slot = n;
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
        private static float3 FleeAlongWalls(float3 flee, float3 position, float3 min, float3 max,
            in FishSteeringParams p, uint seed)
        {
            // 範圍依逃竄速度計算：要在撞牆前轉過去，需要約 1.5 倍探測時間的路程。
            var range = math.max(math.max(p.AvoidanceDistance * 2f, p.BodyLength * 4f),
                p.BurstSpeed * p.LookAheadSeconds * 1.5f);
            var slid = flee;
            for (var axis = 0; axis < 3; axis++)
            {
                var component = flee[axis];
                if (math.abs(component) < 1e-5f) continue;
                var distance = component > 0f ? max[axis] - position[axis] : position[axis] - min[axis];
                slid[axis] = component * math.saturate(distance / range);
            }

            var lost = math.saturate(1f - math.lengthsq(slid));
            if (lost <= 1e-4f) return flee;
            var side = math.cross(Up, flee);
            side.y = 0f;
            if (math.lengthsq(side) < 1e-6f) side = new float3(1f, 0f, 0f);
            side = math.normalize(side);
            var toCenter = math.dot(side, (min + max) * 0.5f - position);
            var sign = math.abs(toCenter) > 1e-4f ? math.sign(toCenter) : ((seed & 2u) == 0u ? 1f : -1f);
            return math.normalizesafe(slid + side * (sign * math.sqrt(lost)));
        }

        /// <summary>
        /// 泳層偏好。在偏好區間內完全不施力，超出後在數個體長之內平滑增強。
        /// 刻意不硬夾 y 座標 —— 那會讓魚貼著一個看不見的平面滑行。
        /// </summary>
        private static float3 DepthPull(in FishSteeringParams p, float3 position, float low, float high)
        {
            if (p.DepthWeight <= 0f) return float3.zero;
            var softness = math.max(p.BodyLength * 4f, 1e-4f);
            if (position.y < low)
            {
                return Up * (p.DepthWeight * math.saturate((low - position.y) / softness));
            }
            if (position.y > high)
            {
                return -Up * (p.DepthWeight * math.saturate((position.y - high) / softness));
            }
            return float3.zero;
        }

        private static float3 ClampLength(float3 value, float maxLength)
        {
            var lengthSq = math.lengthsq(value);
            return lengthSq > maxLength * maxLength ? value * (maxLength / math.sqrt(lengthSq)) : value;
        }

        /// <summary>
        /// 轉向速率有限時必須保留轉彎時間，極高的速度不能只靠更遠的探測距離處理。
        /// 回傳無限大代表不限速。
        /// </summary>
        private static float SpeedLimit(
            float3 position, float3 forward, float3 min, float3 max,
            in FishSteeringParams p, float deltaTime)
        {
            var limit = float.PositiveInfinity;
            var rate = math.min(math.radians(p.MaxTurnRate) * 0.7f, 0.8f / math.max(deltaTime, 1e-5f));
            for (var axis = 0; axis < 3; axis++)
            {
                var component = forward[axis];
                if (math.abs(component) < 0.0001f) continue;
                var distance = component > 0f ? max[axis] - position[axis] : position[axis] - min[axis];
                limit = math.min(limit, math.max(0f, distance) * rate / math.abs(component));
            }
            return limit;
        }

        /// <summary>把位置夾回可活動範圍，回傳是否真的動到。主執行緒在 scatter 時呼叫。</summary>
        internal static bool ClampToBounds(ref Vector3 position, float3 min, float3 max)
        {
            float3 original = position;
            var clamped = math.clamp(original, min, max);
            if (math.lengthsq(clamped - original) <= 1e-12f) return false;
            position = clamped;
            return true;
        }

        private static void PickTarget(
            ref FishNavState nav, float3 position, float3 min, float3 max, float3 extents,
            float bandLow, float bandHigh, in FishSteeringParams p)
        {
            var inset = math.min(extents * 0.4f, p.TargetInset);
            var low = min + inset;
            var high = max - inset;

            // 目標點的高度限制在偏好泳層內。
            // 少了這一步，選點會把魚往整缸各處拉，與泳層拉力直接對打 ——
            // 底棲魚會被拉到中層，泳層偏好等於失效。
            //
            // 高度刻意不套用 targetInset：內縮是為了避免選到貼牆的點，
            // 但底棲魚的目標點本來就該貼著底部，兩者相疊會把可用區間壓成空集合。
            low.y = math.max(min.y, bandLow);
            high.y = math.min(max.y, bandHigh);
            if (low.y > high.y)
            {
                // 魚體留白讓偏好泳層整段不可達，改取最接近的可用高度。
                var reachable = math.clamp((bandLow + bandHigh) * 0.5f, min.y, max.y);
                low.y = reachable;
                high.y = reachable;
            }
            // 選離目前位置較遠的點；限制嘗試次數，狹小魚缸也不會卡在迴圈內。
            var bestDistance = -1f;
            for (var attempt = 0; attempt < 6; attempt++)
            {
                // 三個分量依序取亂數，順序與移植前相同。
                var rx = NextFloat01(ref nav.Random);
                var ry = NextFloat01(ref nav.Random);
                var rz = NextFloat01(ref nav.Random);
                var candidate = math.lerp(low, high, new float3(rx, ry, rz));
                var distance = math.lengthsq(candidate - position);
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

        private static bool Contains(float3 min, float3 max, float3 point) =>
            math.all(point >= min) && math.all(point <= max);

        /// <summary>坡地時，魚中心在底砂高度 floor 上方的最低位置（平面水域下緣與上緣之間）。</summary>
        private static float LocalMinY(float floor, float flatMinY, float maxY, in FishSteeringParams p) =>
            math.min(math.max(flatMinY, floor + p.VerticalClearance), maxY);

        /// <summary>目標點仍在可活動範圍內；坡地時高度下限取目標點自己底下的底砂。</summary>
        private static bool TargetInside(in FishWaterVolume water, float flatMinY, float3 min, float3 max, float3 target,
            in FishSteeringParams p)
        {
            if (!water.HasFloor) return Contains(min, max, target);
            var targetMin = min;
            targetMin.y = LocalMinY(water.FloorAt(target, p.PitchReach), flatMinY, max.y, p);
            return Contains(targetMin, max, target);
        }

        /// <summary>
        /// 坡地時把目標點的高度換算到目標點的水深：保留「在水深中的相對位置」，
        /// 底棲魚往坡上游時目標點跟著貼底，而不是停在出發處的絕對高度。
        /// </summary>
        private static void FitTargetToFloor(ref FishNavState nav, in FishWaterVolume water, float floor, float flatMinY,
            float maxY, in FishSteeringParams p)
        {
            var target = nav.Target;
            var targetFloor = water.FloorAt(target, p.PitchReach);
            var fraction = (target.y - floor) / math.max(1e-4f, water.Top - floor);
            var y = targetFloor + fraction * (water.Top - targetFloor);
            nav.Target.y = math.clamp(y, LocalMinY(targetFloor, flatMinY, maxY, p), maxY);
        }

        // 等同 Mathf.SmoothStep(1, 0, t)：兩者都是 3t² − 2t³ 的 Hermite 曲線。
        private static float WallWeight(float distance, float avoidanceDistance) =>
            1f - math.smoothstep(0f, 1f, math.saturate(distance / avoidanceDistance));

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
            var floor = math.floor(t);
            var cell = (int)floor;
            var f = t - floor;
            f = f * f * (3f - 2f * f); // smoothstep，一階導數連續，航向才不會有折點
            return math.lerp(Hash01(seed, cell), Hash01(seed, cell + 1), f);
        }
    }
}

using Unity.Mathematics;

namespace Aquarium.Fish
{
    /// <summary>
    /// FishMotor 用到的物種參數，只在 FishProfile 變更時於主執行緒烘一次（AQ-26）。
    /// 只放數值型別，直接放在 NativeArray 裡給 Burst Job 讀。
    /// </summary>
    internal readonly struct FishMotorParams
    {
        public readonly float MinSpeed;
        public readonly float BurstSpeed;
        public readonly float BurstAcceleration;
        public readonly float BurstDuration;
        public readonly float BurstIntervalMin;
        public readonly float BurstIntervalMax;
        public readonly float DragCoefficient;
        public readonly float FleeSpeedMultiplier;
        public readonly float StartleDecayRate;
        /// <summary>最大角速度（度／秒）。</summary>
        public readonly float MaxTurnRate;
        public readonly float TurnBendGain;
        public readonly float MaxTurnBend;
        public readonly float TurnBendDamping;
        public readonly float StrideDistance;
        public readonly float WaveAmplitude;
        public readonly float CoastWaveAmplitudeScale;

        // 讀 FishProfile（managed），只在主執行緒呼叫。
        /// <param name="sizeScale">個體體長倍率（AQ-146）：速度以體長／秒思考，大魚游得快、步幅大、擺幅大。</param>
        /// <param name="speedScale">個體個性造成的速度倍率（AQ-146）。</param>
        public FishMotorParams(FishProfile profile, float sizeScale = 1f, float speedScale = 1f)
        {
            var speed = sizeScale * speedScale;
            MinSpeed = profile.MinSpeed * speed;
            BurstSpeed = profile.BurstSpeed * speed;
            BurstAcceleration = profile.BurstAcceleration * speed;
            BurstDuration = profile.BurstDuration;
            BurstIntervalMin = profile.BurstIntervalMin;
            BurstIntervalMax = profile.BurstIntervalMax;
            DragCoefficient = profile.DragCoefficient;
            FleeSpeedMultiplier = profile.FleeSpeedMultiplier;
            StartleDecayRate = profile.StartleDecayRate;
            MaxTurnRate = profile.MaxTurnRate;
            TurnBendGain = profile.TurnBendGain;
            MaxTurnBend = profile.MaxTurnBend;
            TurnBendDamping = profile.TurnBendDamping;
            StrideDistance = profile.StrideDistance * sizeScale;
            // shader 在擺動之後才乘上體長倍率（_Individual2.z），擺幅以網格空間計，不再重複縮放。
            WaveAmplitude = profile.WaveAmplitude;
            CoastWaveAmplitudeScale = profile.CoastWaveAmplitudeScale;
        }
    }

    /// <summary>
    /// 一條魚的運動狀態。單魚模式存在 FishMotor 裡；註冊到 FishSchool 後搬進 NativeArray，
    /// 由 Job 推進，註銷時再交還給 FishMotor，游動不會中斷。
    /// </summary>
    internal struct FishMotorState
    {
        /// <summary>擺尾相位（弧度，0～2π）。</summary>
        public float Phase;
        /// <summary>平滑後的擺尾出力，0 為穩定滑行、1 為全力。</summary>
        public float TailBeatDrive;
        /// <summary>目前速度（公尺／秒）。</summary>
        public float Speed;
        /// <summary>阻尼後的 C 形彎曲量，推給 shader 的 _TurnBend。</summary>
        public float TurnBend;
        /// <summary>近乎反向轉彎時鎖定的轉向邊，0 表示未鎖定。</summary>
        public float AvoidanceTurnSide;
        public bool Bursting;
        public float StageElapsed;
        /// <summary>本次滑行長度在 BurstIntervalMin～Max 之間的取樣位置。</summary>
        public float CoastIntervalSample;
        public Random Random;
    }

    /// <summary>
    /// FishMotor 的純運算層：速度節奏、轉向與擺尾相位（AQ-26）。
    ///
    /// 所有函式都是 static，參數只有 blittable struct，不碰 Transform、不配置記憶體：
    /// 群游時由 <see cref="FishMotionJob"/> 以 Burst 在工作執行緒執行，
    /// 單魚模式則由 FishMotor 直接在主執行緒呼叫，兩者共用同一份實作。
    ///
    /// 數學刻意對照 Mathf／Quaternion 的原始版本逐步搬過來（DeltaAngle、SignedAngle、Euler 的 ZXY 順序），
    /// 避免行為在改寫前後出現可見差異。
    /// </summary>
    internal static class FishMotion
    {
        private const float TwoPi = math.PI * 2f;

        /// <summary>受驚程度高於此值時強制進入衝刺。</summary>
        private const float ForcedBurstStartleLevel = 0.3f;
        private const float TailBeatAttackRate = 12f;
        private const float TailBeatReleaseRate = 7f;

        public static float3 Forward(quaternion rotation) => math.mul(rotation, new float3(0f, 0f, 1f));

        /// <summary>
        /// 衝刺後滑行：短暫出力加速，然後停止出力任阻力減速，如此反覆。
        /// 真實的魚不是等速前進的。
        /// </summary>
        public static void TickSpeed(ref FishMotorState state, in FishMotorParams p, float startleLevel, float deltaTime)
        {
            state.StageElapsed += deltaTime;
            var duration = state.Bursting
                ? p.BurstDuration
                : math.lerp(p.BurstIntervalMin, p.BurstIntervalMax, state.CoastIntervalSample);
            if (state.StageElapsed >= duration || (!state.Bursting && state.Speed <= p.MinSpeed))
            {
                state.Bursting = !state.Bursting;
                state.StageElapsed = 0f;
                if (!state.Bursting)
                {
                    state.CoastIntervalSample = state.Random.NextFloat();
                }
            }

            // 只在驚嚇程度仍高時強制衝刺。門檻若太低（例如 0.01），
            // 2.5 秒的衰減常數要約 11 秒才放開，魚會一直全速逃竄；
            // 0.3 約在 1.2 個時間常數後放開，之後交回衝刺滑行節奏、由阻力平滑減速。
            if (startleLevel > ForcedBurstStartleLevel)
            {
                state.Bursting = true;
                state.StageElapsed = 0f;
            }
            var burstLimit = p.BurstSpeed * math.lerp(1f, p.FleeSpeedMultiplier, math.saturate(startleLevel));
            if (state.Bursting)
            {
                state.Speed = MoveTowards(state.Speed, burstLimit, p.BurstAcceleration * (1f + startleLevel) * deltaTime);
            }
            else
            {
                // 停止出力後只剩阻力；速度過低時由下一次衝刺恢復動力。
                state.Speed *= math.exp(-p.DragCoefficient * deltaTime);
            }

            state.Speed = math.clamp(state.Speed, 0f, burstLimit);
        }

        /// <summary>朝 desired 轉向，並更新 C 形彎曲量。</summary>
        public static void TickHeading(ref FishMotorState state, ref quaternion rotation, float3 desired,
            in FishMotorParams p, float startleLevel, float deltaTime)
        {
            var previousForward = Forward(rotation);
            desired = math.lengthsq(desired) > 1e-8f ? math.normalize(desired) : previousForward;

            // 偏航與俯仰共用角速度預算，避免幾乎反向的目標沿大圓路徑向上翻轉。
            var yaw = math.degrees(math.atan2(previousForward.x, previousForward.z));
            var pitch = math.degrees(math.asin(math.clamp(previousForward.y, -1f, 1f)));
            var desiredYaw = desired.x * desired.x + desired.z * desired.z > 1e-8f
                ? math.degrees(math.atan2(desired.x, desired.z))
                : yaw;
            var desiredPitch = math.degrees(math.asin(math.clamp(desired.y, -1f, 1f)));
            var yawDelta = DeltaAngle(yaw, desiredYaw);
            // 近乎反向的 steering 會跨越 ±180°；鎖定一段轉彎方向，避免每幀左右換邊而卡牆。
            if (math.abs(yawDelta) > 120f)
            {
                if (state.AvoidanceTurnSide == 0f) state.AvoidanceTurnSide = Sign(yawDelta);
                yawDelta = math.abs(yawDelta) * state.AvoidanceTurnSide;
            }
            else state.AvoidanceTurnSide = 0f;
            var pitchDelta = desiredPitch - pitch;
            var angle = math.sqrt(yawDelta * yawDelta + pitchDelta * pitchDelta);
            var blend = angle > 1e-5f ? math.min(1f, p.MaxTurnRate * (1f + startleLevel) * deltaTime / angle) : 1f;
            // 與 Quaternion.Euler 相同的 ZXY 旋轉順序。
            rotation = quaternion.EulerZXY(math.radians(-(pitch + pitchDelta * blend)), math.radians(yaw + yawDelta * blend), 0f);

            UpdateTurnBend(ref state, previousForward, Forward(rotation), p, deltaTime);
        }

        /// <summary>
        /// 把俯仰限制在 |sin 俯仰| ≤ maxSine 之內，偏航不變。回傳是否真的動到。
        /// 旋轉慣例與 <see cref="TickHeading"/> 相同（ZXY、無側傾）。
        /// </summary>
        public static bool ClampPitch(ref quaternion rotation, float maxSine)
        {
            var forward = Forward(rotation);
            if (math.abs(forward.y) <= maxSine) return false;
            var yaw = math.atan2(forward.x, forward.z);
            var pitch = math.asin(math.clamp(forward.y, -maxSine, maxSine));
            rotation = quaternion.EulerZXY(-pitch, yaw, 0f);
            return true;
        }

        /// <summary>
        /// 擺尾相位每幀累加。
        ///
        /// 頻率由 stride length 決定：游得快就擺得快，兩者自動保持一致。
        /// 累加而非「時間 × 頻率」——後者在頻率改變的瞬間乘積會跳值，尾巴會彈一下。
        /// </summary>
        public static void TickTailBeat(ref FishMotorState state, in FishMotorParams p, float deltaTime)
        {
            // 衝刺快速恢復擺尾，滑行則慢慢收小；相位照游速持續推進。
            var targetDrive = state.Bursting ? 1f : 0f;
            var rate = state.Bursting ? TailBeatAttackRate : TailBeatReleaseRate;
            state.TailBeatDrive = math.lerp(state.TailBeatDrive, targetDrive, 1f - math.exp(-rate * deltaTime));

            var frequency = state.Speed / p.StrideDistance;
            state.Phase += deltaTime * TwoPi * frequency;

            // 長時間累積會讓 float 精度流失造成抖動；sin 有週期性，取模是安全的
            if (state.Phase > TwoPi)
            {
                state.Phase -= TwoPi * math.floor(state.Phase / TwoPi);
            }
        }

        /// <summary>
        /// 轉彎時把身體彎成 C 形。必須阻尼平滑 ——
        /// 直接把角速度餵給 shader，角速度的細微變化會讓身體顫動。
        /// </summary>
        private static void UpdateTurnBend(ref FishMotorState state, float3 previousForward, float3 newForward,
            in FishMotorParams p, float deltaTime)
        {
            // 只取水平偏航；純俯仰不應造成側向彎曲。
            var yawDelta = SignedYawAngle(previousForward, newForward);
            var angularSpeed = yawDelta / deltaTime; // 度／秒

            var target = math.clamp(angularSpeed * p.TurnBendGain, -p.MaxTurnBend, p.MaxTurnBend);

            // 與幀率無關的指數平滑
            var blend = 1f - math.exp(-p.TurnBendDamping * deltaTime);
            state.TurnBend = math.lerp(state.TurnBend, target, math.saturate(blend));
        }

        /// <summary>
        /// 兩個方向投影到水平面後的有號夾角（度），對應
        /// Vector3.SignedAngle(ProjectOnPlane(a, up), ProjectOnPlane(b, up), up)。
        /// </summary>
        private static float SignedYawAngle(float3 a, float3 b)
        {
            a.y = 0f;
            b.y = 0f;
            var aa = math.lengthsq(a);
            var bb = math.lengthsq(b);
            if (aa <= 1e-8f || bb <= 1e-8f) return 0f;
            var denominator = math.sqrt(aa * bb);
            if (denominator < 1e-15f) return 0f;
            var unsigned = math.degrees(math.acos(math.clamp(math.dot(a, b) / denominator, -1f, 1f)));
            return unsigned * Sign(math.cross(a, b).y);
        }

        /// <summary>對應 Mathf.DeltaAngle：current 到 target 的最短有號角差（度）。</summary>
        private static float DeltaAngle(float current, float target)
        {
            var delta = target - current;
            delta = math.clamp(delta - math.floor(delta / 360f) * 360f, 0f, 360f);
            if (delta > 180f) delta -= 360f;
            return delta;
        }

        /// <summary>對應 Mathf.Sign：0 視為正。</summary>
        private static float Sign(float value) => value >= 0f ? 1f : -1f;

        private static float MoveTowards(float current, float target, float maxDelta)
        {
            if (math.abs(target - current) <= maxDelta) return target;
            return current + math.sign(target - current) * maxDelta;
        }
    }
}

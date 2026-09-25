using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 驅動一條魚的游動與擺尾。
    ///
    /// 負責三件事：
    /// 1. 速度的「衝刺後滑行」節奏
    /// 2. 朝 <see cref="DesiredForward"/> 平滑轉向
    /// 3. 依游速累加擺尾相位，並把 _Phase / _Amplitude / _TurnBend 推給 shader
    ///
    /// 導航（決定 DesiredForward）不在這裡，由 <see cref="FishSchool"/> 集中計算。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class FishMotor : MonoBehaviour
    {
        private static readonly int PhaseId = Shader.PropertyToID("_Phase");
        private static readonly int AmplitudeId = Shader.PropertyToID("_Amplitude");
        private static readonly int TurnBendId = Shader.PropertyToID("_TurnBend");

        private const float TwoPi = Mathf.PI * 2f;

        /// <summary>受驚程度高於此值時強制進入衝刺。</summary>
        private const float ForcedBurstStartleLevel = 0.3f;

        [SerializeField] private FishProfile profile;

        [Tooltip("沒有外部導航時，自行以雜訊緩慢漂移航向。AQ-10 接上導航後關閉")]
        [SerializeField] private bool wanderWhenUnsteered = true;

        [Tooltip("讓每條魚的擺尾與漂移不同步。留 0 則在 Awake 隨機產生")]
        [SerializeField] private float seed;

        /// <summary>期望的前進方向，由導航邏輯每幀設定。</summary>
        public Vector3 DesiredForward
        {
            get => desiredForward;
            set
            {
                desiredForward = value;
                externallySteered = true;
            }
        }

        /// <summary>解除外部導航，恢復 Inspector 設定的漂移行為。</summary>
        public void ClearSteering()
        {
            externallySteered = false;
            speedLimit = float.PositiveInfinity;
            StartleLevel = 0f;
        }

        /// <summary>目前速度（公尺／秒）。</summary>
        public float Speed => speed;

        /// <summary>
        /// 本幀的速度上限（公尺／秒），由 <see cref="FishSchool"/> 每幀依缸壁距離設定。
        /// 沒有 School 驅動時為無限大，等同不限速。
        /// </summary>
        internal float SpeedLimit
        {
            get => speedLimit;
            set => speedLimit = value;
        }

        public FishProfile Profile => profile;

        /// <summary>目前擺尾頻率（Hz），由速度與 stride 換算。</summary>
        public float TailBeatFrequency => profile != null ? speed / profile.StrideDistance : 0f;

        public bool IsBursting => bursting;
        internal float StartleLevel { get; set; }

        private Renderer cachedRenderer;
        private FishAgent agent;
        private MaterialPropertyBlock propertyBlock;

        private Vector3 desiredForward;
        private bool externallySteered;
        private Quaternion initialHeading;
        private float phase;
        private float speed;
        private float speedLimit;
        private float turnBend;
        private float avoidanceTurnSide;

        private bool bursting;
        private float stageElapsed;
        private float coastIntervalSample;

        private void Awake() => Initialize();

        /// <summary>
        /// 建立執行期狀態。
        ///
        /// 刻意抽出成可重複呼叫的方法，而不是只寫在 Awake 裡：
        /// Play 模式中重新編譯程式會觸發 domain reload，未加 [SerializeField] 的私有欄位
        /// （propertyBlock、cachedRenderer、agent、phase、speed…）全部會被重置為預設值，
        /// 而 Awake 不會為既有元件再執行一次。
        /// 不處理的話 PushToShader 會把 null 傳進 Renderer.GetPropertyBlock，每幀丟出例外。
        /// </summary>
        private void Initialize()
        {
            cachedRenderer = GetComponent<Renderer>();
            agent = GetComponent<FishAgent>();
            propertyBlock = new MaterialPropertyBlock();
            speedLimit = float.PositiveInfinity;

            if (Mathf.Approximately(seed, 0f))
            {
                seed = Random.Range(0f, 1000f);
            }

            // 每條魚的起始相位不同，否則整群會同步擺尾
            phase = Random.Range(0f, TwoPi);
            speed = profile != null ? profile.CruiseSpeed : 0f;
            initialHeading = transform.rotation;
            if (!externallySteered)
            {
                desiredForward = transform.forward;
            }
            coastIntervalSample = Random.value;
            stageElapsed = profile != null ? Random.value * profile.BurstIntervalMin : 0f;
            if (profile != null)
            {
                PushToShader();
            }
        }

        private void Update()
        {
            // 已註冊到 FishSchool 的魚改由 School 驅動：
            // steering、移動與缸壁夾制必須在同一幀內依序發生，交給兩個 Update 會差一幀。
            if (agent != null && agent.IsRegistered)
            {
                return;
            }
            Simulate(Time.deltaTime);
        }

        // 保持模擬步驟獨立，Editor 驗證可用固定步長重現加速與轉向。
        // 單魚模式走這裡；FishSchool 則分別呼叫 TickSpeed 與 TickMotion，
        // 以便在兩者之間插入集中式的 steering。
        private void Simulate(float deltaTime)
        {
            if (!TickSpeed(deltaTime))
            {
                return;
            }
            TickMotion(deltaTime);
        }

        /// <summary>
        /// 推進衝刺滑行的速度節奏。FishSchool 在 gather 之前呼叫，
        /// 讓 steering 的探測距離用到本幀的速度。
        /// </summary>
        /// <returns>是否可以繼續執行 <see cref="TickMotion"/>。</returns>
        internal bool TickSpeed(float deltaTime)
        {
            if (profile == null)
            {
                return false;
            }

            // domain reload 後非序列化欄位會失效且 Awake 不會再執行，以此為哨兵重建狀態
            if (propertyBlock == null)
            {
                Initialize();
            }

            if (deltaTime <= 0f)
            {
                return false;
            }

            UpdateSpeed(deltaTime);
            return true;
        }

        /// <summary>依 <see cref="DesiredForward"/> 轉向、前進，並更新擺尾與 shader 參數。</summary>
        internal void TickMotion(float deltaTime)
        {
            if (profile == null || propertyBlock == null || deltaTime <= 0f)
            {
                return;
            }

            UpdateHeading(deltaTime);
            speed = Mathf.Min(speed, speedLimit);
            transform.position += transform.forward * (speed * deltaTime);

            UpdatePhase(deltaTime);
            PushToShader();
        }

        // ------------------------------------------------------------------

        /// <summary>
        /// 衝刺後滑行：短暫出力加速，然後停止出力任阻力減速，如此反覆。
        /// 真實的魚不是等速前進的。
        /// </summary>
        private void UpdateSpeed(float deltaTime)
        {
            stageElapsed += deltaTime;
            var duration = bursting
                ? profile.BurstDuration
                : Mathf.Lerp(profile.BurstIntervalMin, profile.BurstIntervalMax, coastIntervalSample);
            if (stageElapsed >= duration || (!bursting && speed <= profile.MinSpeed))
            {
                bursting = !bursting;
                stageElapsed = 0f;
                if (!bursting)
                {
                    coastIntervalSample = Random.value;
                }
            }

            // 只在驚嚇程度仍高時強制衝刺。門檻若太低（例如 0.01），
            // 2.5 秒的衰減常數要約 11 秒才放開，魚會一直全速逃竄；
            // 0.3 約在 1.2 個時間常數後放開，之後交回衝刺滑行節奏、由阻力平滑減速。
            if (StartleLevel > ForcedBurstStartleLevel)
            {
                bursting = true;
                stageElapsed = 0f;
            }
            var burstLimit = profile.BurstSpeed * Mathf.Lerp(1f, profile.FleeSpeedMultiplier, StartleLevel);
            if (bursting)
            {
                speed = Mathf.MoveTowards(speed, burstLimit, profile.BurstAcceleration * (1f + StartleLevel) * deltaTime);
            }
            else
            {
                // 停止出力後只剩阻力；速度過低時由下一次衝刺恢復動力。
                speed *= Mathf.Exp(-profile.DragCoefficient * deltaTime);
            }

            speed = Mathf.Clamp(speed, 0f, burstLimit);
        }

        private void UpdateHeading(float deltaTime)
        {
            if (wanderWhenUnsteered && !externallySteered)
            {
                desiredForward = WanderDirection();
            }

            var desired = DesiredForward.sqrMagnitude > 1e-8f
                ? DesiredForward.normalized
                : transform.forward;

            // 偏航與俯仰共用角速度預算，避免幾乎反向的目標沿大圓路徑向上翻轉。
            var previousForward = transform.forward;
            var yaw = Mathf.Atan2(previousForward.x, previousForward.z) * Mathf.Rad2Deg;
            var pitch = Mathf.Asin(Mathf.Clamp(previousForward.y, -1f, 1f)) * Mathf.Rad2Deg;
            var desiredYaw = desired.x * desired.x + desired.z * desired.z > 1e-8f
                ? Mathf.Atan2(desired.x, desired.z) * Mathf.Rad2Deg
                : yaw;
            var desiredPitch = Mathf.Asin(Mathf.Clamp(desired.y, -1f, 1f)) * Mathf.Rad2Deg;
            var yawDelta = Mathf.DeltaAngle(yaw, desiredYaw);
            // 近乎反向的 steering 會跨越 ±180°；鎖定一段轉彎方向，避免每幀左右換邊而卡牆。
            if (Mathf.Abs(yawDelta) > 120f)
            {
                if (avoidanceTurnSide == 0f) avoidanceTurnSide = Mathf.Sign(yawDelta);
                yawDelta = Mathf.Abs(yawDelta) * avoidanceTurnSide;
            }
            else avoidanceTurnSide = 0f;
            var pitchDelta = desiredPitch - pitch;
            var angle = Mathf.Sqrt(yawDelta * yawDelta + pitchDelta * pitchDelta);
            var blend = angle > 1e-5f ? Mathf.Min(1f, profile.MaxTurnRate * (1f + StartleLevel) * deltaTime / angle) : 1f;
            transform.rotation = Quaternion.Euler(-(pitch + pitchDelta * blend), yaw + yawDelta * blend, 0f);
            var newForward = transform.forward;

            UpdateTurnBend(previousForward, newForward, deltaTime);
        }

        /// <summary>
        /// 轉彎時把身體彎成 C 形。必須阻尼平滑 ——
        /// 直接把角速度餵給 shader，角速度的細微變化會讓身體顫動。
        /// </summary>
        private void UpdateTurnBend(Vector3 previousForward, Vector3 newForward, float deltaTime)
        {
            // 只取水平偏航；純俯仰不應造成側向彎曲。
            var previousYaw = Vector3.ProjectOnPlane(previousForward, Vector3.up);
            var newYaw = Vector3.ProjectOnPlane(newForward, Vector3.up);
            var yawDelta = previousYaw.sqrMagnitude > 1e-8f && newYaw.sqrMagnitude > 1e-8f
                ? Vector3.SignedAngle(previousYaw, newYaw, Vector3.up)
                : 0f;
            var angularSpeed = yawDelta / deltaTime; // 度／秒

            var target = Mathf.Clamp(
                angularSpeed * profile.TurnBendGain,
                -profile.MaxTurnBend,
                profile.MaxTurnBend);

            // 與幀率無關的指數平滑
            var blend = 1f - Mathf.Exp(-profile.TurnBendDamping * deltaTime);
            turnBend = Mathf.Lerp(turnBend, target, blend);
        }

        /// <summary>
        /// 擺尾相位每幀累加。
        ///
        /// 頻率由 stride length 決定：游得快就擺得快，兩者自動保持一致。
        /// 累加而非「時間 × 頻率」——後者在頻率改變的瞬間乘積會跳值，尾巴會彈一下。
        /// </summary>
        private void UpdatePhase(float deltaTime)
        {
            var frequency = speed / profile.StrideDistance;
            phase += deltaTime * TwoPi * frequency;

            // 長時間累積會讓 float 精度流失造成抖動；sin 有週期性，取模是安全的
            if (phase > TwoPi)
            {
                phase -= TwoPi * Mathf.Floor(phase / TwoPi);
            }
        }

        /// <summary>
        /// 用 MaterialPropertyBlock 寫入逐實例參數。
        /// 直接改 sharedMaterial 會讓所有魚同步；改 material 則會產生材質實例，
        /// 階段 2 有大量的魚時兩者都不可行。
        /// </summary>
        private void PushToShader()
        {
            cachedRenderer.GetPropertyBlock(propertyBlock);
            propertyBlock.SetFloat(PhaseId, phase);
            propertyBlock.SetFloat(AmplitudeId, profile.WaveAmplitude);
            propertyBlock.SetFloat(TurnBendId, turnBend);
            cachedRenderer.SetPropertyBlock(propertyBlock);
        }

        /// <summary>
        /// 佔位用的航向漂移，讓 FishMotor 不必等導航就能單獨測試。
        /// 用 Perlin 雜訊而非亂數，航向才會連續而不是每幀跳動。
        /// </summary>
        private Vector3 WanderDirection()
        {
            var t = Time.time * profile.WanderFrequency;
            var yaw = (Mathf.PerlinNoise(seed, t) - 0.5f) * 2f * profile.WanderYawRange;
            var pitch = (Mathf.PerlinNoise(seed + 37f, t) - 0.5f) * 2f * profile.WanderPitchRange;
            return initialHeading * Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward;
        }
    }
}

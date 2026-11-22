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
    /// 運算本身在 <see cref="FishMotion"/>（Burst 純函式）。單魚模式由這裡在主執行緒呼叫；
    /// 註冊到 <see cref="FishSchool"/> 後，狀態搬進 School 的 NativeArray，由 Job 推進（AQ-26），
    /// 這個元件只剩設定與 shader 參數推送，對外的 Speed 等屬性改讀 School 的資料。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class FishMotor : MonoBehaviour
    {
        private static readonly int FishKitFinPoseId = Shader.PropertyToID("_FishKitFinPose");
        private static readonly int FishKitStyleId = Shader.PropertyToID("_FishKitStyle");
        private static readonly int FishKitSteeringId = Shader.PropertyToID("_FishKitSteering");
        private static readonly int FishKitEnvelopeId = Shader.PropertyToID("_FishKitEnvelope");
        private static readonly int WaveLengthId = Shader.PropertyToID("_WaveLength");
        private static readonly int FishKitMotionId = Shader.PropertyToID("_FishKitMotion");
        private static readonly int PhaseId = Shader.PropertyToID("_Phase");
        private static readonly int AmplitudeId = Shader.PropertyToID("_Amplitude");
        private static readonly int TurnBendId = Shader.PropertyToID("_TurnBend");
        private static readonly int CurrentPoseId = Shader.PropertyToID("_CurrentPose");
        private static readonly int HealthId = Shader.PropertyToID("_Health");
        private static readonly int FishMaskModeId = Shader.PropertyToID("_FishMaskMode");
        private static readonly int IndividualId = Shader.PropertyToID("_Individual");
        private static readonly int Individual2Id = Shader.PropertyToID("_Individual2");
        private static readonly int FinRootZId = Shader.PropertyToID("_FinRootZ");
        private static readonly int RigidFrontId = Shader.PropertyToID("_RigidFront");
        // 每個網格的身體後端（尾鰭開始的 z）只算一次（AQ-146）。
        private static readonly System.Collections.Generic.Dictionary<Mesh, float> finRootCache = new System.Collections.Generic.Dictionary<Mesh, float>();

        private const float TwoPi = Mathf.PI * 2f;

        [SerializeField] private FishProfile profile;

        [Header("水流姿態")]
        [Tooltip("流速換算成姿態的倍率；0 會平滑回到原姿態")]
        [Range(0f, 2f)] [SerializeField] private float currentResponse = 1f;
        [Tooltip("達到最大反應的相對流速（公尺／秒）")]
        [Min(0.01f)] [SerializeField] private float currentReferenceSpeed = 0.08f;
        [Tooltip("姿態平滑速率（1/秒），越大越快跟上流速變化")]
        [Min(0f)] [SerializeField] private float currentDamping = 5f;
        [Tooltip("全力逆流時的抬頭角度（度）")]
        [Range(0f, 30f)] [SerializeField] private float currentMaxPitch = 7f;
        [Tooltip("全速側流時的側傾角度（度）")]
        [Range(0f, 30f)] [SerializeField] private float currentMaxRoll = 8f;
        [Tooltip("全力逆流時額外增加的擺尾頻率（Hz）")]
        [Min(0f)] [SerializeField] private float currentExtraTailBeat = 1.5f;
        [Tooltip("全力逆流時擺尾振幅增加的比例")]
        [Range(0f, 2f)] [SerializeField] private float currentAmplitudeGain = 0.45f;
        [Tooltip("側流造成的身體彎曲，相對於擺尾振幅的比例")]
        [Range(0f, 2f)] [SerializeField] private float currentBendGain = 0.6f;
        private FishCurrentState current;
        public float CurrentEffort => current.Pose.x;

        /// <summary>
        /// Inspector 的水流姿態參數；群游每步讀一次交給 Burst Job（AQ-40）。
        /// 範圍限制統一在這裡（Inspector 屬性不約束 YAML／反射寫入），FishCurrentResponse 不再重複檢查。
        /// </summary>
        internal FishCurrentParams FlowParams => new FishCurrentParams
        {
            Response = Mathf.Clamp(currentResponse, 0f, 2f),
            ReferenceSpeed = Mathf.Max(0.01f, currentReferenceSpeed),
            Damping = Mathf.Max(0f, currentDamping),
            MaxPitch = Mathf.Clamp(currentMaxPitch, 0f, 30f) * Mathf.Deg2Rad,
            MaxRoll = Mathf.Clamp(currentMaxRoll, 0f, 30f) * Mathf.Deg2Rad,
            ExtraTailBeat = Mathf.Max(0f, currentExtraTailBeat),
        };

        /// <summary>水流姿態狀態。群游由 School 的 Job 推進後寫回，註冊／註銷時交接，姿態連續。</summary>
        internal FishCurrentState FlowPose
        {
            get => current;
            set => current = value;
        }

        [Tooltip("沒有外部導航時，自行以雜訊緩慢漂移航向。AQ-10 接上導航後關閉")]
        [SerializeField] private bool wanderWhenUnsteered = true;

        [Tooltip("讓每條魚的擺尾與漂移不同步。留 0 則在 Awake 隨機產生")]
        [SerializeField] private float seed;

        /// <summary>期望的前進方向。單魚模式由外部設定；群游時為 School 本幀算出的方向。</summary>
        public Vector3 DesiredForward
        {
            get => TryGetSchool(out var school, out var index) ? school.GetDesiredForward(index) : desiredForward;
            set
            {
                desiredForward = value;
                externallySteered = true;
            }
        }

        /// <summary>
        /// 執行期建立的魚（AQ-118）設定物種與種子；須在 GameObject 啟用（Awake）之前呼叫，與 Build 場景時的序列化設定相同。
        /// </summary>
        public void Configure(FishProfile fishProfile, float randomSeed, bool wander)
        {
            profile = fishProfile;
            seed = randomSeed;
            wanderWhenUnsteered = wander;
        }

        /// <summary>解除外部導航，恢復 Inspector 設定的漂移行為。</summary>
        public void ClearSteering()
        {
            externallySteered = false;
        }

        /// <summary>目前速度（公尺／秒）。</summary>
        public float Speed => CurrentState.Speed;

        public FishProfile Profile => profile;

        [System.NonSerialized] private FishIndividual individual;
        [System.NonSerialized] private FishProfile individualProfile;
        [System.NonSerialized] private int individualSeed;
        [System.NonSerialized] private bool hasIndividual;

        /// <summary>
        /// 這條魚的個體差異（AQ-146）：由物種的差異設定與魚的種子決定（FishAgent 的種子，沒有時用這裡的種子）。
        /// 延遲計算，編輯模式的驗證不經過 Awake 也能讀取。
        /// </summary>
        public FishIndividual Individual
        {
            get
            {
                var currentSeed = IndividualSeed;
                if (!hasIndividual || individualProfile != profile || individualSeed != currentSeed)
                {
                    individual = profile != null ? FishIndividual.Sample(profile.Variation, currentSeed) : FishIndividual.Neutral;
                    individualProfile = profile;
                    individualSeed = currentSeed;
                    hasIndividual = true;
                }
                return individual;
            }
        }

        private int IndividualSeed
        {
            get
            {
                var fishAgent = Agent;
                return fishAgent != null ? fishAgent.Seed : Mathf.RoundToInt(seed * 1000f);
            }
        }

        /// <summary>這條魚的實際體長（公尺）：物種體長 × 個體差異。</summary>
        public float BodyLength => profile != null ? profile.BodyLength * Individual.Size : 0f;

        /// <summary>基礎擺尾頻率（Hz），由速度與 stride 換算。</summary>
        public float TailBeatFrequency => profile != null ? Speed / (profile.StrideDistance * Individual.Size) : 0f;

        public bool IsBursting => CurrentState.Bursting;

        /// <summary>單魚模式的運動狀態，供 Editor 驗證直接設定邊界條件。群游時以 School 的為準。</summary>
        internal ref FishMotorState State => ref state;

        private Renderer cachedRenderer;
        private FishAgent agent;
        private MaterialPropertyBlock propertyBlock;
        private bool usesFishKitMotion;
        [System.NonSerialized] private FishAnimationState animationState;
        [System.NonSerialized] private FishAnimationPose animationPose;
        private Vector3 previousVisualForward;
        internal FishAnimationPose VisualPose => animationPose;
        private int lastFinFrame = -1;
        [System.NonSerialized] private FishRenderMaterialCache.Entry renderingMaterial;

        private Vector3 desiredForward;
        private bool externallySteered;
        private Quaternion initialHeading;
        private FishMotorState state;

        private FishMotorState CurrentState =>
            TryGetSchool(out var school, out var index) && school.TryGetMotorState(index, out var schoolState) ? schoolState : state;

        private FishAgent Agent => agent != null ? agent : agent = GetComponent<FishAgent>();

        private bool TryGetSchool(out FishSchool school, out int index)
        {
            var fishAgent = Agent;
            school = fishAgent != null ? fishAgent.School : null;
            index = fishAgent != null ? fishAgent.Index : -1;
            return school != null && index >= 0;
        }

        private void Awake() => Initialize();

        private void OnDisable()
        {
            // 死亡只停用 Motor，仍顯示原外觀與健康 0；整個魚物件停用／刪除時才交還材質。
            if (!gameObject.activeInHierarchy) ReleaseRenderingMaterial();
        }
        private void OnDestroy() => ReleaseRenderingMaterial();

        /// <summary>交還原材質；停用、刪除及 assembly reload 都走相同的釋放路徑。</summary>
        internal void ReleaseRenderingMaterial()
        {
            if (renderingMaterial == null) return;
            if (cachedRenderer != null && cachedRenderer.sharedMaterial == renderingMaterial.Material)
                cachedRenderer.sharedMaterial = renderingMaterial.Source;
            FishRenderMaterialCache.Release(renderingMaterial, this);
            renderingMaterial = null;
        }

        private void RefreshRenderingMaterial()
        {
            var appearance = profile != null ? profile.Appearance : null;
            if (renderingMaterial != null && (renderingMaterial.Appearance != appearance ||
                cachedRenderer.sharedMaterial != renderingMaterial.Material)) ReleaseRenderingMaterial();
            if (renderingMaterial == null)
            {
                var source = cachedRenderer.sharedMaterial;
                usesFishKitMotion = source != null && source.HasProperty("_FishKitDeform") && source.GetFloat("_FishKitDeform") > 0.5f;
                if (source != null && appearance != null && source.shader != null && source.shader.name == "Aquarium/Fish Swim")
                    renderingMaterial = FishRenderMaterialCache.Acquire(source, appearance, this);
            }
            else FishRenderMaterialCache.Refresh(renderingMaterial);
            if (renderingMaterial != null && cachedRenderer.sharedMaterial != renderingMaterial.Material)
                cachedRenderer.sharedMaterial = renderingMaterial.Material;
        }

        /// <summary>
        /// 建立執行期狀態。
        ///
        /// 刻意抽出成可重複呼叫的方法，而不是只寫在 Awake 裡：
        /// Play 模式中重新編譯程式會觸發 domain reload，未加 [SerializeField] 的私有欄位
        /// （propertyBlock、cachedRenderer、state…）全部會被重置為預設值，
        /// 而 Awake 不會為既有元件再執行一次。
        /// 不處理的話 PushToShader 會把 null 傳進 Renderer.GetPropertyBlock，每幀丟出例外。
        /// </summary>
        private void Initialize()
        {
            ReleaseRenderingMaterial();
            cachedRenderer = GetComponent<Renderer>();
            if (Application.isPlaying && profile != null && profile.MeshLod != null && GetComponent<FishMeshLod>() == null)
                gameObject.AddComponent<FishMeshLod>();
            agent = GetComponent<FishAgent>();
            propertyBlock = new MaterialPropertyBlock();
            var motionMaterial = cachedRenderer != null ? cachedRenderer.sharedMaterial : null;
            usesFishKitMotion = motionMaterial != null && motionMaterial.HasProperty("_FishKitDeform") && motionMaterial.GetFloat("_FishKitDeform") > 0.5f;

            if (Mathf.Approximately(seed, 0f))
            {
                seed = Random.Range(0f, 1000f);
            }

            previousVisualForward = transform.forward;
            lastFinFrame = -1;
            state = new FishMotorState
            {
                // 每條魚的起始相位不同，否則整群會同步擺尾
                Phase = Random.Range(0f, TwoPi),
                Speed = profile != null ? profile.CruiseSpeed * Individual.Size * Individual.Speed : 0f,
                CoastIntervalSample = Random.value,
                StageElapsed = profile != null ? Random.value * profile.BurstIntervalMin : 0f,
                Random = new Unity.Mathematics.Random((uint)Random.Range(1, int.MaxValue)),
            };
            initialHeading = transform.rotation;
            // 網格有 UV2（魚鰭標記，AQ-91）時讓 shader 讀取；沒有的網格保持全身都是身體。
            var mesh = GetComponent<MeshFilter>() != null ? GetComponent<MeshFilter>().sharedMesh : null;
            cachedRenderer.GetPropertyBlock(propertyBlock);
            // 舊版在 MPB 寫入外觀；熱重載後清掉這份舊合約，再由下方重建逐魚參數。
            if (propertyBlock.HasProperty(Shader.PropertyToID("_BaseColor")) || propertyBlock.HasProperty(Shader.PropertyToID("_BaseMap")))
                propertyBlock.Clear();
            propertyBlock.SetFloat(FishMaskModeId, mesh != null && mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1) ? 1f : 0f);
            WriteIndividual(propertyBlock, mesh);
            cachedRenderer.SetPropertyBlock(propertyBlock);
            if (!externallySteered)
            {
                desiredForward = transform.forward;
            }
            if (profile != null)
            {
                PushToShader(state.Phase, profile.WaveAmplitude, state.TurnBend, tailBend: state.TailTurnBend);
            }
        }

        /// <summary>寫入個體差異（AQ-146）：體色、花紋、魚鰭、體長與斑點，以及網格的身體後端。</summary>
        private void WriteIndividual(MaterialPropertyBlock block, Mesh mesh)
        {
            var values = Individual;
            block.SetVector(IndividualId, values.ShaderColor);
            var shape = values.ShaderShape;
            // 沿用其他物種的網格時，物種的網格倍率乘在個體的體長倍率上（AQ-144）。
            if (profile != null) shape.z *= profile.MeshScale;
            block.SetVector(Individual2Id, shape);
            block.SetFloat(FinRootZId, FinRootZ(mesh));
            // 游泳風格（AQ-149）：前段不擺動的比例。
            block.SetFloat(RigidFrontId, profile != null ? profile.RigidFront : 0f);
        }

        /// <summary>重新寫入個體差異（換種子或物種之後呼叫）。</summary>
        public void RefreshIndividual()
        {
            EnsureInitialized();
            cachedRenderer.GetPropertyBlock(propertyBlock);
            WriteIndividual(propertyBlock, GetComponent<MeshFilter>() != null ? GetComponent<MeshFilter>().sharedMesh : null);
            cachedRenderer.SetPropertyBlock(propertyBlock);
        }

        /// <summary>
        /// 網格的身體後端：魚鰭遮罩（UV2.x）小於 0.5 的頂點中最小的 z；之後的尾鰭沿長軸延伸。
        /// 沒有魚鰭遮罩或網格不可讀時回傳 -100（尾鰭只沿高度延伸）。
        /// </summary>
        public static float FinRootZ(Mesh mesh)
        {
            if (mesh == null) return -100f;
            if (finRootCache.TryGetValue(mesh, out var cached)) return cached;
            var root = -100f;
            if (mesh.isReadable && mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1))
            {
                var vertices = mesh.vertices;
                var masks = new System.Collections.Generic.List<Vector2>();
                mesh.GetUVs(1, masks);
                var min = float.MaxValue;
                for (var i = 0; i < vertices.Length && i < masks.Count; i++)
                    if (masks[i].x < 0.5f) min = Mathf.Min(min, vertices[i].z);
                if (min < float.MaxValue) root = min;
            }
            finRootCache[mesh] = root;
            return root;
        }

        /// <summary>domain reload 後非序列化欄位會失效且 Awake 不會再執行，以此為哨兵重建狀態。</summary>
        private void EnsureInitialized()
        {
            if (propertyBlock == null) Initialize();
        }

        /// <summary>交出運動狀態給 FishSchool 接手。</summary>
        internal FishMotorState ExportState()
        {
            EnsureInitialized();
            return state;
        }

        /// <summary>從 FishSchool 取回運動狀態，回到單魚模式時游動不中斷。</summary>
        internal void ImportState(in FishMotorState schoolState)
        {
            EnsureInitialized();
            state = schoolState;
        }

        private void Update()
        {
            // 已註冊到 FishSchool 的魚改由 School 的 Job 驅動。
            if (TryGetSchool(out _, out _))
            {
                return;
            }
            Simulate(Time.deltaTime);
        }

        // 保持模擬步驟獨立，Editor 驗證可用固定步長重現加速與轉向。
        // 參數每步重烘：單魚模式只有一條魚，Inspector 的調整因此立即生效。
        private void Simulate(float deltaTime)
        {
            if (profile == null)
            {
                return;
            }
            EnsureInitialized();
            if (deltaTime <= 0f)
            {
                return;
            }

            var values = Individual;
            var motorParams = new FishMotorParams(profile, values.Size, values.Speed);
            FishMotion.TickSpeed(ref state, motorParams, 0f, deltaTime);

            if (wanderWhenUnsteered && !externallySteered)
            {
                desiredForward = WanderDirection();
            }
            Unity.Mathematics.quaternion rotation = transform.rotation;
            FishMotion.TickHeading(ref state, ref rotation, desiredForward, motorParams, 0f, deltaTime);
            transform.rotation = rotation;
            transform.position += transform.forward * (state.Speed * deltaTime);
            FishMotion.TickPhase(ref state, motorParams, deltaTime);
            TickCurrent(deltaTime);

            PushToShader(state.Phase, motorParams.WaveAmplitude, state.TurnBend, tailBend: state.TailTurnBend);
        }

        /// <summary>
        /// 單魚模式：以本步的 dt 推進水流姿態與額外擺尾相位（主執行緒取樣）。
        /// 群游改由 FishSchool 的 FishCurrentJob 以同一公式推進（AQ-40）。只讀 Transform，不影響導航。
        /// </summary>
        internal void TickCurrent(float deltaTime)
        {
            var velocity = Water.WaterFlowField.GetVelocity(transform.position);
            FishCurrentResponse.Tick(ref current, transform.InverseTransformDirection(velocity), FlowParams, deltaTime);
        }

        /// <summary>
        /// 用 MaterialPropertyBlock 寫入逐實例參數。
        /// 直接改 sharedMaterial 會讓所有魚同步；改 material 則會產生材質實例，
        /// 階段 2 有大量的魚時兩者都不可行。
        /// 先 Get 再 Set，保留其他系統寫在同一個 Renderer 上的逐魚參數。
        /// </summary>
        /// <param name="health">健康（AQ-113）：越低體色越淡、虹彩越弱；單魚模式為 1。</param>
        internal void PushToShader(float phase, float amplitude, float turnBend, float health = 1f, float tailBend = 0f)
        {
            EnsureInitialized();
            cachedRenderer.GetPropertyBlock(propertyBlock);
            RefreshRenderingMaterial();
            var animationProfile = profile != null ? profile.Animation : null;
            if (usesFishKitMotion && animationProfile != null)
            {
                var dt = Application.isPlaying && lastFinFrame != Time.frameCount ? Mathf.Max(0f, Time.deltaTime) : 0f;
                var yawRate = FishAnimation.YawRate(previousVisualForward, transform.forward, dt);
                float startle = TryGetSchool(out var visualSchool, out var visualIndex) ? visualSchool.GetStartleLevel(visualIndex) : 0f;
                bool bursting = IsBursting;
                var input = new FishAnimationInput
                {
                    Speed = Speed, BodyLength = BodyLength,
                    CruiseSpeed = profile.CruiseSpeed * Individual.Size,
                    BurstSpeed = profile.BurstSpeed * Individual.Size,
                    TurnRateDegrees = yawRate, Bursting = bursting, Coasting = !bursting,
                    Startle = startle, Health = health, FlowEffort = current.Pose.x,
                };
                animationPose = FishAnimation.Tick(ref animationState, input, animationProfile, dt, seed);
                if (dt > 0f) { previousVisualForward = transform.forward; lastFinFrame = Time.frameCount; }
                propertyBlock.SetVector(FishKitMotionId, animationPose.Motion);
                propertyBlock.SetVector(FishKitFinPoseId, animationPose.FinPose);
                propertyBlock.SetVector(FishKitStyleId, animationPose.Style);
                propertyBlock.SetFloat(FishKitSteeringId, Mathf.Clamp(animationProfile.finSteering, 0f, 1f));
                propertyBlock.SetVector(FishKitEnvelopeId, animationProfile.ShaderEnvelope);
                propertyBlock.SetFloat(WaveLengthId, Mathf.Max(0.1f, animationProfile.wavelength));
                phase = animationPose.Phase;
                amplitude *= animationPose.Amplitude;
            }
            var pose = current.Pose;
            propertyBlock.SetFloat(PhaseId, Mathf.Repeat(phase + current.Phase, TwoPi));
            propertyBlock.SetFloat(AmplitudeId, amplitude * (1f + pose.x * currentAmplitudeGain));
            propertyBlock.SetFloat(TurnBendId, turnBend + pose.z * amplitude * currentBendGain);
            propertyBlock.SetVector(CurrentPoseId, new Vector4(pose.y, pose.z, tailBend - turnBend, 0f));
            propertyBlock.SetFloat(HealthId, health);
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

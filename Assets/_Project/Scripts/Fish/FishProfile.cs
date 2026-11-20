using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 一種魚的完整物種參數：體型、游動節奏、泳層偏好、群游傾向與受驚反應。
    /// 以 ScriptableObject 存放，方便在 Inspector 調整並在多條魚之間共用。
    ///
    /// 半徑類參數一律以「體長倍數」表示、泳層以「相對水深」表示，
    /// 換缸尺寸或換魚體大小時物種資產都不必重調。
    /// </summary>
    /// <summary>
    /// 個體差異的標準差（AQ-146）。比例類為相對於物種平均的比例（0.06 = ±6% 為一個標準差），
    /// 色相為度、花紋位移為身體高度單位（1 = 體長 15%）。所有特徵在 ±clampSigmas 個標準差截斷，避免極端值。
    /// </summary>
    [System.Serializable]
    public struct FishVariation
    {
        [Tooltip("體長的標準差（比例）；同時影響游速、擺尾步幅與避障留白")]
        [Range(0f, 0.3f)] public float size;
        [Tooltip("巡航與衝刺速度的標準差（比例），在體長之外再加上的個性差異")]
        [Range(0f, 0.3f)] public float speed;
        [Tooltip("色相的標準差（度）")]
        [Range(0f, 45f)] public float hue;
        [Tooltip("飽和度的標準差（比例）")]
        [Range(0f, 0.5f)] public float saturation;
        [Tooltip("明度的標準差（比例）")]
        [Range(0f, 0.5f)] public float value;
        [Tooltip("花紋色帶中心高度的標準差（身體高度單位，1 = 體長 15%）")]
        [Range(0f, 0.3f)] public float patternShift;
        [Tooltip("花紋色帶寬度的標準差（比例）")]
        [Range(0f, 0.5f)] public float patternWidth;
        [Tooltip("魚鰭長度的標準差（比例）：鰭根不動，鰭尖往外延伸或縮短")]
        [Range(0f, 0.5f)] public float fin;
        [Tooltip("截斷在幾個標準差內")]
        [Range(1f, 4f)] public float clampSigmas;
        [Tooltip("斑點排列是否每條魚都不同")]
        public bool individualSpots;

        public static FishVariation Default => new FishVariation
        {
            size = 0.06f, speed = 0.05f, hue = 3f, saturation = 0.06f, value = 0.06f,
            patternShift = 0.03f, patternWidth = 0.08f, fin = 0.08f, clampSigmas = 2.5f, individualSpots = true,
        };

        /// <summary>沒有差異（驗證與舊資料用）。</summary>
        public static FishVariation None => new FishVariation { clampSigmas = 2.5f };
    }

    /// <summary>魚主要活動的泳層（AQ-134）。</summary>
    public enum FishZone
    {
        Top,
        Middle,
        Bottom,
    }

    /// <summary>性格標籤（AQ-134），用來判斷相容性。</summary>
    [System.Flags]
    public enum FishTemperament
    {
        None = 0,
        /// <summary>溫和。</summary>
        Peaceful = 1,
        /// <summary>會咬其他魚的長鰭。</summary>
        FinNipper = 2,
        /// <summary>有長鰭，容易被咬。</summary>
        LongFinned = 4,
        /// <summary>膽小，魚多時容易緊張。</summary>
        Shy = 8,
    }

    [CreateAssetMenu(fileName = "FishProfile", menuName = "Aquarium/Fish Profile")]
    public sealed class FishProfile : ScriptableObject
    {
        [Header("體型")]
        [Tooltip("體長（公尺），用於 stride 換算擺尾頻率")]
        [SerializeField] private float bodyLength = 0.05f;

        [Tooltip("每擺一次尾前進的體長數。真實小型魚多落在 0.5～0.8")]
        [SerializeField] private float strideLength = 0.7f;

        [Tooltip("網格的繪製倍率（AQ-144）：沿用其他物種網格時把網格縮放成這個物種的大小，例如綠蓮燈以 0.8 倍沿用 3.5 cm 的燈科魚網格；只影響繪製，導航與游泳依體長")]
        [Range(0.2f, 5f)] [SerializeField] private float meshScale = 1f;

        [Header("速度（公尺／秒）")]
        [Tooltip("滑行低於此速度便提前衝刺；設為 0 可讓魚持續減速直到下次衝刺")]
        [SerializeField] private float minSpeed = 0.02f;

        [Tooltip("啟動時的巡航速度，約 1 體長／秒；之後由衝刺與阻力決定速度")]
        [SerializeField] private float cruiseSpeed = 0.05f;

        [Tooltip("衝刺速度")]
        [SerializeField] private float burstSpeed = 0.16f;

        [Tooltip("衝刺時的加速度")]
        [SerializeField] private float burstAcceleration = 0.6f;

        [Header("衝刺後滑行的節奏（秒）")]
        [SerializeField] private float burstDuration = 0.35f;
        [SerializeField] private float burstIntervalMin = 0.8f;
        [SerializeField] private float burstIntervalMax = 2.5f;

        [Tooltip("滑行速度依 exp(-係數 × 秒數) 衰減")]
        [SerializeField] private float dragCoefficient = 1.2f;

        [Header("轉向")]
        [Tooltip("最大角速度（度／秒）")]
        [SerializeField] private float maxTurnRate = 90f;

        [Tooltip("轉向加速到最大角速度所需的秒數。0 直接採用本步的角速度。")]
        [Range(0f, 0.5f)] [SerializeField] private float turnRampSeconds;

        [Tooltip("角速度換算成 _TurnBend 的倍率")]
        [SerializeField] private float turnBendGain = 0.00004f;

        [Tooltip("_TurnBend 的上限，避免急轉時身體折斷")]
        [SerializeField] private float maxTurnBend = 0.004f;

        [Tooltip("_TurnBend 的阻尼強度。直接吃角速度會讓身體顫動，必須平滑")]
        [SerializeField] private float turnBendDamping = 6f;

        [Header("擺動")]
        [Tooltip("傳給 shader 的擺動振幅（公尺）")]
        [SerializeField] private float waveAmplitude = 0.005f;

        [Header("泳層偏好")]
        [Tooltip("偏好泳層的下緣。0 = 缸底、1 = 水面，用相對水深表示，換缸尺寸不必重調")]
        [Range(0f, 1f)] [SerializeField] private float preferredDepthMin = 0.15f;

        [Tooltip("偏好泳層的上緣")]
        [Range(0f, 1f)] [SerializeField] private float preferredDepthMax = 0.85f;

        [Tooltip("游出偏好泳層時拉回的權重。0 = 不在意水深，整缸自由游")]
        [Min(0f)] [SerializeField] private float depthWeight = 1f;

        [Header("群游")]
        [Tooltip("感知半徑，以體長倍數表示。此範圍內的同種魚才納入對齊與聚集")]
        [Min(0f)] [SerializeField] private float neighborRadiusBodyLengths = 6f;

        [Tooltip("分離半徑，以體長倍數表示。必須小於感知半徑，否則群體無法靠近")]
        [Min(0f)] [SerializeField] private float separationRadiusBodyLengths = 1.8f;

        [Tooltip("分離：推開過近的鄰居")]
        [Min(0f)] [SerializeField] private float separationWeight = 1.5f;

        [Tooltip("對齊：跟隨鄰居的平均航向，群游的整齊感主要來自這裡")]
        [Min(0f)] [SerializeField] private float alignmentWeight = 1f;

        [Tooltip("聚集：朝鄰居質心。權重高於對齊會讓魚群塌成一球")]
        [Min(0f)] [SerializeField] private float cohesionWeight = 0.6f;

        [Tooltip("群游緊密度總控。0 = 獨居不成群，1 = 緊密成群")]
        [Range(0f, 1f)] [SerializeField] private float schoolingTightness = 0.6f;

        [Tooltip("單條魚納入計算的鄰居數上限。同時是效能保險與行為保險：" +
                 "不設限時密集區的平均值會被遠處的魚稀釋")]
        [Range(1, 32)] [SerializeField] private int maxNeighbors = 8;

        [Header("受驚")]
        [Tooltip("受驚時的速度倍率，作用在衝刺速度上")]
        [Min(1f)] [SerializeField] private float fleeSpeedMultiplier = 2f;

        [Tooltip("受驚程度衰減到約 37% 所需的秒數")]
        [Min(0.05f)] [SerializeField] private float startleDuration = 2.5f;

        [Tooltip("受驚時額外增加的緊密度。真實的魚受驚會縮成更緊的一團")]
        [Range(0f, 1f)] [SerializeField] private float startleTightnessBoost = 0.35f;

        [Header("底棲行為（AQ-98）")]
        [Tooltip("鼠魚等底棲魚：貼底滑行、停下翻土覓食、吸附缸壁、偶爾上浮換氣。燈科魚、孔雀魚關閉")]
        [SerializeField] private bool bottomBehavior;
        [Tooltip("每段貼底滑行的秒數範圍，結束時依下面的機率決定下一個行為")]
        [SerializeField] private Vector2 glideSeconds = new Vector2(5f, 12f);
        [Tooltip("滑行時的速度上限，以衝刺速度的比例表示")]
        [Range(0.1f, 1f)] [SerializeField] private float glideSpeedFactor = 0.45f;
        [Tooltip("滑行結束後停下翻土的機率")]
        [Range(0f, 1f)] [SerializeField] private float forageChance = 0.55f;
        [Tooltip("滑行結束後游去吸附缸壁的機率")]
        [Range(0f, 1f)] [SerializeField] private float clingChance = 0.12f;
        [Tooltip("滑行結束後上浮換氣的機率（數分鐘一次）")]
        [Range(0f, 1f)] [SerializeField] private float breatheChance = 0.02f;
        [Tooltip("翻土的秒數範圍")]
        [SerializeField] private Vector2 forageSeconds = new Vector2(2.5f, 6f);
        [Tooltip("翻土時頭朝下的俯仰角（度）")]
        [Range(15f, 50f)] [SerializeField] private float foragePitch = 35f;
        [Tooltip("吸附缸壁的秒數範圍")]
        [SerializeField] private Vector2 clingSeconds = new Vector2(4f, 12f);
        [Tooltip("吸附缸壁時頭朝上的俯仰角（度），腹部貼著玻璃")]
        [Range(30f, 75f)] [SerializeField] private float clingPitch = 60f;

        [Header("游泳風格（AQ-149）")]
        [Tooltip("身體的半高（體長倍數，含背鰭與臀鰭的主要輪廓）；導航上下的留白依此計算。0 = 沿用導航的預設值（細長魚約 0.32）。神仙魚這類高身的魚約 0.6～0.7")]
        [Min(0f)] [SerializeField] private float bodyHalfHeight;
        [Tooltip("魚中心到頭或尾鰭末端的距離（體長倍數）；水平留白與俯仰時頭尾的上下位移依此計算。0 = 沿用預設 0.9")]
        [Min(0f)] [SerializeField] private float tailReach;
        [Tooltip("最大俯仰角（度）；0 = 沿用導航的預設值。高身的魚保持水平，例如神仙魚 10°")]
        [Range(0f, 60f)] [SerializeField] private float maxPitch;
        [Tooltip("從頭部算起不參與擺動的比例（0～0.9）：細長魚 0 讓整條身體波動；圓盤形的魚身體幾乎不彎，只有尾柄與尾鰭擺動")]
        [Range(0f, 0.9f)] [SerializeField] private float rigidFront;

        [Header("照片重建的辨識資料（AQ-154）")]
        [SerializeField] private Aquarium.Recognition.RecognitionInfo recognition;

        [Header("個體差異（AQ-146，常態分布）")]
        [Tooltip("同一物種每條魚的差異：每個特徵依標準差抽常態分布，由魚的種子決定（同一條魚每次都一樣）。" +
                 "預設沒有差異（測試用的 Profile 行為不變），物種的數值由 Build Fish Species 設定")]
        [SerializeField] private FishVariation variation = FishVariation.None;

        [Header("飼養建議（AQ-134）")]
        [Tooltip("建議的最小群體數；少於這個數量時購買前提醒")]
        [Min(1)] [SerializeField] private int minGroupSize = 1;
        [Tooltip("主要活動的泳層")]
        [SerializeField] private FishZone activityZone = FishZone.Middle;
        [Tooltip("建議的最小水量（公升）")]
        [Min(0f)] [SerializeField] private float minTankLiters = 20f;
        [Tooltip("個體負載倍率：體型以外的排泄量差異（1 = 依體長計算）")]
        [Min(0.1f)] [SerializeField] private float loadFactor = 1f;
        [Tooltip("性格標籤，用來判斷相容性")]
        [SerializeField] private FishTemperament temperament = FishTemperament.Peaceful;

        [Header("無導航時的佔位漂移")]
        [Tooltip("AQ-10 接上導航後應關閉。僅用於讓 FishMotor 可單獨測試")]
        [SerializeField] private float wanderYawRange = 70f;
        [SerializeField] private float wanderPitchRange = 12f;
        [SerializeField] private float wanderFrequency = 0.15f;

        public float BodyLength => Mathf.Max(bodyLength, 0.001f);
        public float StrideLength => Mathf.Max(strideLength, 0.01f);
        public float MeshScale => Mathf.Clamp(meshScale, 0.2f, 5f);

        public float MinSpeed => Mathf.Clamp(minSpeed, 0f, CruiseSpeed);
        public float CruiseSpeed => Mathf.Clamp(cruiseSpeed, 0f, BurstSpeed);
        public float BurstSpeed => Mathf.Max(0f, burstSpeed);
        public float BurstAcceleration => Mathf.Max(0f, burstAcceleration);

        public float BurstDuration => Mathf.Max(0.01f, burstDuration);
        public float BurstIntervalMin => Mathf.Max(0.01f, burstIntervalMin);
        public float BurstIntervalMax => Mathf.Max(BurstIntervalMin, burstIntervalMax);
        public float DragCoefficient => Mathf.Max(0f, dragCoefficient);

        public float MaxTurnRate => Mathf.Max(0f, maxTurnRate);
        public float TurnRampSeconds => Mathf.Clamp(turnRampSeconds, 0f, 0.5f);
        public float TurnBendGain => Mathf.Max(0f, turnBendGain);
        public float MaxTurnBend => Mathf.Max(0f, maxTurnBend);
        public float TurnBendDamping => Mathf.Max(0f, turnBendDamping);

        public float WaveAmplitude => Mathf.Max(0f, waveAmplitude);

        // 兩端互相夾制，Inspector 中把下緣拖過上緣也不會得到反向的區間。
        public float PreferredDepthMin => Mathf.Clamp01(Mathf.Min(preferredDepthMin, preferredDepthMax));
        public float PreferredDepthMax => Mathf.Clamp01(Mathf.Max(preferredDepthMin, preferredDepthMax));
        public float DepthWeight => Mathf.Max(0f, depthWeight);

        public float NeighborRadiusBodyLengths => Mathf.Max(0f, neighborRadiusBodyLengths);
        public float SeparationRadiusBodyLengths =>
            Mathf.Clamp(separationRadiusBodyLengths, 0f, NeighborRadiusBodyLengths);

        /// <summary>感知半徑（公尺）。</summary>
        public float NeighborRadius => NeighborRadiusBodyLengths * BodyLength;

        /// <summary>分離半徑（公尺）。</summary>
        public float SeparationRadius => SeparationRadiusBodyLengths * BodyLength;

        public float SeparationWeight => Mathf.Max(0f, separationWeight);
        public float AlignmentWeight => Mathf.Max(0f, alignmentWeight);
        public float CohesionWeight => Mathf.Max(0f, cohesionWeight);
        public float SchoolingTightness => Mathf.Clamp01(schoolingTightness);
        public int MaxNeighbors => Mathf.Clamp(maxNeighbors, 1, 32);

        public float FleeSpeedMultiplier => Mathf.Max(1f, fleeSpeedMultiplier);
        public float StartleDuration => Mathf.Max(0.05f, startleDuration);
        public float StartleTightnessBoost => Mathf.Clamp01(startleTightnessBoost);

        /// <summary>受驚時的速度上限（公尺／秒）。</summary>
        public float FleeSpeed => BurstSpeed * FleeSpeedMultiplier;

        /// <summary>受驚程度的指數衰減率（每秒）。</summary>
        public float StartleDecayRate => 1f / StartleDuration;

        public bool BottomBehavior => bottomBehavior;
        public int MinGroupSize => Mathf.Max(1, minGroupSize);
        public FishZone ActivityZone => activityZone;
        public float MinTankLiters => minTankLiters;
        public float LoadFactor => Mathf.Max(0.1f, loadFactor);
        public FishTemperament Temperament => temperament;
        public FishVariation Variation => variation;

        /// <summary>照片重建的辨識資料（AQ-154）：catalogId、類群、外觀描述。</summary>
        public Aquarium.Recognition.RecognitionInfo Recognition => recognition;

        /// <summary>身體半高（體長倍數，AQ-149）；沒有設定時用導航的預設值。</summary>
        public float BodyHalfHeightBodyLengths(float navigationDefault) => bodyHalfHeight > 0f ? bodyHalfHeight : navigationDefault;

        /// <summary>魚中心到頭或尾鰭末端的距離（體長倍數，AQ-149）；沒有設定時為 0.9。</summary>
        public float TailReachBodyLengths => tailReach > 0f ? tailReach : FishSteeringParams.TailReachBodyLengths;

        /// <summary>最大俯仰角（度，AQ-149）：物種設定與導航設定取較小者。</summary>
        public float MaxPitchDegrees(float navigationDefault) => maxPitch > 0f ? Mathf.Min(maxPitch, navigationDefault) : navigationDefault;

        /// <summary>從頭部算起不參與擺動的比例（AQ-149）。</summary>
        public float RigidFront => Mathf.Clamp(rigidFront, 0f, 0.9f);
        public Vector2 GlideSeconds => OrderedRange(glideSeconds, 0.5f);
        public float GlideSpeedFactor => Mathf.Clamp(glideSpeedFactor, 0.1f, 1f);
        public float ForageChance => Mathf.Clamp01(forageChance);
        public float ClingChance => Mathf.Clamp01(clingChance);
        public float BreatheChance => Mathf.Clamp01(breatheChance);
        public Vector2 ForageSeconds => OrderedRange(forageSeconds, 0.5f);
        public float ForagePitch => Mathf.Clamp(foragePitch, 15f, 50f);
        public Vector2 ClingSeconds => OrderedRange(clingSeconds, 0.5f);
        public float ClingPitch => Mathf.Clamp(clingPitch, 30f, 75f);

        private static Vector2 OrderedRange(Vector2 range, float minimum)
        {
            var low = Mathf.Max(minimum, Mathf.Min(range.x, range.y));
            return new Vector2(low, Mathf.Max(low, Mathf.Max(range.x, range.y)));
        }

        public float WanderYawRange => Mathf.Clamp(wanderYawRange, 0f, 180f);
        public float WanderPitchRange => Mathf.Clamp(wanderPitchRange, 0f, 80f);
        public float WanderFrequency => Mathf.Max(0f, wanderFrequency);

        [Header("視覺動作")]
        [Tooltip("具備魚鰭 rig 資料的魚可指定共用動畫設定；未指定時沿用既有擺尾")]
        [SerializeField] private FishAnimationProfile animation;
        public FishAnimationProfile Animation => animation;

        [Header("外觀（AQ-89）")]
        [Tooltip("這種魚的外觀參數；未指定時沿用材質上的設定")]
        [SerializeField] private FishAppearance appearance;
        [Tooltip("這種魚的網格（AQ-97）；未指定時場景產生器使用共用的 Fish_Basic")]
        [SerializeField] private Mesh mesh;
        [Tooltip("這種魚的材質（FishSwim）；與網格一起指定")]
        [SerializeField] private Material material;

        public FishAppearance Appearance => appearance;
        [SerializeField] private FishLodProfile meshLod;
        public FishLodProfile MeshLod => meshLod;
        public Mesh Mesh => mesh;
        public Material Material => material;

        /// <summary>
        /// 每次 Inspector 修改（OnValidate）遞增。FishSchool 據此判斷是否要重烘 Job 用的參數，
        /// 不必每幀讀 managed 的 Profile（AQ-26）。直接改欄位而不經 OnValidate 的程式碼不會被偵測到。
        /// </summary>
        internal int Version => version;

        [System.NonSerialized] private int version;

        /// <summary>執行期自訂魚（Fish Studio 模型包）的設定，在 Instantiate 的範本副本上呼叫；不會寫回資產。</summary>
        internal void ConfigureCustom(float length, Mesh customMesh, Material customMaterial, FishAppearance customAppearance,
            FishAnimationProfile customAnimation, int groupSize, FishZone zone, float tankLiters, FishTemperament customTemperament)
        {
            var scale = Mathf.Max(length, 0.001f) / BodyLength;
            bodyLength = Mathf.Max(length, 0.001f);
            // 速度與擺幅依體長等比例縮放，維持範本的「體長／秒」游泳風格。
            minSpeed *= scale; cruiseSpeed *= scale; burstSpeed *= scale; burstAcceleration *= scale;
            waveAmplitude *= scale; maxTurnBend *= scale; turnBendGain *= scale;
            mesh = customMesh; material = customMaterial; appearance = customAppearance; meshScale = 1f; meshLod = null;
            if (customAnimation != null) animation = customAnimation;
            minGroupSize = Mathf.Max(1, groupSize); activityZone = zone; minTankLiters = Mathf.Max(0f, tankLiters);
            temperament = customTemperament; recognition = default;
            version++;
        }

        private void OnValidate()
        {
            version++;
            bodyLength = BodyLength;
            strideLength = StrideLength;
            burstSpeed = BurstSpeed;
            cruiseSpeed = CruiseSpeed;
            minSpeed = MinSpeed;
            burstAcceleration = BurstAcceleration;
            burstDuration = BurstDuration;
            burstIntervalMin = BurstIntervalMin;
            burstIntervalMax = BurstIntervalMax;
            dragCoefficient = DragCoefficient;
            maxTurnRate = MaxTurnRate;
            turnBendGain = TurnBendGain;
            maxTurnBend = MaxTurnBend;
            turnBendDamping = TurnBendDamping;
            waveAmplitude = WaveAmplitude;

            // 先取出兩端再一起寫回，否則先寫下緣會影響上緣的取值。
            var depthMin = PreferredDepthMin;
            var depthMax = PreferredDepthMax;
            preferredDepthMin = depthMin;
            preferredDepthMax = depthMax;
            depthWeight = DepthWeight;

            neighborRadiusBodyLengths = NeighborRadiusBodyLengths;
            separationRadiusBodyLengths = SeparationRadiusBodyLengths;
            separationWeight = SeparationWeight;
            alignmentWeight = AlignmentWeight;
            cohesionWeight = CohesionWeight;
            schoolingTightness = SchoolingTightness;
            maxNeighbors = MaxNeighbors;

            fleeSpeedMultiplier = FleeSpeedMultiplier;
            startleDuration = StartleDuration;
            startleTightnessBoost = StartleTightnessBoost;

            glideSeconds = GlideSeconds;
            glideSpeedFactor = GlideSpeedFactor;
            forageChance = ForageChance;
            clingChance = ClingChance;
            breatheChance = BreatheChance;
            forageSeconds = ForageSeconds;
            foragePitch = ForagePitch;
            clingSeconds = ClingSeconds;
            clingPitch = ClingPitch;

            wanderYawRange = WanderYawRange;
            wanderPitchRange = WanderPitchRange;
            wanderFrequency = WanderFrequency;
        }

        /// <summary>擺一次尾前進的距離（公尺）。</summary>
        public float StrideDistance => Mathf.Max(StrideLength * BodyLength, 1e-4f);
    }
}

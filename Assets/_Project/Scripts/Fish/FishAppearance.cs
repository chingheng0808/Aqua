using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 一種魚的外觀參數（AQ-89），由 <see cref="FishProfile"/> 引用。FishMotor 以共用衍生材質承載外觀與貼圖，
    /// 原材質資產不變；Inspector 修改（OnValidate）會遞增版本號，Play 中即時生效。
    ///
    /// 鱗片、虹彩（AQ-90）與魚鰭、眼睛（AQ-91）的效果在 FishSwim shader。魚鰭需要網格的 UV2.x 標記
    /// （程序化魚由 Generate Fish Mesh 寫入、外部模型由匯入工具推估）；眼睛是程序化畫在頭部兩側。
    /// 長度單位：鱗片尺寸以體長的比例表示；膜厚以奈米表示。
    /// </summary>
    [CreateAssetMenu(fileName = "FishAppearance", menuName = "Aquarium/Fish Appearance")]
    public sealed class FishAppearance : ScriptableObject
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        private static readonly int ScaleParamsId = Shader.PropertyToID("_ScaleParams");
        private static readonly int IridescenceParamsId = Shader.PropertyToID("_IridescenceParams");
        private static readonly int IridescenceBandId = Shader.PropertyToID("_IridescenceBand");
        private static readonly int IridescenceMaskId = Shader.PropertyToID("_IridescenceMask");
        private static readonly int FinColorId = Shader.PropertyToID("_FinTransmission");
        private static readonly int FinParamsId = Shader.PropertyToID("_FinParams");
        private static readonly int EyeParamsId = Shader.PropertyToID("_EyeParams");
        private static readonly int EyePositionId = Shader.PropertyToID("_EyePosition");
        private static readonly int IrisColorId = Shader.PropertyToID("_IrisColor");
        private static readonly int[] PatternColorIds =
        {
            Shader.PropertyToID("_PatternColor0"), Shader.PropertyToID("_PatternColor1"), Shader.PropertyToID("_PatternColor2"),
        };
        private static readonly int[] PatternBandIds =
        {
            Shader.PropertyToID("_PatternBand0"), Shader.PropertyToID("_PatternBand1"), Shader.PropertyToID("_PatternBand2"),
        };
        private static readonly int PatternSoftnessId = Shader.PropertyToID("_PatternSoftness");
        private static readonly int SpotColorId = Shader.PropertyToID("_SpotColor");
        private static readonly int SpotParamsId = Shader.PropertyToID("_SpotParams");
        private static readonly int SpotRegionId = Shader.PropertyToID("_SpotRegion");

        /// <summary>shader 支援的花紋色帶數（AQ-95）。</summary>
        public const int MaxPatternBands = 3;

        /// <summary>一條非虹彩的花紋色帶（AQ-95），座標與虹彩帶相同。</summary>
        [System.Serializable]
        public struct PatternBand
        {
            [Tooltip("色帶顏色")]
            public Color color;
            [Tooltip("覆蓋底色的強度；0 = 不畫")]
            [Range(0f, 1f)] public float strength;
            [Tooltip("x = 帶中心高度（-1 腹 ～ 1 背）, y = 帶寬, z = 頭端（0 尾 ～ 1 頭）, w = 尾端")]
            public Vector4 band;
            [Tooltip("邊緣柔和的寬度（高度單位，沿身體方向自動換算）")]
            [Range(0.02f, 1f)] public float softness;
        }

        [Header("底色")]
        [Tooltip("乘在底色貼圖上的色調")]
        [SerializeField] private Color tint = new Color(0.72f, 0.76f, 0.8f, 1f);
        [Tooltip("底色／花紋貼圖；不指定時沿用材質上的貼圖")]
        [SerializeField] private Texture2D baseMap;
        [Range(0f, 1f)] [SerializeField] private float smoothness = 0.55f;
        [Range(0f, 1f)] [SerializeField] private float metallic = 0.1f;

        [Header("鱗片（AQ-90）")]
        [Tooltip("單片鱗片的長度，以體長的比例表示")]
        [Range(0.005f, 0.1f)] [SerializeField] private float scaleSize = 0.03f;
        [Tooltip("鱗片法線的強度；0 = 光滑")]
        [Range(0f, 1f)] [SerializeField] private float scaleNormalStrength = 0.35f;

        [Header("虹彩（AQ-90，簡化薄膜干涉）")]
        [Tooltip("虹彩的整體強度；0 = 關閉")]
        [Range(0f, 2f)] [SerializeField] private float iridescenceStrength = 0f;
        [Tooltip("虹彩層的膜厚範圍（nm），在範圍內隨位置變化")]
        [SerializeField] private Vector2 filmThickness = new Vector2(250f, 400f);
        [Tooltip("程序化帶狀遮罩：x = 帶中心的高度（-1 腹 ～ 1 背），y = 帶寬，z = 頭端起點（0 尾 ～ 1 頭），w = 尾端終點")]
        [SerializeField] private Vector4 iridescenceBand = new Vector4(0.15f, 0.25f, 0.9f, 0.2f);
        [Tooltip("虹彩分布遮罩貼圖（R）；指定時取代程序化帶狀遮罩")]
        [SerializeField] private Texture2D iridescenceMask;

        [Header("魚鰭（AQ-91）")]
        [Tooltip("背光時魚鰭透出的顏色")]
        [SerializeField] private Color finTransmission = new Color(1f, 0.85f, 0.7f, 1f);
        [Tooltip("魚鰭的不透明度；越低越透")]
        [Range(0f, 1f)] [SerializeField] private float finOpacity = 0.55f;
        [Tooltip("背光透射的強度")]
        [Range(0f, 4f)] [SerializeField] private float finTransmissionStrength = 1.2f;

        [Header("花紋（AQ-95，程序化：虹彩之前套用，魚鰭不套用）")]
        [Tooltip("非虹彩的色帶，最多 3 條，依序疊加（例如燈科魚後半身的紅色）")]
        [SerializeField] private PatternBand[] patterns = new PatternBand[0];
        [Tooltip("斑點顏色")]
        [SerializeField] private Color spotColor = new Color(0.08f, 0.09f, 0.07f, 1f);
        [Tooltip("斑點覆蓋底色的強度；0 = 不畫斑點")]
        [Range(0f, 1f)] [SerializeField] private float spotStrength;
        [Tooltip("斑點的格距，以體長的比例表示")]
        [Range(0.01f, 0.3f)] [SerializeField] private float spotSpacing = 0.08f;
        [Tooltip("每格出現斑點的比例")]
        [Range(0f, 1f)] [SerializeField] private float spotCoverage = 0.5f;
        [Tooltip("斑點半徑，以格距的比例表示")]
        [Range(0.05f, 0.6f)] [SerializeField] private float spotRadius = 0.3f;
        [Tooltip("斑點分布的區域：x = 中心高度, y = 帶寬, z = 頭端, w = 尾端")]
        [SerializeField] private Vector4 spotRegion = new Vector4(0f, 1.5f, 0.9f, 0.1f);
        [Tooltip("斑點排列的亂數種子")]
        [Min(0)] [SerializeField] private int spotSeed;

        [Header("眼睛（AQ-91，程序化：畫在頭部兩側）")]
        [Tooltip("眼睛中心：x = 沿身體位置（0 尾 ～ 1 頭），y = 高度（-1 腹 ～ 1 背，以體長 15% 為 1）")]
        [SerializeField] private Vector2 eyePosition = new Vector2(0.88f, 0.35f);
        [Tooltip("眼睛半徑，以體長的比例表示；0 = 不畫（模型本身有眼睛時）")]
        [Range(0f, 0.1f)] [SerializeField] private float eyeRadius = 0.04f;
        [Tooltip("虹膜顏色（瞳孔固定為深色）")]
        [SerializeField] private Color irisColor = new Color(0.75f, 0.78f, 0.8f, 1f);
        [Tooltip("眼睛表面的光滑度")]
        [Range(0f, 1f)] [SerializeField] private float eyeSmoothness = 0.95f;
        [Tooltip("濕潤高光（清漆層）的強度")]
        [Range(0f, 4f)] [SerializeField] private float eyeHighlight = 1.5f;

        [System.NonSerialized] private int version;

        public Color Tint => tint;
        public Texture2D BaseMap => baseMap;
        public float Smoothness => smoothness;
        public float Metallic => metallic;
        public float ScaleSize => scaleSize;
        public float ScaleNormalStrength => scaleNormalStrength;
        public float IridescenceStrength => iridescenceStrength;
        public Vector2 FilmThickness => filmThickness;
        public Vector4 IridescenceBand => iridescenceBand;
        public Color FinTransmission => finTransmission;
        public float FinOpacity => finOpacity;
        public float EyeHighlight => eyeHighlight;
        public Vector2 EyePosition => eyePosition;
        public float EyeRadius => eyeRadius;
        public int PatternCount => patterns != null ? patterns.Length : 0;
        public PatternBand GetPattern(int index) => patterns[index];
        public float SpotStrength => spotStrength;
        /// <summary>送進 shader 的斑點參數：(格距／體長, 出現比例, 半徑／格距, 種子)。</summary>
        public Vector4 SpotParams => new Vector4(spotSpacing, spotCoverage, spotRadius, spotSeed);
        public Vector4 SpotRegion => spotRegion;

        /// <summary>每次 Inspector 修改遞增；共用材質比對版本決定是否更新。</summary>
        public int Version => version;

        private void OnValidate()
        {
            filmThickness = new Vector2(Mathf.Max(0f, Mathf.Min(filmThickness.x, filmThickness.y)), Mathf.Max(filmThickness.x, filmThickness.y));
            if (patterns != null && patterns.Length > MaxPatternBands) System.Array.Resize(ref patterns, MaxPatternBands);
            version++;
        }

        /// <summary>執行期自訂魚的外觀：貼圖已含花紋與眼睛，關閉程序花紋、鱗片法線、虹彩與程序眼睛。</summary>
        internal static FishAppearance CreateCustom(Texture2D albedo, float finAlpha)
        {
            var look = CreateInstance<FishAppearance>();
            look.baseMap = albedo; look.tint = Color.white; look.smoothness = .46f; look.metallic = .08f;
            look.scaleNormalStrength = 0f; look.iridescenceStrength = 0f; look.eyeRadius = 0f; look.spotStrength = 0f;
            look.finOpacity = Mathf.Clamp01(finAlpha); look.finTransmissionStrength = .35f; look.finTransmission = Color.white;
            look.patterns = new PatternBand[0];
            return look;
        }

        /// <summary>把外觀參數寫進 MaterialPropertyBlock（貼圖未指定時不覆寫材質上的貼圖）。</summary>
        public void WriteTo(MaterialPropertyBlock block) => WriteTo(new PropertyWriter(block));

        /// <summary>正式魚群的共用外觀；只寫入快取建立的衍生材質，避免 MPB 中的貼圖與材質常數阻斷 instancing。</summary>
        internal void ApplyTo(Material material) => WriteTo(new PropertyWriter(material));

        private void WriteTo(PropertyWriter block)
        {
            block.SetColor(BaseColorId, tint);
            if (baseMap != null) block.SetTexture(BaseMapId, baseMap);
            block.SetFloat(SmoothnessId, smoothness);
            block.SetFloat(MetallicId, metallic);
            block.SetVector(ScaleParamsId, new Vector4(scaleSize, scaleNormalStrength, 0f, 0f));
            block.SetVector(IridescenceParamsId, new Vector4(iridescenceStrength, filmThickness.x, filmThickness.y, iridescenceMask != null ? 1f : 0f));
            block.SetVector(IridescenceBandId, iridescenceBand);
            if (iridescenceMask != null) block.SetTexture(IridescenceMaskId, iridescenceMask);
            block.SetColor(FinColorId, finTransmission);
            block.SetVector(FinParamsId, new Vector4(finOpacity, finTransmissionStrength, 0f, 0f));
            block.SetVector(EyeParamsId, new Vector4(eyeSmoothness, eyeHighlight, eyeRadius, 0f));
            block.SetVector(EyePositionId, new Vector4(eyePosition.x, eyePosition.y, 0f, 0f));
            block.SetColor(IrisColorId, irisColor);
            // 花紋（AQ-95）：顏色 a 放強度；沒有設定的色帶強度為 0。
            // 顏色是 sRGB 選的反照率，和 tint 一樣用 SetColor 轉成線性（alpha 不轉換）。
            var softness = Vector4.zero;
            for (var i = 0; i < MaxPatternBands; i++)
            {
                var hasBand = patterns != null && i < patterns.Length;
                var pattern = hasBand ? patterns[i] : default;
                var color = pattern.color;
                color.a = hasBand ? pattern.strength : 0f;
                block.SetColor(PatternColorIds[i], color);
                block.SetVector(PatternBandIds[i], hasBand ? pattern.band : new Vector4(0f, 0.5f, 1f, 0f));
                softness[i] = hasBand ? Mathf.Max(0.02f, pattern.softness) : 0.2f;
            }
            block.SetVector(PatternSoftnessId, softness);
            var spot = spotColor;
            spot.a = spotStrength;
            block.SetColor(SpotColorId, spot);
            block.SetVector(SpotParamsId, SpotParams);
            block.SetVector(SpotRegionId, spotRegion);
        }

        // 值型別轉接器讓預覽工具與共用材質使用同一份外觀公式，沒有委派或逐幀配置。
        private readonly struct PropertyWriter
        {
            private readonly MaterialPropertyBlock block;
            private readonly Material material;

            public PropertyWriter(MaterialPropertyBlock block) { this.block = block; material = null; }
            public PropertyWriter(Material material) { this.material = material; block = null; }
            public void SetFloat(int id, float value) { if (material != null) material.SetFloat(id, value); else block.SetFloat(id, value); }
            public void SetVector(int id, Vector4 value) { if (material != null) material.SetVector(id, value); else block.SetVector(id, value); }
            public void SetColor(int id, Color value) { if (material != null) material.SetColor(id, value); else block.SetColor(id, value); }
            public void SetTexture(int id, Texture value) { if (material != null) material.SetTexture(id, value); else block.SetTexture(id, value); }
        }
    }
}

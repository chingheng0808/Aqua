using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 一種魚的外觀參數（AQ-89），由 <see cref="FishProfile"/> 引用。FishMotor 在參數改變時以 MaterialPropertyBlock
    /// 寫進每條魚的 Renderer，不改共用材質；Inspector 修改（OnValidate）會遞增版本號，Play 中即時生效。
    ///
    /// 鱗片、虹彩、魚鰭、眼睛的效果在 AQ-90／AQ-91 的 shader 實作；這裡先集中所有參數。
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

        [Header("眼睛（AQ-91）")]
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

        /// <summary>每次 Inspector 修改遞增；FishMotor 比對版本決定是否重寫 MaterialPropertyBlock。</summary>
        public int Version => version;

        private void OnValidate()
        {
            filmThickness = new Vector2(Mathf.Max(0f, Mathf.Min(filmThickness.x, filmThickness.y)), Mathf.Max(filmThickness.x, filmThickness.y));
            version++;
        }

        /// <summary>把外觀參數寫進 MaterialPropertyBlock（貼圖未指定時不覆寫材質上的貼圖）。</summary>
        public void WriteTo(MaterialPropertyBlock block)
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
            block.SetVector(EyeParamsId, new Vector4(eyeSmoothness, eyeHighlight, 0f, 0f));
        }
    }
}

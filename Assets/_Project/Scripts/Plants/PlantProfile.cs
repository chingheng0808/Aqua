using UnityEngine;

namespace Aquarium.Plants
{
    /// <summary>水草的生長型態，決定產生器與擺動方式。</summary>
    public enum PlantKind
    {
        /// <summary>有莖草：直立的莖，節上長葉（例：紅蝴蝶）。</summary>
        Stem,
        /// <summary>帶狀葉：從根部放射的長帶狀葉，隨水流大幅飄動（例：苦草）。</summary>
        Ribbon,
        /// <summary>前景草皮：低矮成叢，大量鋪設（例：牛毛氈）。</summary>
        Carpet,
        /// <summary>莫絲：細絲狀的低矮團塊，通常附生在沉木與石頭上（AQ-75）。</summary>
        Moss,
    }

    /// <summary>
    /// 一種水草的資料（AQ-57）：外觀變體、擺放間距、擺動參數與渲染設定。
    /// 階段 8 的商店直接引用這個資產當作商品。
    ///
    /// 網格頂點格式（所有水草共用，產生器見 Editor/Setup/GeneratePlantMeshes）：
    /// uv0 = 葉面座標；uv1 = (相對高度 0 根～1 頂, 每片葉的隨機值, 部位 0 莖／1 葉, 沿葉長位置 0 基部～1 葉尖)；
    /// color.rgb = 底色，color.a = 葉片厚度（透光用，越薄越透）。原點在根部，+Y 朝上，單位公尺。
    /// </summary>
    /// <summary>修剪時的繁殖方式（AQ-133）。</summary>
    public enum PlantPropagation
    {
        /// <summary>只修剪、不產生可種植的部分（苦草、莫絲）。</summary>
        None,
        /// <summary>剪下的頂芽當插枝（有莖草）。</summary>
        Cuttings,
        /// <summary>分株（草皮的走莖）。</summary>
        Division,
    }

    [CreateAssetMenu(fileName = "PlantProfile", menuName = "Aquarium/Plant Profile")]
    public sealed class PlantProfile : ScriptableObject
    {
        [Header("基本")]
        [SerializeField] private string displayName = "水草";
        [SerializeField] private PlantKind kind = PlantKind.Stem;
        [Tooltip("附生水草（AQ-75）：筆刷只種在造景物表面、沿表面法線生長，並跟著造景物移動")]
        [SerializeField] private bool epiphyte;

        [Header("照片重建的辨識資料（AQ-154）")]
        [SerializeField] private Aquarium.Recognition.RecognitionInfo recognition;

        [Header("外觀")]
        [Tooltip("程序產生的變體網格；每株隨機選一個")]
        [SerializeField] private Mesh[] variants = new Mesh[0];
        [Tooltip("繪製用材質（需支援 GPU instancing）")]
        [SerializeField] private Material material;
        [Tooltip("每株的等比縮放範圍")]
        [SerializeField] private Vector2 scaleRange = new Vector2(0.85f, 1.15f);
        [Tooltip("每株色調在兩個端點之間隨機內插，乘在網格底色上")]
        [SerializeField] private Color tintA = Color.white;
        [SerializeField] private Color tintB = new Color(0.9f, 0.95f, 0.85f);

        [Header("擺放")]
        [Tooltip("筆刷撒點時與其他水草根部的最小距離（公尺）")]
        [Min(0.001f)] [SerializeField] private float minSpacing = 0.02f;
        [Tooltip("照片重建（AQ-166）：一平方公尺種幾叢；0 = 由 minSpacing 推算（叢距約 1.6 倍間距）")]
        [Min(0f)] [SerializeField] private float clumpsPerSquareMeter;

        [Header("擺動")]
        [Tooltip("0 = 完全順著水流彎、1 = 幾乎不動")]
        [Range(0f, 1f)] [SerializeField] private float stiffness = 0.5f;
        [Tooltip("葉尖最大彎曲角度（度）")]
        [Range(0f, 90f)] [SerializeField] private float maxBendDegrees = 30f;
        [Tooltip("在水流上疊加的小幅擾動比例，避免整片同步")]
        [Range(0f, 1f)] [SerializeField] private float flutter = 0.25f;

        [Header("渲染")]
        [SerializeField] private bool castShadows = true;

        [Header("生長（AQ-131）")]
        [Tooltip("成株高度（公尺）；網格以此高度產生")]
        [Min(0.001f)] [SerializeField] private float matureHeight = 0.12f;
        [Tooltip("條件充足時，從剛種下長到成株所需的遊戲小時")]
        [Min(1f)] [SerializeField] private float growthHours = 120f;
        [Tooltip("需要的燈具光照（WaterQuality.LightScale：標準燈 1、高演色燈 1.35、沒有燈 0）")]
        [Min(0.01f)] [SerializeField] private float lightRequirement = 0.8f;
        [Tooltip("需要的水中養分（WaterQualityState.nutrients）")]
        [Min(0.001f)] [SerializeField] private float nutrientRequirement = 0.05f;

        [Header("修剪與繁殖（AQ-133）")]
        [Tooltip("生長進度剩不到這個比例（immaturity ≤ 這個值，0 = 成株）才能修剪")]
        [Range(0f, 1f)] [SerializeField] private float trimmableBelow = 0.15f;
        [Tooltip("修剪後回到的生長進度（immaturity）；之後依生長條件再長回來")]
        [Range(0f, 1f)] [SerializeField] private float trimmedImmaturity = 0.55f;
        [Tooltip("修剪時的繁殖方式：有莖草剪下插枝、草皮分株、其餘不產生")]
        [SerializeField] private PlantPropagation propagation = PlantPropagation.None;
        [Tooltip("每修剪一株得到的可種植數量（插枝或分株）")]
        [Min(0)] [SerializeField] private int yieldPerTrim = 1;

        public string DisplayName => displayName;
        /// <summary>照片重建的辨識資料（AQ-154）：catalogId、類群、外觀描述與預設圖層。</summary>
        public Aquarium.Recognition.RecognitionInfo Recognition => recognition;
        public PlantKind Kind => kind;
        public bool Epiphyte => epiphyte;
        public Mesh[] Variants => variants;
        public Material Material => material;
        public Vector2 ScaleRange => scaleRange;
        public Color TintA => tintA;
        public Color TintB => tintB;
        public float MinSpacing => minSpacing;
        /// <summary>照片重建依框的面積換算叢數用的密度（叢／平方公尺）。</summary>
        public float ClumpsPerSquareMeter => clumpsPerSquareMeter > 0f ? clumpsPerSquareMeter : 1f / Mathf.Pow(Mathf.Max(0.002f, minSpacing) * 1.6f, 2f);
        public float Stiffness => stiffness;
        public float MaxBendDegrees => maxBendDegrees;
        public float Flutter => flutter;
        public bool CastShadows => castShadows;
        public float MatureHeight => matureHeight;
        public float GrowthHours => growthHours;
        public float LightRequirement => lightRequirement;
        public float NutrientRequirement => nutrientRequirement;
        public float TrimmableBelow => trimmableBelow;
        public float TrimmedImmaturity => trimmedImmaturity;
        public PlantPropagation Propagation => propagation;
        /// <summary>每修剪一株得到的可種植數量；不繁殖的物種為 0。</summary>
        public int YieldPerTrim => propagation == PlantPropagation.None ? 0 : yieldPerTrim;

        /// <summary>這個生長進度能不能修剪（修剪後一定比現在矮）。</summary>
        public bool CanTrim(float immaturity) => immaturity <= trimmableBelow && trimmedImmaturity > immaturity;
        public int VariantCount => variants != null ? variants.Length : 0;
    }
}

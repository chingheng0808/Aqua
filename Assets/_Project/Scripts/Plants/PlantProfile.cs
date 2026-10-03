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
    [CreateAssetMenu(fileName = "PlantProfile", menuName = "Aquarium/Plant Profile")]
    public sealed class PlantProfile : ScriptableObject
    {
        [Header("基本")]
        [SerializeField] private string displayName = "水草";
        [SerializeField] private PlantKind kind = PlantKind.Stem;
        [Tooltip("附生水草（AQ-75）：筆刷只種在造景物表面、沿表面法線生長，並跟著造景物移動")]
        [SerializeField] private bool epiphyte;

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

        public string DisplayName => displayName;
        public PlantKind Kind => kind;
        public bool Epiphyte => epiphyte;
        public Mesh[] Variants => variants;
        public Material Material => material;
        public Vector2 ScaleRange => scaleRange;
        public Color TintA => tintA;
        public Color TintB => tintB;
        public float MinSpacing => minSpacing;
        public float Stiffness => stiffness;
        public float MaxBendDegrees => maxBendDegrees;
        public float Flutter => flutter;
        public bool CastShadows => castShadows;
        public float MatureHeight => matureHeight;
        public float GrowthHours => growthHours;
        public float LightRequirement => lightRequirement;
        public float NutrientRequirement => nutrientRequirement;
        public int VariantCount => variants != null ? variants.Length : 0;
    }
}

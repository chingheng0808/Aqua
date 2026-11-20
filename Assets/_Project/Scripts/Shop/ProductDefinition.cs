using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Plants;
using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>商品分類，也是商店的分頁順序。</summary>
    public enum ProductCategory
    {
        /// <summary>觀賞魚，引用 FishProfile。</summary>
        Livestock,
        /// <summary>水草，引用 PlantProfile；一份可種多株。</summary>
        Plant,
        /// <summary>設備（過濾器、燈具、打氣石），安裝後影響水質與畫面。</summary>
        Equipment,
        /// <summary>造景材料（石頭、沉木），引用 HardscapeProfile。</summary>
        Hardscape,
        /// <summary>耗材（飼料、活性碳、除藻劑），使用後消耗。</summary>
        Consumable,
    }

    /// <summary>設備種類（AQ-106）。實際效果由設備 issue（AQ-114）接上。</summary>
    public enum EquipmentKind
    {
        Filter,
        Light,
        AirStone,
    }

    /// <summary>耗材種類（AQ-106）。實際效果由耗材與維護 issue（AQ-115）接上。</summary>
    public enum ConsumableKind
    {
        FishFood,
        ActivatedCarbon,
        AlgaeRemover,
    }

    /// <summary>
    /// 一個商品（AQ-106）：商店、庫存、存檔共用的資料。id 在存檔中代表這個商品，發布後不要修改。
    /// 依分類只使用對應的引用欄位，其他欄位忽略；是否一致由 Validate Shop 檢查。
    /// </summary>
    [CreateAssetMenu(fileName = "Product", menuName = "Aquarium/Shop Product")]
    public sealed class ProductDefinition : ScriptableObject
    {
        [Tooltip("穩定的識別碼（小寫英數、底線與點，例如 fish.neon_tetra），存檔以此對應商品")]
        [SerializeField] private string id = "";
        [SerializeField] private string displayName = "商品";
        [TextArea(2, 4)] [SerializeField] private string description = "";
        [Tooltip("商店卡片的圖示；留空時 UI 以分類的預設圖示代替")]
        [SerializeField] private Sprite icon;
        [SerializeField] private ProductCategory category = ProductCategory.Livestock;
        [Min(1)] [SerializeField] private int price = 100;
        [Tooltip("每次購買得到的數量：魚的條數、水草的株數、耗材的使用次數")]
        [Min(1)] [SerializeField] private int quantityPerPurchase = 1;
        [Tooltip("單缸最多擁有的數量（以 quantityPerPurchase 的單位計），0 = 不限")]
        [Min(0)] [SerializeField] private int maxOwned;

        [Header("依分類的引用")]
        [SerializeField] private FishProfile fish;
        [SerializeField] private PlantProfile plant;
        [Tooltip("可擺放的造形；買一件可以擺其中任一個")]
        [SerializeField] private HardscapeProfile[] hardscapeVariants = new HardscapeProfile[0];
        [SerializeField] private EquipmentKind equipment;
        [Tooltip("設備等級：同種設備只能安裝一個，等級越高效果越強")]
        [Range(1, 3)] [SerializeField] private int equipmentTier = 1;
        [SerializeField] private ConsumableKind consumable;
        [Tooltip("耗材每次使用的效果強度（AQ-115）：飼料為份數（1 = 一天的食量）、活性碳 1 = 作用 4 天、除藻劑 1 = 殺死 80% 藻類")]
        [Range(0f, 1f)] [SerializeField] private float effectStrength = 0.5f;

        public string Id => id;
        public string DisplayName => displayName;
        public string Description => description;
        public Sprite Icon => icon;
        public ProductCategory Category => category;
        public int Price => Mathf.Max(1, price);
        public int QuantityPerPurchase => Mathf.Max(1, quantityPerPurchase);
        public int MaxOwned => Mathf.Max(0, maxOwned);

        public FishProfile Fish => category == ProductCategory.Livestock ? fish : null;
        public PlantProfile Plant => category == ProductCategory.Plant ? plant : null;
        public HardscapeProfile[] HardscapeVariants => category == ProductCategory.Hardscape ? hardscapeVariants : System.Array.Empty<HardscapeProfile>();
        public EquipmentKind Equipment => equipment;
        public int EquipmentTier => Mathf.Clamp(equipmentTier, 1, 3);
        public ConsumableKind Consumable => consumable;
        public float EffectStrength => Mathf.Clamp01(effectStrength);

        /// <summary>id 是否符合格式：非空、只含小寫英數、底線與點。</summary>
        public static bool IsValidId(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            foreach (var c in value)
                if (!(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_' || c == '.'))
                    return false;
            return true;
        }

        /// <summary>執行期自訂魚的商品（不建立資產）。</summary>
        internal static ProductDefinition CreateCustomFish(string productId, string name, string text, int fishPrice, int limit, FishProfile profile)
        {
            if (!IsValidId(productId)) throw new System.ArgumentException("商品 id 格式不正確：" + productId);
            var product = CreateInstance<ProductDefinition>();
            product.id = productId; product.displayName = name; product.description = text ?? string.Empty;
            product.category = ProductCategory.Livestock; product.price = Mathf.Max(1, fishPrice); product.maxOwned = Mathf.Max(0, limit);
            product.fish = profile; product.name = "Product_" + productId;
            return product;
        }

        private void OnValidate()
        {
            price = Price;
            quantityPerPurchase = QuantityPerPurchase;
            maxOwned = MaxOwned;
            equipmentTier = EquipmentTier;
            effectStrength = EffectStrength;
            if (id != null) id = id.Trim();
        }
    }
}

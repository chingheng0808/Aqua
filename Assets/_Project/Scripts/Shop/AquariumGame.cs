using System;
using Aquarium.Fish;
using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>
    /// 遊戲狀態的進入點（AQ-108）：持有商店目錄、錢包與庫存，所有購買都經過這裡。
    /// 商店 UI、放魚（AQ-118）、造景庫存（AQ-109）、水質（AQ-110）與存檔（AQ-116）都從 <see cref="Current"/> 取得狀態。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-200)]
    public sealed class AquariumGame : MonoBehaviour
    {
        [SerializeField] private ShopCatalog catalog;
        [SerializeField] private EconomySettings economy;
        [Tooltip("購買活體時放魚入缸（AQ-118）；留空則只記庫存")]
        [SerializeField] private FishSpawner spawner;

        /// <summary>場景中啟用的遊戲狀態；沒有時為 null（例如驗收場景）。</summary>
        public static AquariumGame Current { get; private set; }

        private PlayerWallet wallet;
        private PlayerInventory inventory;

        public ShopCatalog Catalog => catalog;
        public EconomySettings Economy => economy;
        public FishSpawner Spawner => spawner;
        // 第一次取用時建立：其他元件的 OnEnable 可能早於這裡的 Awake。
        public PlayerWallet Wallet { get { EnsureState(); return wallet; } }
        public PlayerInventory Inventory { get { EnsureState(); return inventory; } }

        /// <summary>購買成功後觸發（扣款與加庫存都已完成）。</summary>
        public event Action<PurchaseResult> Purchased;

        public void Configure(ShopCatalog shopCatalog, EconomySettings economySettings, FishSpawner fishSpawner = null)
        {
            catalog = shopCatalog;
            economy = economySettings;
            spawner = fishSpawner;
        }

        private void OnEnable() => Current = this;

        /// <summary>場景中已有的魚（例如示範魚）計入活體庫存，擁有上限才會正確（AQ-118）。</summary>
        private void Start() => SyncLivestock();

        /// <summary>以缸中實際的條數覆寫每種活體的庫存數量。</summary>
        public void SyncLivestock()
        {
            if (catalog == null || spawner == null) return;
            foreach (var product in catalog.Products)
                if (product != null && product.Category == ProductCategory.Livestock)
                    Inventory.SetCount(product.Id, spawner.CountOf(product.Fish));
        }

        private void OnDisable()
        {
            if (Current == this) Current = null;
        }

        /// <summary>第一次使用時建立錢包與庫存；起始金錢取自 EconomySettings。</summary>
        private void EnsureState()
        {
            wallet ??= new PlayerWallet(economy != null ? economy.StartingMoney : 0);
            if (inventory != null) return;
            inventory = new PlayerInventory();
            // 新遊戲附贈的商品（AQ-114：一盞標準水族燈）；讀檔（AQ-116）會整個取代。
            if (economy != null)
                foreach (var item in economy.StartingItems)
                    if (item.product != null) inventory.Add(item.product.Id, item.count);
        }

        public PurchaseResult Check(ProductDefinition product) => ShopTransaction.Check(catalog, product, Wallet, Inventory);

        public PurchaseResult Purchase(ProductDefinition product)
        {
            var result = ShopTransaction.TryPurchase(catalog, product, Wallet, Inventory);
            if (!result.Succeeded) return result;
            // 活體直接放入缸中（AQ-118）；放不進去的（例如缺網格）從庫存扣回，庫存永遠等於缸中的條數。
            if (product.Category == ProductCategory.Livestock && spawner != null)
            {
                for (var i = 0; i < product.QuantityPerPurchase; i++)
                    if (spawner.Release(product.Fish) == null) Inventory.TryRemove(product.Id, 1);
            }
            Purchased?.Invoke(result);
            return result;
        }

        /// <summary>從缸中撈出一條這種魚（不退款）；沒有時回傳 false。</summary>
        public bool RemoveFish(ProductDefinition product)
        {
            if (product == null || product.Category != ProductCategory.Livestock || spawner == null) return false;
            if (!spawner.Remove(product.Fish)) return false;
            Inventory.TryRemove(product.Id, 1);
            return true;
        }
    }
}

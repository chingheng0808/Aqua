using System;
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

        /// <summary>場景中啟用的遊戲狀態；沒有時為 null（例如驗收場景）。</summary>
        public static AquariumGame Current { get; private set; }

        private PlayerWallet wallet;
        private PlayerInventory inventory;

        public ShopCatalog Catalog => catalog;
        public EconomySettings Economy => economy;
        // 第一次取用時建立：其他元件的 OnEnable 可能早於這裡的 Awake。
        public PlayerWallet Wallet { get { EnsureState(); return wallet; } }
        public PlayerInventory Inventory { get { EnsureState(); return inventory; } }

        /// <summary>購買成功後觸發（扣款與加庫存都已完成）。</summary>
        public event Action<PurchaseResult> Purchased;

        public void Configure(ShopCatalog shopCatalog, EconomySettings economySettings)
        {
            catalog = shopCatalog;
            economy = economySettings;
        }

        private void OnEnable() => Current = this;

        private void OnDisable()
        {
            if (Current == this) Current = null;
        }

        /// <summary>第一次使用時建立錢包與庫存；起始金錢取自 EconomySettings。</summary>
        private void EnsureState()
        {
            wallet ??= new PlayerWallet(economy != null ? economy.StartingMoney : 0);
            inventory ??= new PlayerInventory();
        }

        public PurchaseResult Check(ProductDefinition product) => ShopTransaction.Check(catalog, product, Wallet, Inventory);

        public PurchaseResult Purchase(ProductDefinition product)
        {
            var result = ShopTransaction.TryPurchase(catalog, product, Wallet, Inventory);
            if (result.Succeeded) Purchased?.Invoke(result);
            return result;
        }
    }
}

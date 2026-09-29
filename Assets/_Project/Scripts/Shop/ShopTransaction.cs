namespace Aquarium.Shop
{
    /// <summary>購買的結果（AQ-107）。</summary>
    public enum PurchaseStatus
    {
        Success,
        /// <summary>餘額不足。</summary>
        InsufficientFunds,
        /// <summary>超過單缸擁有上限。</summary>
        LimitReached,
        /// <summary>已安裝同種、同等級或更高等級的設備。</summary>
        AlreadyInstalled,
        /// <summary>商品或參數無效。</summary>
        Invalid,
    }

    /// <summary>一次購買的結果：狀態，以及升級設備時被換下的舊設備。</summary>
    public readonly struct PurchaseResult
    {
        public readonly PurchaseStatus Status;
        public readonly ProductDefinition Product;
        /// <summary>升級設備時被換下的同種設備；沒有則為 null。</summary>
        public readonly ProductDefinition Replaced;

        public PurchaseResult(PurchaseStatus status, ProductDefinition product, ProductDefinition replaced = null)
        {
            Status = status;
            Product = product;
            Replaced = replaced;
        }

        public bool Succeeded => Status == PurchaseStatus.Success;

        /// <summary>給 UI 顯示的原因。</summary>
        public string Message => Status switch
        {
            PurchaseStatus.Success => Replaced != null ? $"已購買 {Product.DisplayName}（取代 {Replaced.DisplayName}）" : $"已購買 {Product.DisplayName}",
            PurchaseStatus.InsufficientFunds => "金錢不足",
            PurchaseStatus.LimitReached => "已達擁有上限",
            PurchaseStatus.AlreadyInstalled => "已安裝同等級或更好的設備",
            _ => "無法購買",
        };
    }

    /// <summary>
    /// 購買流程（AQ-107）：先檢查所有條件，全部通過才同時扣款與加入庫存；失敗時金錢與庫存都不變。
    /// 設備同種只能安裝一個：買更高等級時換下舊的（不退款），同等級或更低等級則拒絕。
    /// </summary>
    public static class ShopTransaction
    {
        /// <summary>只檢查、不購買；UI 用來決定按鈕是否可按與顯示原因。</summary>
        public static PurchaseResult Check(ShopCatalog catalog, ProductDefinition product, PlayerWallet wallet, PlayerInventory inventory) =>
            Evaluate(catalog, product, wallet, inventory, out _);

        public static PurchaseResult TryPurchase(ShopCatalog catalog, ProductDefinition product, PlayerWallet wallet, PlayerInventory inventory)
        {
            var result = Evaluate(catalog, product, wallet, inventory, out var replaced);
            if (!result.Succeeded) return result;
            // 條件都檢查過，扣款不會失敗；庫存變動在扣款之後，監聽者看到的金錢已是新的。
            wallet.TrySpend(product.Price);
            if (replaced != null) inventory.SetCount(replaced.Id, 0);
            inventory.Add(product.Id, product.QuantityPerPurchase);
            return result;
        }

        private static PurchaseResult Evaluate(ShopCatalog catalog, ProductDefinition product, PlayerWallet wallet, PlayerInventory inventory,
            out ProductDefinition replaced)
        {
            replaced = null;
            if (product == null || wallet == null || inventory == null || !ProductDefinition.IsValidId(product.Id))
                return new PurchaseResult(PurchaseStatus.Invalid, product);

            if (product.Category == ProductCategory.Equipment)
            {
                if (inventory.Has(product.Id)) return new PurchaseResult(PurchaseStatus.AlreadyInstalled, product);
                replaced = InstalledOfKind(catalog, product.Equipment, inventory);
                if (replaced != null && replaced.EquipmentTier >= product.EquipmentTier)
                {
                    replaced = null;
                    return new PurchaseResult(PurchaseStatus.AlreadyInstalled, product);
                }
            }
            else if (product.MaxOwned > 0 && inventory.Count(product.Id) + product.QuantityPerPurchase > product.MaxOwned)
                return new PurchaseResult(PurchaseStatus.LimitReached, product);

            if (!wallet.CanAfford(product.Price))
            {
                replaced = null;
                return new PurchaseResult(PurchaseStatus.InsufficientFunds, product);
            }
            return new PurchaseResult(PurchaseStatus.Success, product, replaced);
        }

        /// <summary>目前安裝中的同種設備；沒有則為 null。</summary>
        public static ProductDefinition InstalledOfKind(ShopCatalog catalog, EquipmentKind kind, PlayerInventory inventory)
        {
            if (catalog == null) return null;
            foreach (var p in catalog.Products)
                if (p != null && p.Category == ProductCategory.Equipment && p.Equipment == kind && inventory.Has(p.Id))
                    return p;
            return null;
        }
    }
}

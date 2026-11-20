using System.Collections.Generic;
using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>
    /// 商店販售的商品清單（AQ-106），順序即商店中的顯示順序。存檔以商品 id 查回 ProductDefinition。
    /// </summary>
    [CreateAssetMenu(fileName = "ShopCatalog", menuName = "Aquarium/Shop Catalog")]
    public sealed class ShopCatalog : ScriptableObject
    {
        [SerializeField] private List<ProductDefinition> products = new List<ProductDefinition>();

        [System.NonSerialized] private Dictionary<string, ProductDefinition> byId;
        // 執行期加入的商品（Fish Studio 自訂魚）：不序列化、不寫回資產；由 CustomFishRegistry 在場景結束時移除。
        [System.NonSerialized] private List<ProductDefinition> runtimeProducts;
        [System.NonSerialized] private List<ProductDefinition> merged;

        public IReadOnlyList<ProductDefinition> Products => runtimeProducts == null || runtimeProducts.Count == 0 ? products : merged;

        /// <summary>目錄內容改變（加入或移除執行期商品）時通知，商店與圖鑑可重新整理。</summary>
        public event System.Action Changed;

        public bool IsRuntimeProduct(ProductDefinition product) => product != null && runtimeProducts != null && runtimeProducts.Contains(product);

        public void AddRuntimeProduct(ProductDefinition product)
        {
            if (product == null || string.IsNullOrEmpty(product.Id)) throw new System.ArgumentException("商品缺少 id。");
            foreach (var p in products)
                if (p != null && p.Id == product.Id) throw new System.InvalidOperationException("商品 id 與內建商品重複：" + product.Id);
            runtimeProducts ??= new List<ProductDefinition>();
            runtimeProducts.RemoveAll(p => p == null || p.Id == product.Id);
            runtimeProducts.Add(product);
            Rebuild();
        }

        public void RemoveRuntimeProduct(ProductDefinition product)
        {
            if (runtimeProducts == null || !runtimeProducts.Remove(product)) return;
            Rebuild();
        }

        private void Rebuild()
        {
            merged ??= new List<ProductDefinition>();
            merged.Clear();
            merged.AddRange(products);
            if (runtimeProducts != null) merged.AddRange(runtimeProducts);
            byId = null;
            Changed?.Invoke();
        }

        /// <summary>以 id 找商品；找不到（例如存檔中的商品已下架）回傳 false。</summary>
        public bool TryGet(string id, out ProductDefinition product)
        {
            if (byId == null)
            {
                byId = new Dictionary<string, ProductDefinition>();
                foreach (var p in Products)
                    if (p != null && !string.IsNullOrEmpty(p.Id))
                        byId.TryAdd(p.Id, p);
            }
            product = null;
            return id != null && byId.TryGetValue(id, out product);
        }

        /// <summary>依分類列出商品，保留目錄順序。結果寫入 result（先清空），不配置新清單。</summary>
        public void GetByCategory(ProductCategory category, List<ProductDefinition> result)
        {
            result.Clear();
            foreach (var p in Products)
                if (p != null && p.Category == category)
                    result.Add(p);
        }

        private void OnValidate()
        {
            byId = null;
            if (runtimeProducts != null) Rebuild();
        }
    }
}

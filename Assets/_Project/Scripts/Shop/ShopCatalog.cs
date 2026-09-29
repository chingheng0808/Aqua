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

        public IReadOnlyList<ProductDefinition> Products => products;

        /// <summary>以 id 找商品；找不到（例如存檔中的商品已下架）回傳 false。</summary>
        public bool TryGet(string id, out ProductDefinition product)
        {
            if (byId == null)
            {
                byId = new Dictionary<string, ProductDefinition>();
                foreach (var p in products)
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
            foreach (var p in products)
                if (p != null && p.Category == category)
                    result.Add(p);
        }

        private void OnValidate() => byId = null;
    }
}

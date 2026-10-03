using System;
using System.Collections;
using System.Collections.Generic;
using Aquarium.Aquascape;
using Aquarium.Plants;
using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>
    /// 造景庫存（AQ-109）：把商店的庫存接到造景模式。
    /// 庫存記錄的是擁有的總數（造景材料的件數、水草的株數），可用數量 = 擁有數 − 缸中已有的數量，
    /// 所以放置、刪除、筆刷、橡皮擦、復原與重做都不需要各自增減庫存，隨時從缸中的實際內容算出。
    /// 同一個商品的多個造形（例如青龍石 1～4）共用同一份數量。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AquascapeStock : MonoBehaviour, IAquascapeStock
    {
        [SerializeField] private AquariumGame game;
        [SerializeField] private AquascapeMode mode;
        [SerializeField] private AquascapeOperations operations;

        private readonly Dictionary<ScriptableObject, ProductDefinition> products = new Dictionary<ScriptableObject, ProductDefinition>();
        private bool subscribed;

        public event Action Changed;

        public void Configure(AquariumGame aquariumGame, AquascapeMode aquascapeMode, AquascapeOperations aquascapeOperations)
        {
            game = aquariumGame;
            mode = aquascapeMode;
            operations = aquascapeOperations;
        }

        private void OnEnable() => Bind();

        /// <summary>接上造景模式與操作（編輯模式的驗證也直接呼叫）。</summary>
        public void Bind()
        {
            if (game == null) return;
            BuildLookup();
            if (!subscribed)
            {
                game.Inventory.Changed += OnInventoryChanged;
                subscribed = true;
            }
            if (operations != null) operations.Stock = this;
            if (mode != null) mode.SetStock(this);
        }

        private void OnDisable()
        {
            if (subscribed && game != null) game.Inventory.Changed -= OnInventoryChanged;
            subscribed = false;
            if (operations != null && ReferenceEquals(operations.Stock, this)) operations.Stock = null;
            if (mode != null && ReferenceEquals(mode.Stock, this)) mode.SetStock(null);
        }

        /// <summary>
        /// 缸中已有的造景（示範造景或存檔讀回的）計入擁有數，才不會一開始就是負的可用數量。
        /// 等一幀：造景存檔在其他元件的 Start 載入。
        /// </summary>
        private IEnumerator Start()
        {
            yield return null;
            SyncPlaced();
        }

        /// <summary>每個造景材料與水草商品的擁有數至少等於缸中已有的數量。</summary>
        public void SyncPlaced()
        {
            if (game == null || game.Catalog == null) return;
            foreach (var product in game.Catalog.Products)
            {
                if (product == null || (product.Category != ProductCategory.Hardscape && product.Category != ProductCategory.Plant)) continue;
                var placed = Placed(product);
                if (placed > game.Inventory.Count(product.Id)) game.Inventory.SetCount(product.Id, placed);
            }
        }

        public bool Owns(ScriptableObject profile)
        {
            var product = ProductOf(profile);
            return product != null && game.Inventory.Count(product.Id) > 0;
        }

        public void Grant(ScriptableObject profile, int amount)
        {
            var product = ProductOf(profile);
            if (product == null || amount == 0) return;
            if (amount > 0) game.Inventory.Add(product.Id, amount);
            else game.Inventory.SetCount(product.Id, Mathf.Max(0, game.Inventory.Count(product.Id) + amount));
        }

        public int Available(ScriptableObject profile)
        {
            var product = ProductOf(profile);
            return product == null ? 0 : Mathf.Max(0, game.Inventory.Count(product.Id) - Placed(product));
        }

        /// <summary>缸中已有的數量：造景材料為任一造形的件數，水草為株數。</summary>
        public int Placed(ProductDefinition product)
        {
            if (product == null) return 0;
            var count = 0;
            if (product.Category == ProductCategory.Hardscape)
            {
                // 只算這個缸的造景（HardscapeRoot 底下）；Active 也包含其他開啟中場景的造景物。
                var variants = product.HardscapeVariants;
                var root = operations != null ? operations.HardscapeRoot : null;
                foreach (var item in HardscapeObject.Active)
                    if (item != null && Array.IndexOf(variants, item.Profile) >= 0 && (root == null || item.transform.IsChildOf(root))) count++;
            }
            else if (product.Category == ProductCategory.Plant)
            {
                var field = operations != null ? operations.Plants : null;
                if (field == null) return 0;
                for (var i = 0; i < field.Species.Count; i++)
                    if (field.Species[i] == product.Plant) count += field.CountOf(i);
            }
            return count;
        }

        public ProductDefinition ProductOf(ScriptableObject profile)
        {
            if (profile == null || game == null) return null;
            if (products.Count == 0) BuildLookup();
            return products.TryGetValue(profile, out var product) ? product : null;
        }

        private void BuildLookup()
        {
            products.Clear();
            if (game == null || game.Catalog == null) return;
            foreach (var product in game.Catalog.Products)
            {
                if (product == null) continue;
                if (product.Plant != null) products[product.Plant] = product;
                foreach (var variant in product.HardscapeVariants)
                    if (variant != null) products[variant] = product;
            }
        }

        private void OnInventoryChanged(string id, int count)
        {
            // 只有造景材料與水草會影響調色盤。
            if (game.Catalog != null && game.Catalog.TryGet(id, out var product) &&
                (product.Category == ProductCategory.Hardscape || product.Category == ProductCategory.Plant))
                Changed?.Invoke();
        }
    }
}

using System;
using System.Collections.Generic;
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
        [Tooltip("遊戲時間來源（入缸時間，AQ-127）；留空時使用場景中啟用的 WaterQuality")]
        [SerializeField] private Simulation.WaterQuality quality;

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

        /// <summary>要提示玩家的事件（例如魚死亡，AQ-122）；UI 顯示幾秒。</summary>
        public event Action<string> Notice;

        /// <summary>一條魚的死亡紀錄（AQ-122），存在存檔中。</summary>
        [Serializable]
        public struct DeathRecord
        {
            /// <summary>商品 id；找不到對應商品時為物種名稱。</summary>
            public string species;
            /// <summary>死亡時的累計遊戲小時。</summary>
            public double hours;
            /// <summary>個體 ID 與暱稱（AQ-126）；舊存檔為空字串。</summary>
            public string individualId;
            public string nickname;
        }

        private readonly List<DeathRecord> deaths = new List<DeathRecord>();
        private bool subscribed;

        /// <summary>這個缸中死亡的魚（依時間順序）。</summary>
        public List<DeathRecord> Deaths => deaths;

        public void Configure(ShopCatalog shopCatalog, EconomySettings economySettings, FishSpawner fishSpawner = null)
        {
            catalog = shopCatalog;
            economy = economySettings;
            spawner = fishSpawner;
            Subscribe();
        }

        private void OnEnable()
        {
            Current = this;
            Subscribe();
        }

        // 編輯模式的驗證不會呼叫 OnEnable，Configure 時也訂閱；以旗標避免重複。
        private void Subscribe()
        {
            if (subscribed) return;
            FishCorpse.Died += OnFishDied;
            subscribed = true;
        }

        private void OnDestroy()
        {
            FishCorpse.Died -= OnFishDied;
            subscribed = false;
        }

        /// <summary>
        /// 購買活體前的建議（AQ-134）：買完後的群體數、生物負載（與水質模型相同的定義）、缸的水量與相容性。
        /// 不是活體時回傳空的建議。
        /// </summary>
        public StockingAdvice StockingAdviceFor(ProductDefinition product)
        {
            if (product == null || product.Category != ProductCategory.Livestock || product.Fish == null) return default;
            var clock = quality != null ? quality : Simulation.WaterQuality.Active;
            var school = spawner != null ? spawner.School : null;
            var input = new StockingInput
            {
                Species = product.Fish,
                Owned = spawner != null ? spawner.CountOf(product.Fish) : Inventory.Count(product.Id),
                Adding = Mathf.Max(1, product.QuantityPerPurchase),
            };
            if (clock != null && clock.Profile != null)
            {
                input.LoadBefore = clock.GatherInputs().FishLoad;
                input.LoadPerFish = product.Fish.BodyLength * product.Fish.LoadFactor / clock.Profile.referenceBodyLength / clock.Profile.capacity;
            }
            if (school != null && school.SwimBounds != null)
            {
                var size = school.SwimBounds.WorldBounds.size;
                input.TankLiters = size.x * size.y * size.z * 1000f;
            }
            var others = new List<FishProfile>();
            if (school != null)
                for (var i = 0; i < school.Count; i++)
                {
                    var fish = school.FishAt(i);
                    if (fish != null && fish.TryGetComponent<FishAgent>(out var agent) && agent.Profile != null && !others.Contains(agent.Profile))
                        others.Add(agent.Profile);
                }
            input.OtherSpecies = others;
            return StockingAdvisor.Evaluate(input);
        }

        /// <summary>遊戲時間來源（入缸時間）。</summary>
        public void SetQuality(Simulation.WaterQuality waterQuality) => quality = waterQuality;

        /// <summary>顯示提示（AQ-122）。</summary>
        public void Notify(string message) => Notice?.Invoke(message);

        /// <summary>魚死亡（AQ-122）：庫存依缸中實際條數同步、記錄、提示玩家。</summary>
        private void OnFishDied(FishCorpse corpse)
        {
            // 編輯模式銷毀的驗證物件不會呼叫 OnDestroy：發現自己已被銷毀就退訂。
            if (this == null)
            {
                FishCorpse.Died -= OnFishDied;
                return;
            }
            if (corpse == null || spawner == null || corpse.School != spawner.School) return;
            ProductDefinition product = null;
            if (catalog != null)
                foreach (var candidate in catalog.Products)
                    if (candidate != null && candidate.Category == ProductCategory.Livestock && candidate.Fish == corpse.Profile)
                        product = candidate;
            SyncLivestock();
            var agent = corpse.GetComponent<FishAgent>();
            var nickname = agent != null ? agent.Nickname : string.Empty;
            deaths.Add(new DeathRecord
            {
                species = product != null ? product.Id : corpse.Profile != null ? corpse.Profile.name : string.Empty,
                hours = corpse.DiedAtHours,
                individualId = agent != null ? agent.EnsureId() : string.Empty,
                nickname = nickname,
            });
            var species = product != null ? product.DisplayName : "魚";
            var name = string.IsNullOrEmpty(nickname) ? $"一條{species}" : $"「{nickname}」（{species}）";
            Notify($"{name}死了：健康長期過低。請換水、餵食並檢查過濾器");
        }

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
                {
                    var agent = spawner.Release(product.Fish);
                    if (agent == null) Inventory.TryRemove(product.Id, 1);
                    else
                    {
                        // 個體 ID（AQ-126）與入缸時間（AQ-127）。
                        agent.EnsureId();
                        var clock = quality != null ? quality : Simulation.WaterQuality.Active;
                        if (clock != null) agent.EnteredAtHours = clock.ElapsedHours;
                    }
                }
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

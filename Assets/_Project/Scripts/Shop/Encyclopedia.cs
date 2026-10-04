using System;
using System.Collections.Generic;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Simulation;
using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>
    /// 生物圖鑑（AQ-136）：項目由商店目錄的活體、水草與設備產生（名稱與說明沿用 ProductDefinition），以商品 id 對應存檔。
    ///
    /// 解鎖規則：魚與水草在缸中出現（購買放入、示範缸原有）或被拍到時發現；設備擁有（安裝）時發現。
    /// 發現後累計在缸中的遊戲時數（成功飼養天數）與拍攝次數；在缸中滿 <see cref="StudyHours"/> 遊戲小時或拍過一次後，
    /// 解鎖詳細的飼養資料（建議群體數、泳層、水量；生長時數、光照、繁殖方式）。每秒（真實時間）依缸中的實際內容更新一次。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(130)]
    public sealed class Encyclopedia : MonoBehaviour
    {
        /// <summary>解鎖詳細資料所需的飼養時數（遊戲小時）。</summary>
        public const float StudyHours = 24f;

        /// <summary>一個圖鑑項目的進度；存進 GameSave（版本 6）。</summary>
        [Serializable]
        public sealed class EntryState
        {
            public string id;
            public bool discovered;
            public double discoveredAtHours;
            /// <summary>在缸中（至少一條或一株）的累計遊戲時數。</summary>
            public double keptHours;
            public int photos;
        }

        [SerializeField] private AquariumGame game;
        [SerializeField] private WaterQuality quality;
        [SerializeField] private FishSchool school;
        [SerializeField] private PlantField plants;
        [SerializeField] private PhotoAlbum album;

        private readonly Dictionary<string, EntryState> states = new Dictionary<string, EntryState>();
        private readonly List<ProductDefinition> entries = new List<ProductDefinition>();
        private double lastHours = double.NaN;
        private float nextCheck;
        private PhotoAlbum subscribedAlbum;
        /// <summary>開始或讀檔後的第一次更新不提示：示範缸原有的內容直接記為已發現。</summary>
        private bool silent = true;

        /// <summary>圖鑑項目（活體、水草、設備，依目錄順序）。</summary>
        public IReadOnlyList<ProductDefinition> Entries
        {
            get
            {
                if (entries.Count == 0) BuildEntries();
                return entries;
            }
        }

        /// <summary>有項目新發現或統計改變時觸發（UI 重繪）。</summary>
        public event Action Changed;

        /// <summary>新發現項目或拍攝次數增加時觸發（存檔）；飼養時數由定期自動存檔寫入。</summary>
        public event Action Unlocked;

        public void Configure(AquariumGame aquariumGame, WaterQuality waterQuality, FishSchool fishSchool, PlantField plantField, PhotoAlbum photoAlbum)
        {
            game = aquariumGame;
            quality = waterQuality;
            school = fishSchool;
            plants = plantField;
            album = photoAlbum;
            entries.Clear();
        }

        private void OnEnable()
        {
            Bind();
            // 等存檔讀回後再開始比對缸中內容。
            nextCheck = Time.unscaledTime + 2f;
        }

        private void OnDisable()
        {
            if (subscribedAlbum != null) subscribedAlbum.Registered -= OnPhoto;
            subscribedAlbum = null;
        }

        /// <summary>訂閱相簿（編輯模式的驗證也直接呼叫）。</summary>
        public void Bind()
        {
            if (album == null || subscribedAlbum == album) return;
            album.Registered += OnPhoto;
            subscribedAlbum = album;
        }

        private void BuildEntries()
        {
            entries.Clear();
            if (game == null || game.Catalog == null) return;
            foreach (var product in game.Catalog.Products)
                if (product != null && IsEntry(product)) entries.Add(product);
        }

        /// <summary>圖鑑上的名稱：魚與水草用物種名（商品名可能帶數量，例如「紅蝴蝶（10 叢）」），設備用商品名。</summary>
        public static string EntryName(ProductDefinition product)
        {
            if (product.Plant != null && !string.IsNullOrEmpty(product.Plant.DisplayName)) return product.Plant.DisplayName;
            return product.DisplayName;
        }

        public static bool IsEntry(ProductDefinition product) =>
            (product.Category == ProductCategory.Livestock && product.Fish != null) ||
            (product.Category == ProductCategory.Plant && product.Plant != null) ||
            product.Category == ProductCategory.Equipment;

        public EntryState StateOf(ProductDefinition product)
        {
            if (product == null) return null;
            if (!states.TryGetValue(product.Id, out var state))
            {
                state = new EntryState { id = product.Id };
                states[product.Id] = state;
            }
            return state;
        }

        public bool IsDiscovered(ProductDefinition product) => product != null && states.TryGetValue(product.Id, out var s) && s.discovered;

        /// <summary>詳細的飼養資料是否解鎖：在缸中滿 24 遊戲小時，或拍過一次。設備發現即解鎖。</summary>
        public bool IsStudied(ProductDefinition product)
        {
            if (!IsDiscovered(product)) return false;
            if (product.Category == ProductCategory.Equipment) return true;
            var state = states[product.Id];
            return state.keptHours >= StudyHours || state.photos > 0;
        }

        public int DiscoveredCount
        {
            get
            {
                var count = 0;
                foreach (var product in Entries) if (IsDiscovered(product)) count++;
                return count;
            }
        }

        /// <summary>缸中（魚、水草）或擁有（設備）的數量。</summary>
        public int CountInTank(ProductDefinition product)
        {
            if (product == null) return 0;
            switch (product.Category)
            {
                case ProductCategory.Livestock:
                    var fish = 0;
                    if (school != null)
                        for (var i = 0; i < school.Count; i++)
                        {
                            var t = school.FishAt(i);
                            if (t != null && t.TryGetComponent<FishAgent>(out var agent) && agent.Profile == product.Fish) fish++;
                        }
                    return fish;
                case ProductCategory.Plant:
                    if (plants == null) return 0;
                    var plantCount = 0;
                    for (var i = 0; i < plants.Species.Count; i++)
                        if (plants.Species[i] == product.Plant) plantCount += plants.CountOf(i);
                    return plantCount;
                default:
                    return game != null ? game.Inventory.Count(product.Id) : 0;
            }
        }

        private void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 1f;
            Refresh();
        }

        /// <summary>依缸中的內容發現項目，並把這段遊戲時間加到在缸中的項目（驗證以固定步長直接呼叫）。</summary>
        public void Refresh()
        {
            var now = quality != null ? quality.ElapsedHours : 0.0;
            var elapsed = double.IsNaN(lastHours) ? 0.0 : Math.Max(0.0, now - lastHours);
            lastHours = now;
            var changed = false;
            var unlocked = false;
            foreach (var product in Entries)
            {
                if (CountInTank(product) <= 0) continue;
                var state = StateOf(product);
                if (!state.discovered)
                {
                    Discover(product, state, now);
                    changed = unlocked = true;
                }
                if (elapsed > 0.0)
                {
                    var wasStudied = state.keptHours >= StudyHours;
                    state.keptHours += elapsed;
                    if (!wasStudied && state.keptHours >= StudyHours && product.Category != ProductCategory.Equipment && state.photos == 0 && !silent)
                        game?.Notify($"圖鑑：{EntryName(product)} 的詳細資料已解鎖");
                    changed = true;
                }
            }
            silent = false;
            if (changed) Changed?.Invoke();
            if (unlocked) Unlocked?.Invoke();
        }

        private void Discover(ProductDefinition product, EntryState state, double now)
        {
            state.discovered = true;
            state.discoveredAtHours = now;
            if (!silent) game?.Notify($"圖鑑：發現新項目「{EntryName(product)}」");
        }

        private void OnPhoto(PhotoEntry photo)
        {
            if (string.IsNullOrEmpty(photo.context.targetSpecies)) return;
            foreach (var product in Entries)
            {
                if (product.Category != ProductCategory.Livestock || product.Fish == null || product.Fish.name != photo.context.targetSpecies) continue;
                var state = StateOf(product);
                if (!state.discovered) Discover(product, state, quality != null ? quality.ElapsedHours : 0.0);
                state.photos++;
                Changed?.Invoke();
                Unlocked?.Invoke();
                return;
            }
        }

        public List<EntryState> Capture()
        {
            var list = new List<EntryState>();
            foreach (var product in Entries)
                if (states.TryGetValue(product.Id, out var state) && (state.discovered || state.photos > 0))
                    list.Add(new EntryState { id = state.id, discovered = state.discovered, discoveredAtHours = state.discoveredAtHours, keptHours = state.keptHours, photos = state.photos });
            return list;
        }

        /// <summary>讀回存檔；null（舊存檔）時從頭開始，下一次更新會依缸中的內容重新發現。</summary>
        public void Restore(List<EntryState> saved)
        {
            states.Clear();
            lastHours = double.NaN;
            silent = true;
            if (saved == null) return;
            foreach (var state in saved)
                if (state != null && !string.IsNullOrEmpty(state.id))
                    states[state.id] = new EntryState { id = state.id, discovered = state.discovered, discoveredAtHours = state.discoveredAtHours, keptHours = state.keptHours, photos = state.photos };
        }
    }
}

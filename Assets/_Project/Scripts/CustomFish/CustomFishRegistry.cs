using System;
using System.Collections.Generic;
using Aquarium.Fish;
using Aquarium.Shop;
using UnityEngine;

namespace Aquarium.CustomFish
{
    /// <summary>
    /// 執行期自訂魚的註冊點：在存檔載入前（GameSave 的 Start 之前）載入所有已匯入的模型包，把商品加入商店目錄（不寫回資產）。
    /// 匯入新魚時立即註冊；同 id 重新匯入時舊物件保留到場景結束，避免缸中的魚引用已銷毀的網格。
    /// </summary>
    [DefaultExecutionOrder(-400)]
    [DisallowMultipleComponent]
    public sealed class CustomFishRegistry : MonoBehaviour
    {
        [SerializeField] private AquariumGame game;
        [Tooltip("7 公分以下的魚用此範本（游泳與動畫參數）")]
        [SerializeField] private FishProfile smallTemplate;
        [Tooltip("7 公分以上的魚用此範本")]
        [SerializeField] private FishProfile largeTemplate;

        private readonly Dictionary<string, CustomFishSpecies> active = new Dictionary<string, CustomFishSpecies>();
        private readonly List<CustomFishSpecies> retired = new List<CustomFishSpecies>();
        private readonly List<string> loadErrors = new List<string>();
        private ShopCatalog catalog;

        public CustomFishLibrary Library { get; private set; }
        public IReadOnlyCollection<CustomFishSpecies> Species => active.Values;
        public IReadOnlyList<string> LoadErrors => loadErrors;
        public event Action Changed;

        public void Configure(AquariumGame aquariumGame, FishProfile small, FishProfile large)
        {
            game = aquariumGame; smallTemplate = small; largeTemplate = large;
        }

        private void Awake()
        {
            Library ??= new CustomFishLibrary();
            catalog = game != null ? game.Catalog : null;
            if (catalog == null)
            {
                Debug.LogWarning("[FishStudio] 找不到商店目錄，自訂魚不會出現在商店。");
                return;
            }
            foreach (var directory in Library.InstalledDirectories())
            {
                try { Register(CustomFishSpecies.Load(directory, smallTemplate, largeTemplate)); }
                catch (Exception e)
                {
                    var message = $"{System.IO.Path.GetFileName(directory)}：{e.Message}";
                    loadErrors.Add(message);
                    Debug.LogWarning("[FishStudio] 自訂魚載入失敗，" + message);
                }
            }
            if (active.Count > 0) Debug.Log($"[FishStudio] 已載入 {active.Count} 種自訂魚。");
        }

        /// <summary>安裝並立即註冊模型包；回傳新物種。</summary>
        public CustomFishSpecies Import(string manifestJson, IReadOnlyDictionary<string, byte[]> files)
        {
            if (catalog == null) throw new InvalidOperationException("找不到商店目錄。");
            Library ??= new CustomFishLibrary();
            var directory = Library.Install(manifestJson, files);
            var species = CustomFishSpecies.Load(directory, smallTemplate, largeTemplate);
            Register(species);
            return species;
        }

        public bool TryGet(string id, out CustomFishSpecies species) => active.TryGetValue(id, out species);

        private void Register(CustomFishSpecies species)
        {
            var id = species.Manifest.Id;
            if (active.TryGetValue(id, out var old))
            {
                catalog.RemoveRuntimeProduct(old.Product);
                retired.Add(old);
            }
            active[id] = species;
            catalog.AddRuntimeProduct(species.Product);
            Changed?.Invoke();
        }

        private void OnDestroy()
        {
            foreach (var species in active.Values)
            {
                if (catalog != null) catalog.RemoveRuntimeProduct(species.Product);
                species.Dispose();
            }
            foreach (var species in retired) species.Dispose();
            active.Clear(); retired.Clear();
        }
    }
}

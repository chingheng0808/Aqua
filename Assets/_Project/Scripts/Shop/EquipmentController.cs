using Aquarium.Lighting;
using Aquarium.Simulation;
using Aquarium.Water;
using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>
    /// 設備（AQ-114）：依庫存中已安裝的設備切換場景中的器材與水質因子，沒買就不存在。
    /// - 過濾器：出水管與過濾器本體、出水水流（依等級的流速）、水質的過濾強度
    /// - 燈具：燈光與燈具外殼（依等級的亮度）、水質的光照倍率；沒有燈具時缸內只剩房間光
    /// - 打氣石：打氣石與氣泡、氣升流、水質的打氣
    /// 庫存改變（購買、讀檔）時立即套用。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-150)]
    public sealed class EquipmentController : MonoBehaviour
    {
        [SerializeField] private AquariumGame game;
        [SerializeField] private WaterQuality quality;
        [SerializeField] private AquariumDayCycle dayCycle;
        [Tooltip("過濾器的出水口（含出水管與過濾器本體、出水水流）")]
        [SerializeField] private WaterFlowSource filterOutlet;
        [Tooltip("打氣石（含外觀與氣升流）；氣泡由它發出，停用時不再產生新氣泡")]
        [SerializeField] private WaterFlowSource airStone;

        [Header("等級（索引 = 等級 − 1）")]
        [Tooltip("過濾器的出水流速（公尺／秒）")]
        [SerializeField] private float[] filterSpeed = { 0.12f, 0.18f };
        [Tooltip("過濾器的過濾強度（水質模型，0～1）")]
        [SerializeField] private float[] filterStrength = { 0.55f, 1f };
        [Tooltip("燈具的亮度倍率（燈光、外殼、水質光照）")]
        [SerializeField] private float[] lampScale = { 1f, 1.35f };

        private bool subscribed;

        public int FilterTier { get; private set; }
        public int LightTier { get; private set; }
        public bool HasAirStone { get; private set; }

        public void Configure(AquariumGame aquariumGame, WaterQuality waterQuality, AquariumDayCycle cycle,
            WaterFlowSource filter, WaterFlowSource stone)
        {
            game = aquariumGame;
            quality = waterQuality;
            dayCycle = cycle;
            filterOutlet = filter;
            airStone = stone;
        }

        private void OnEnable() => Bind();

        /// <summary>訂閱庫存並套用一次（編輯模式的驗證也直接呼叫）。</summary>
        public void Bind()
        {
            if (game == null) return;
            if (!subscribed)
            {
                game.Inventory.Changed += OnInventoryChanged;
                subscribed = true;
            }
            Apply();
        }

        private void OnDisable()
        {
            if (subscribed && game != null) game.Inventory.Changed -= OnInventoryChanged;
            subscribed = false;
        }

        private void OnInventoryChanged(string id, int count)
        {
            if (game.Catalog != null && game.Catalog.TryGet(id, out var product) && product.Category == ProductCategory.Equipment) Apply();
        }

        /// <summary>依目前安裝的設備更新場景與水質（驗證也直接呼叫）。</summary>
        public void Apply()
        {
            if (game == null) return;
            var filter = ShopTransaction.InstalledOfKind(game.Catalog, EquipmentKind.Filter, game.Inventory);
            var light = ShopTransaction.InstalledOfKind(game.Catalog, EquipmentKind.Light, game.Inventory);
            var stone = ShopTransaction.InstalledOfKind(game.Catalog, EquipmentKind.AirStone, game.Inventory);
            FilterTier = filter != null ? filter.EquipmentTier : 0;
            LightTier = light != null ? light.EquipmentTier : 0;
            HasAirStone = stone != null;

            if (filterOutlet != null)
            {
                filterOutlet.gameObject.SetActive(FilterTier > 0);
                if (FilterTier > 0) filterOutlet.SetSpeed(Tier(filterSpeed, FilterTier));
            }
            if (airStone != null) airStone.gameObject.SetActive(HasAirStone);
            var lamp = LightTier > 0 ? Tier(lampScale, LightTier) : 0f;
            if (dayCycle != null) dayCycle.LampScale = lamp;
            if (quality != null)
            {
                quality.Filtration = FilterTier > 0 ? Tier(filterStrength, FilterTier) : 0f;
                quality.Aeration = HasAirStone ? 1f : 0f;
                // 沒有燈具時藻類只靠房間的微弱光線。
                quality.LightScale = LightTier > 0 ? lamp : 0.1f;
            }
        }

        private static float Tier(float[] values, int tier) =>
            values == null || values.Length == 0 ? 1f : values[Mathf.Clamp(tier - 1, 0, values.Length - 1)];
    }
}

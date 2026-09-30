using Aquarium.Simulation;
using Aquarium.Water;
using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>
    /// 耗材與維護動作（AQ-115）：使用耗材時從庫存扣一次，效果都走 <see cref="WaterQuality"/> 的 API。
    /// - 飼料：餵一份（效果強度 = 份數，1 = 一天的食量），水面撒下飼料
    /// - 活性碳：之後幾天持續吸附單寧
    /// - 除藻劑：殺死大部分藻類
    /// - 換水、刷玻璃：不需要耗材
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MaintenanceActions : MonoBehaviour
    {
        [SerializeField] private AquariumGame game;
        [SerializeField] private WaterQuality quality;
        [SerializeField] private FoodFlakes flakes;
        [Tooltip("每次換水的比例")]
        [Range(0.05f, 0.9f)] [SerializeField] private float waterChangeFraction = 0.3f;
        [Tooltip("每餵一份撒下的飼料片數")]
        [Range(4, 64)] [SerializeField] private int flakesPerPortion = 20;

        public float WaterChangeFraction => waterChangeFraction;
        public WaterQuality Quality => quality;

        public void Configure(AquariumGame aquariumGame, WaterQuality waterQuality, FoodFlakes foodFlakes)
        {
            game = aquariumGame;
            quality = waterQuality;
            flakes = foodFlakes;
        }

        /// <summary>使用一次耗材；回傳顯示給玩家的結果。沒有庫存時不做任何事。</summary>
        public string Use(ProductDefinition product)
        {
            if (product == null || product.Category != ProductCategory.Consumable || game == null || quality == null) return "無法使用";
            if (!game.Inventory.TryRemove(product.Id, 1)) return $"沒有{product.DisplayName}，請到商店購買";
            var strength = product.EffectStrength;
            switch (product.Consumable)
            {
                case ConsumableKind.FishFood:
                    quality.Feed(strength);
                    if (flakes != null && TryGetTankCenter(out var center))
                        flakes.Emit(center, Mathf.Max(1, Mathf.RoundToInt(flakesPerPortion * strength)));
                    return "餵食：魚吃飽了（餵太多會讓水變混濁）";
                case ConsumableKind.ActivatedCarbon:
                    quality.AddCarbon(strength);
                    return $"放入活性碳：之後約 {96f * strength / 24f:F1} 天持續吸附單寧";
                case ConsumableKind.AlgaeRemover:
                    quality.RemoveAlgae(strength);
                    return "使用除藻劑：藻類減少";
                default:
                    return "無法使用";
            }
        }

        public string ChangeWater()
        {
            if (quality == null) return "無法換水";
            quality.ChangeWater(waterChangeFraction);
            return $"換水 {waterChangeFraction:P0}：濁度、藻類、單寧與養分依比例下降";
        }

        public string ScrubGlass()
        {
            if (quality == null) return "無法刷玻璃";
            quality.ScrubGlass();
            return "刷玻璃：藻斑與藻膜清除";
        }

        /// <summary>飼料撒在缸的前半部中央附近（從正面看得到）。</summary>
        private static bool TryGetTankCenter(out Vector3 center)
        {
            if (!WaterBody.TryGetActive(out var water))
            {
                center = default;
                return false;
            }
            center = new Vector3(water.center.x + water.extents.x * 0.15f, water.max.y, water.center.z - water.extents.z * 0.3f);
            return true;
        }
    }
}

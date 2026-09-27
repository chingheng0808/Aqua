using System.Collections.Generic;
using Aquarium.Plants;
using UnityEngine;

namespace Aquarium.Aquascape
{
    /// <summary>
    /// 造景模式調色盤的內容（AQ-63）：可放置的造景物與可種植的水草，順序即調色盤順序。
    /// 階段 8 的商店可改為依玩家擁有的商品過濾。
    /// </summary>
    [CreateAssetMenu(fileName = "AquascapeCatalog", menuName = "Aquarium/Aquascape Catalog")]
    public sealed class AquascapeCatalog : ScriptableObject
    {
        [SerializeField] private List<HardscapeProfile> hardscape = new List<HardscapeProfile>();
        [SerializeField] private List<PlantProfile> plants = new List<PlantProfile>();

        public IReadOnlyList<HardscapeProfile> Hardscape => hardscape;
        public IReadOnlyList<PlantProfile> Plants => plants;
    }
}

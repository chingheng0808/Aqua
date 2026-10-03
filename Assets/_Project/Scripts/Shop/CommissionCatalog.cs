using System.Collections.Generic;
using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>委託清單（AQ-128），順序即顯示順序。</summary>
    [CreateAssetMenu(fileName = "CommissionCatalog", menuName = "Aquarium/Commission Catalog")]
    public sealed class CommissionCatalog : ScriptableObject
    {
        [SerializeField] private List<CommissionDefinition> commissions = new List<CommissionDefinition>();

        public IReadOnlyList<CommissionDefinition> Commissions => commissions;

        public void SetCommissions(IEnumerable<CommissionDefinition> items)
        {
            commissions.Clear();
            commissions.AddRange(items);
        }

        public bool TryGet(string id, out CommissionDefinition commission)
        {
            foreach (var item in commissions)
                if (item != null && item.Id == id)
                {
                    commission = item;
                    return true;
                }
            commission = null;
            return false;
        }
    }
}

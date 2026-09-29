using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>經濟參數（AQ-107）：起始金錢等，平衡在 AQ-117 調整。</summary>
    [CreateAssetMenu(fileName = "EconomySettings", menuName = "Aquarium/Economy Settings")]
    public sealed class EconomySettings : ScriptableObject
    {
        [Tooltip("新遊戲（或清除存檔後）的起始金錢")]
        [Min(0)] [SerializeField] private int startingMoney = 5000;

        public int StartingMoney => Mathf.Max(0, startingMoney);

        private void OnValidate() => startingMoney = StartingMoney;
    }
}

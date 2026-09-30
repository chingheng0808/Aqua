using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>經濟參數（AQ-107）：起始金錢等，平衡在 AQ-117 調整。</summary>
    [CreateAssetMenu(fileName = "EconomySettings", menuName = "Aquarium/Economy Settings")]
    public sealed class EconomySettings : ScriptableObject
    {
        [Tooltip("新遊戲（或清除存檔後）的起始金錢")]
        [Min(0)] [SerializeField] private int startingMoney = 5000;

        [Tooltip("新遊戲附贈的商品（例如一盞標準水族燈），數量以商品的單位計")]
        [SerializeField] private StartingItem[] startingItems = new StartingItem[0];

        [System.Serializable]
        public struct StartingItem
        {
            public ProductDefinition product;
            [Min(1)] public int count;
        }

        public int StartingMoney => Mathf.Max(0, startingMoney);
        public StartingItem[] StartingItems => startingItems;

        private void OnValidate() => startingMoney = StartingMoney;
    }
}

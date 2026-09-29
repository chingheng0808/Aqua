using System;

namespace Aquarium.Shop
{
    /// <summary>
    /// 玩家的金錢（AQ-107）。純 C# 資料，不依賴場景；金額永遠不為負。
    /// </summary>
    public sealed class PlayerWallet
    {
        public int Money { get; private set; }

        /// <summary>金額變動後觸發，參數為新的金額。</summary>
        public event Action<int> Changed;

        public PlayerWallet(int startingMoney) => Money = Math.Max(0, startingMoney);

        public bool CanAfford(int amount) => amount >= 0 && Money >= amount;

        /// <summary>扣款；餘額不足時不扣並回傳 false。</summary>
        public bool TrySpend(int amount)
        {
            if (amount < 0 || Money < amount) return false;
            if (amount == 0) return true;
            Money -= amount;
            Changed?.Invoke(Money);
            return true;
        }

        public void Add(int amount)
        {
            if (amount <= 0) return;
            Money = amount > int.MaxValue - Money ? int.MaxValue : Money + amount;
            Changed?.Invoke(Money);
        }

        /// <summary>直接設定金額（讀檔用）。</summary>
        public void Set(int amount)
        {
            amount = Math.Max(0, amount);
            if (amount == Money) return;
            Money = amount;
            Changed?.Invoke(Money);
        }
    }
}

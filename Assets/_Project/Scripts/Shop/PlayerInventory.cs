using System;
using System.Collections.Generic;

namespace Aquarium.Shop
{
    /// <summary>
    /// 玩家擁有的商品（AQ-107），以商品 id 記錄數量。數量的意義依分類而定：
    /// 活體 = 缸中的條數、水草 = 還能種的株數、造景材料 = 還能擺的件數、設備 = 1 表示已安裝、耗材 = 剩餘使用次數。
    /// 純 C# 資料，不依賴場景；數量為 0 的項目不保留。
    /// </summary>
    public sealed class PlayerInventory
    {
        private readonly Dictionary<string, int> counts = new Dictionary<string, int>();

        /// <summary>數量變動後觸發，參數為商品 id 與新的數量。</summary>
        public event Action<string, int> Changed;

        public int Count(string id) => id != null && counts.TryGetValue(id, out var n) ? n : 0;

        public bool Has(string id) => Count(id) > 0;

        /// <summary>目前擁有的所有項目（id → 數量），存檔用。</summary>
        public IReadOnlyDictionary<string, int> Items => counts;

        public void Add(string id, int amount)
        {
            if (string.IsNullOrEmpty(id) || amount <= 0) return;
            var current = Count(id);
            SetCount(id, amount > int.MaxValue - current ? int.MaxValue : current + amount);
        }

        /// <summary>扣除數量；不足時不扣並回傳 false。</summary>
        public bool TryRemove(string id, int amount)
        {
            if (string.IsNullOrEmpty(id) || amount < 0) return false;
            var current = Count(id);
            if (current < amount) return false;
            if (amount > 0) SetCount(id, current - amount);
            return true;
        }

        public void SetCount(string id, int amount)
        {
            if (string.IsNullOrEmpty(id)) return;
            amount = Math.Max(0, amount);
            if (amount == Count(id)) return;
            if (amount == 0) counts.Remove(id);
            else counts[id] = amount;
            Changed?.Invoke(id, amount);
        }

        /// <summary>清空（讀檔前用）；每個被移除的項目各觸發一次 Changed。</summary>
        public void Clear()
        {
            if (counts.Count == 0) return;
            var ids = new List<string>(counts.Keys);
            foreach (var id in ids) SetCount(id, 0);
        }
    }
}

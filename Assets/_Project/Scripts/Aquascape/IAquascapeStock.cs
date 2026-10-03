using System;
using UnityEngine;

namespace Aquarium.Aquascape
{
    /// <summary>
    /// 造景的庫存（AQ-109）：調色盤只顯示擁有的造景物與水草，放置與種植受剩餘數量限制。
    /// 沒有指定庫存（驗收場景）時一切照舊、全部可用。實作在商店（Aquarium.Shop.AquascapeStock）。
    /// </summary>
    public interface IAquascapeStock
    {
        /// <summary>這個造景物或水草是否擁有（出現在調色盤）。</summary>
        bool Owns(ScriptableObject profile);

        /// <summary>還能放幾件或種幾株（擁有數減去缸中已有的數量，不為負）。</summary>
        int Available(ScriptableObject profile);

        /// <summary>
        /// 修剪得到插枝或分株（AQ-133）：增加擁有數；amount 為負時收回（復原修剪），擁有數不低於 0。
        /// </summary>
        void Grant(ScriptableObject profile, int amount);

        /// <summary>擁有的內容改變（例如買了新的商品）。</summary>
        event Action Changed;
    }
}

using Aquarium.Fish;
using Aquarium.Plants;
using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>委託的條件種類（AQ-128）。</summary>
    public enum CommissionKind
    {
        /// <summary>水質分項維持在 threshold 以上 durationHours 遊戲小時。</summary>
        KeepWaterScore,
        /// <summary>健康分項維持在 threshold 以上 durationHours 遊戲小時。</summary>
        KeepHealthScore,
        /// <summary>總分維持在 threshold 以上 durationHours 遊戲小時。</summary>
        KeepTotalScore,
        /// <summary>缸中至少 count 條指定物種的魚。</summary>
        SchoolSize,
        /// <summary>缸中至少 count 株指定水草。</summary>
        PlantCount,
        /// <summary>完成 count 次指定的維護動作（WaterQuality.ActionApplied 的名稱）。</summary>
        Maintenance,
    }

    /// <summary>
    /// 一個委託（AQ-128）：條件、期限、描述與金錢獎勵。id 是存檔的對應鍵，發布後不要改。
    /// </summary>
    [CreateAssetMenu(fileName = "Commission", menuName = "Aquarium/Commission")]
    public sealed class CommissionDefinition : ScriptableObject
    {
        [Tooltip("存檔的對應鍵，例如 commission.clear_water；發布後不要改")]
        [SerializeField] private string id;
        [SerializeField] private string title;
        [TextArea] [SerializeField] private string description;
        [SerializeField] private CommissionKind kind;
        [Tooltip("分數類條件的門檻（0～100）")]
        [Range(0f, 100f)] [SerializeField] private float threshold = 80f;
        [Tooltip("分數類條件要連續維持的遊戲小時；中斷就重新計算")]
        [Min(0f)] [SerializeField] private float durationHours = 24f;
        [Tooltip("數量類條件的數量（魚、水草、維護次數）")]
        [Min(1)] [SerializeField] private int count = 1;
        [SerializeField] private FishProfile fish;
        [SerializeField] private PlantProfile plant;
        [Tooltip("維護動作的名稱：feed、water、algae、carbon、glass")]
        [SerializeField] private string action;
        [Tooltip("期限（遊戲小時，從委託出現時起算）；0 = 沒有期限")]
        [Min(0f)] [SerializeField] private float deadlineHours;
        [Min(0)] [SerializeField] private int reward = 200;

        public string Id => id;
        public string Title => title;
        public string Description => description;
        public CommissionKind Kind => kind;
        public float Threshold => threshold;
        public float DurationHours => durationHours;
        public int Count => count;
        public FishProfile Fish => fish;
        public PlantProfile Plant => plant;
        public string Action => action;
        public float DeadlineHours => deadlineHours;
        public int Reward => reward;

        /// <summary>產生器與驗證用：一次設定所有欄位。</summary>
        public void Configure(string commissionId, string displayTitle, string text, CommissionKind conditionKind, int rewardMoney,
            float scoreThreshold = 80f, float hours = 24f, int amount = 1, FishProfile fishProfile = null, PlantProfile plantProfile = null,
            string maintenanceAction = null, float deadline = 0f)
        {
            id = commissionId;
            title = displayTitle;
            description = text;
            kind = conditionKind;
            reward = rewardMoney;
            threshold = scoreThreshold;
            durationHours = hours;
            count = amount;
            fish = fishProfile;
            plant = plantProfile;
            action = maintenanceAction;
            deadlineHours = deadline;
        }

        /// <summary>分數類條件（維持一段時間）。</summary>
        public bool IsTimed => kind == CommissionKind.KeepWaterScore || kind == CommissionKind.KeepHealthScore || kind == CommissionKind.KeepTotalScore;
    }
}

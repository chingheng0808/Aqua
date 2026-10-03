using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 把一條魚登記到 <see cref="FishSchool"/>。
    /// 本身不含任何行為：steering 由 School 集中計算，移動與擺尾由 <see cref="FishMotor"/> 執行。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(FishMotor))]
    public sealed class FishAgent : MonoBehaviour
    {
        [Tooltip("留空則在啟用時自動尋找場景中的 FishSchool")]
        [SerializeField] private FishSchool school;

        [Tooltip("決定這條魚的目標選點與航向雜訊，讓同種魚不會同步游動")]
        [SerializeField] private int seed = 1;

        /// <summary>在 FishSchool 陣列中的槽位，未註冊時為 -1。</summary>
        public int Index { get; internal set; } = -1;

        public bool IsRegistered => Index >= 0;

        /// <summary>目前指定的管理器，尚未指定時為 null。</summary>
        internal FishSchool School => school;
        public int Seed => seed;
        public FishMotor Motor => motor != null ? motor : motor = GetComponent<FishMotor>();
        public FishProfile Profile => Motor != null ? Motor.Profile : null;

        /// <summary>入缸時的累計遊戲小時（AQ-127）；NaN 代表開缸時就在（場景原有的示範魚）。</summary>
        public double EnteredAtHours { get; set; } = double.NaN;

        /// <summary>暱稱的最大字數（AQ-126）。</summary>
        public const int MaxNicknameLength = 12;

        /// <summary>個體 ID（AQ-126）：存讀檔後不變，用來辨識同一條魚；空字串代表還沒發放（以 <see cref="EnsureId"/> 取得）。</summary>
        public string IndividualId { get; set; } = string.Empty;

        /// <summary>玩家取的暱稱（AQ-126）；空字串代表沒有命名。</summary>
        public string Nickname { get; private set; } = string.Empty;

        /// <summary>沒有個體 ID 時發放一個新的（購買、舊存檔、場景原有的示範魚），回傳 ID。</summary>
        public string EnsureId()
        {
            if (string.IsNullOrEmpty(IndividualId)) IndividualId = NewId();
            return IndividualId;
        }

        /// <summary>新的個體 ID：f- 加 10 碼十六進位，與其他魚重複的機率可忽略。</summary>
        public static string NewId() => "f-" + System.Guid.NewGuid().ToString("N").Substring(0, 10);

        /// <summary>設定暱稱：去掉前後空白與控制字元、最多 <see cref="MaxNicknameLength"/> 字；空白則取消命名。回傳實際的暱稱。</summary>
        public string SetNickname(string value)
        {
            var sanitized = SanitizeNickname(value);
            if (sanitized == Nickname) return Nickname;
            Nickname = sanitized;
            NicknameChanged?.Invoke(this);
            return Nickname;
        }

        /// <summary>任何一條魚的暱稱改變時觸發（存檔標記有變動）。</summary>
        public static event System.Action<FishAgent> NicknameChanged;

        public static string SanitizeNickname(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var builder = new System.Text.StringBuilder(value.Length);
            foreach (var c in value)
                if (!char.IsControl(c)) builder.Append(c);
            var text = builder.ToString().Trim();
            // 以文字元素計算長度，避免把組合字或 emoji 切成一半。
            var elements = System.Globalization.StringInfo.GetTextElementEnumerator(text);
            var result = new System.Text.StringBuilder();
            var count = 0;
            while (elements.MoveNext() && count < MaxNicknameLength)
            {
                result.Append(elements.GetTextElement());
                count++;
            }
            return result.ToString().Trim();
        }

        private FishMotor motor;

        public void Configure(FishSchool targetSchool, int randomSeed)
        {
            school = targetSchool;
            seed = randomSeed;
        }

        private void OnEnable()
        {
            if (school == null) school = FishSchool.Active;
            if (school == null)
            {
                Debug.LogWarning($"[Aquarium] {name} 找不到 FishSchool，將以單魚模式游動。", this);
                return;
            }
            school.Register(this);
        }

        private void OnDrawGizmosSelected()
        {
            if (school != null && Index >= 0) school.DrawFishGizmos(Index);
        }

        private void OnDisable()
        {
            if (school != null) school.Unregister(this);
            Index = -1;
            // 解除外部導航，單魚模式下才會恢復 Inspector 設定的漂移行為。
            if (Motor != null) Motor.ClearSteering();
        }
    }
}

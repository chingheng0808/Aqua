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

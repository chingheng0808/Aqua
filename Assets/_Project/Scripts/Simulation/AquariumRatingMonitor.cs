using System;
using UnityEngine;

namespace Aquarium.Simulation
{
    /// <summary>
    /// 目前水族箱的評分（AQ-129）：每隔 interval 秒（實際時間）從 <see cref="WaterQuality"/> 收集狀態重算一次，
    /// 供維護面板顯示，之後的委託與獎勵也讀這裡。只讀取狀態，不改變水質、庫存或魚群。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AquariumRatingMonitor : MonoBehaviour
    {
        [SerializeField] private AquariumRatingProfile profile;
        [SerializeField] private WaterQuality quality;
        [Tooltip("重算間隔（實際秒數）")]
        [Min(0.1f)] [SerializeField] private float interval = 1f;

        private float nextUpdate;

        /// <summary>場景中啟用的評分；沒有時為 null。</summary>
        public static AquariumRatingMonitor Active { get; private set; }

        public AquariumRatingProfile Profile => profile;
        public AquariumRatingResult Current { get; private set; }
        public bool HasResult { get; private set; }

        /// <summary>重算後觸發。</summary>
        public event Action<AquariumRatingResult> Updated;

        public void Configure(AquariumRatingProfile ratingProfile, WaterQuality waterQuality)
        {
            profile = ratingProfile;
            quality = waterQuality;
        }

        private void OnEnable() => Active = this;

        private void OnDisable()
        {
            if (Active == this) Active = null;
        }

        private void Update()
        {
            if (Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + interval;
            Refresh();
        }

        /// <summary>立即重算（UI 開啟時與驗證用）。</summary>
        public AquariumRatingResult Refresh()
        {
            if (profile == null || quality == null) return Current;
            Current = AquariumRating.Evaluate(quality.GatherRatingInputs(), profile);
            HasResult = true;
            Updated?.Invoke(Current);
            return Current;
        }
    }
}

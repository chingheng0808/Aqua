using System;
using System.Collections.Generic;
using Aquarium.Plants;
using Aquarium.Simulation;
using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>
    /// 委託（AQ-128）：依遊戲時間追蹤 <see cref="CommissionCatalog"/> 中每個委託的進度，完成時提示，玩家領取後以 PlayerWallet.Add 發放獎勵。
    /// 分數類委託讀 <see cref="AquariumRatingMonitor"/>，條件中斷就重新計時；數量類看缸中實際的魚與水草；維護類計數 WaterQuality 的動作事件。
    /// 每個委託只能領取一次；進度、完成、已領與期限都存在遊戲存檔中。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CommissionBoard : MonoBehaviour
    {
        /// <summary>一個委託的進度（存檔用）。</summary>
        [Serializable]
        public sealed class CommissionState
        {
            public string id;
            /// <summary>分數類為已連續維持的遊戲小時；數量類為目前數量；維護類為已完成次數。</summary>
            public float progress;
            public bool completed;
            public bool claimed;
            public bool expired;
            /// <summary>委託出現時的累計遊戲小時（期限由此起算）。</summary>
            public double startedAt;
        }

        [SerializeField] private CommissionCatalog catalog;
        [SerializeField] private AquariumGame game;
        [SerializeField] private WaterQuality quality;
        [SerializeField] private AquariumRatingMonitor rating;
        [SerializeField] private PlantField plants;

        private readonly List<CommissionState> states = new List<CommissionState>();
        private double lastHours = -1.0;
        private float nextCheck;
        private bool subscribed;

        /// <summary>場景中啟用的委託；沒有時為 null。</summary>
        public static CommissionBoard Active { get; private set; }

        public CommissionCatalog Catalog => catalog;

        /// <summary>進度、完成或領取改變時觸發（UI 更新、存檔）。</summary>
        public event Action Changed;

        public void Configure(CommissionCatalog commissions, AquariumGame aquariumGame, WaterQuality waterQuality,
            AquariumRatingMonitor ratingMonitor, PlantField plantField)
        {
            catalog = commissions;
            game = aquariumGame;
            quality = waterQuality;
            rating = ratingMonitor;
            plants = plantField;
            Subscribe();
        }

        private void OnEnable()
        {
            Active = this;
            Subscribe();
        }

        private void OnDisable()
        {
            if (Active == this) Active = null;
            if (quality != null && subscribed) quality.ActionApplied -= OnAction;
            subscribed = false;
        }

        // 編輯模式的驗證不會呼叫 OnEnable，Configure 時也訂閱。
        private void Subscribe()
        {
            if (subscribed || quality == null) return;
            quality.ActionApplied += OnAction;
            subscribed = true;
        }

        private double Now => quality != null ? quality.ElapsedHours : 0.0;

        /// <summary>一個委託的進度；第一次取用時建立（期限從此刻起算）。</summary>
        public CommissionState StateOf(CommissionDefinition commission)
        {
            foreach (var state in states)
                if (state.id == commission.Id) return state;
            var created = new CommissionState { id = commission.Id, startedAt = Now };
            states.Add(created);
            return created;
        }

        private void Update()
        {
            if (quality == null) return;
            var now = quality.ElapsedHours;
            if (lastHours < 0.0 || now < lastHours) lastHours = now;
            var hours = (float)(now - lastHours);
            // 遊戲時間以水質的固定步長（15 分鐘）前進，1 倍速時很久才動一次；數量類與期限每秒照樣檢查。
            if (hours <= 0f && Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 1f;
            lastHours = now;
            Advance(hours, rating != null ? rating.Refresh() : default);
        }

        /// <summary>前進 hours 個遊戲小時，以 result 判斷分數類條件（驗證以固定步長直接呼叫）。</summary>
        public void Advance(float hours, in AquariumRatingResult result)
        {
            if (catalog == null) return;
            var changed = false;
            foreach (var commission in catalog.Commissions)
            {
                if (commission == null) continue;
                var state = StateOf(commission);
                if (state.completed || state.expired) continue;
                if (commission.DeadlineHours > 0f && Now - state.startedAt > commission.DeadlineHours)
                {
                    state.expired = true;
                    changed = true;
                    continue;
                }
                var before = state.progress;
                switch (commission.Kind)
                {
                    case CommissionKind.KeepWaterScore:
                    case CommissionKind.KeepHealthScore:
                    case CommissionKind.KeepTotalScore:
                        state.progress = Score(commission.Kind, result) >= commission.Threshold ? state.progress + hours : 0f;
                        if (state.progress >= commission.DurationHours) Complete(commission, state);
                        break;
                    case CommissionKind.SchoolSize:
                        state.progress = game != null && game.Spawner != null ? game.Spawner.CountOf(commission.Fish) : 0;
                        if (state.progress >= commission.Count) Complete(commission, state);
                        break;
                    case CommissionKind.PlantCount:
                        state.progress = PlantCountOf(commission.Plant);
                        if (state.progress >= commission.Count) Complete(commission, state);
                        break;
                }
                changed |= state.completed || !Mathf.Approximately(before, state.progress);
            }
            if (changed) Changed?.Invoke();
        }

        private static float Score(CommissionKind kind, in AquariumRatingResult result) => kind switch
        {
            CommissionKind.KeepWaterScore => result.Water.Score,
            CommissionKind.KeepHealthScore => result.Health.Counted ? result.Health.Score : 0f,
            _ => result.Total,
        };

        private int PlantCountOf(PlantProfile plant)
        {
            if (plants == null || plant == null) return 0;
            for (var i = 0; i < plants.Species.Count; i++)
                if (plants.Species[i] == plant) return plants.CountOf(i);
            return 0;
        }

        private void OnAction(string action)
        {
            if (catalog == null) return;
            var changed = false;
            foreach (var commission in catalog.Commissions)
            {
                if (commission == null || commission.Kind != CommissionKind.Maintenance || commission.Action != action) continue;
                var state = StateOf(commission);
                if (state.completed || state.expired) continue;
                state.progress += 1f;
                if (state.progress >= commission.Count) Complete(commission, state);
                changed = true;
            }
            if (changed) Changed?.Invoke();
        }

        private void Complete(CommissionDefinition commission, CommissionState state)
        {
            if (state.completed) return;
            state.completed = true;
            if (game != null) game.Notify($"委託完成：{commission.Title}。到委託面板領取 {commission.Reward} 元");
        }

        /// <summary>領取獎勵：只有完成且還沒領過時才發放，回傳是否發放。</summary>
        public bool Claim(CommissionDefinition commission)
        {
            if (commission == null || game == null) return false;
            var state = StateOf(commission);
            if (!state.completed || state.claimed) return false;
            state.claimed = true;
            game.Wallet.Add(commission.Reward);
            Changed?.Invoke();
            return true;
        }

        /// <summary>存檔用：目前所有委託進度的複本。</summary>
        public List<CommissionState> Capture()
        {
            var copy = new List<CommissionState>();
            foreach (var state in states)
                copy.Add(new CommissionState
                {
                    id = state.id, progress = state.progress, completed = state.completed,
                    claimed = state.claimed, expired = state.expired, startedAt = state.startedAt,
                });
            return copy;
        }

        /// <summary>讀檔：以存檔取代進度；目錄中已不存在的委託略過。</summary>
        public void Restore(List<CommissionState> saved)
        {
            states.Clear();
            lastHours = -1.0;
            if (saved != null)
                foreach (var state in saved)
                    if (state != null && catalog != null && catalog.TryGet(state.id, out _))
                        states.Add(state);
            Changed?.Invoke();
        }
    }
}

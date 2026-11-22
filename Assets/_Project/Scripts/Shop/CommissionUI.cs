using System.Collections.Generic;
using Aquarium.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Aquarium.Shop
{
    /// <summary>
    /// 委託面板（AQ-128）：與商店 UI 共用同一份 UIDocument 與樣式，在畫面左側列出委託、進度、期限與獎勵，完成後可以領取。
    /// J 鍵（Viewing map 的 ToggleCommissions）或右上角按鈕開關。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(120)]
    public sealed class CommissionUI : MonoBehaviour
    {
        [SerializeField] private CommissionBoard board;
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private UIDocument document;

        private sealed class Card
        {
            public CommissionDefinition Commission;
            public VisualElement Root;
            public Label Progress;
            public Button Claim;
        }

        private readonly List<Card> cards = new List<Card>();
        private InputAction toggleAction;
        private VisualElement panel;
        private ScrollView list;
        private float nextRefresh;

        public bool IsOpen { get; private set; }

        public void Configure(CommissionBoard commissions, InputActionAsset input, UIDocument uiDocument)
        {
            board = commissions;
            inputActions = input;
            document = uiDocument;
        }

        private void OnEnable()
        {
            if (inputActions != null)
            {
                toggleAction = inputActions.FindAction("Viewing/ToggleCommissions");
                if (toggleAction != null) toggleAction.performed += OnToggle;
            }
            if (board != null) board.Changed += Refresh;
            BuildUI();
            SetOpen(false);
        }

        private void OnDisable()
        {
            if (toggleAction != null) toggleAction.performed -= OnToggle;
            if (board != null) board.Changed -= Refresh;
        }

        private void OnToggle(InputAction.CallbackContext context) => SetOpen(!IsOpen);

        public void SetOpen(bool open)
        {
            IsOpen = open;
            panel?.EnableInClassList("shop-visible", open);
            if (open) Refresh();
        }

        private void Update()
        {
            if (!IsOpen || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.5f;
            Refresh();
        }

        private void BuildUI()
        {
            if (document == null || document.rootVisualElement == null) return;
            var root = document.rootVisualElement;
            panel = root.Q<VisualElement>("comm-panel");
            list = root.Q<ScrollView>("comm-list");
            var open = root.Q<Button>("comm-open");
            if (open != null)
            {
                open.clicked -= ToggleFromButton;
                open.clicked += ToggleFromButton;
            }
            var close = root.Q<Button>("comm-close");
            if (close != null)
            {
                close.clicked -= CloseFromButton;
                close.clicked += CloseFromButton;
            }
            cards.Clear();
            if (list == null || board == null || board.Catalog == null) return;
            list.Clear();
            foreach (var commission in board.Catalog.Commissions)
            {
                if (commission == null) continue;
                var card = new Card { Commission = commission, Root = new VisualElement() };
                card.Root.AddToClassList("comm-card");
                var titleRow = new VisualElement();
                titleRow.AddToClassList("comm-title-row");
                var title = new Label(commission.Title);
                title.AddToClassList("comm-title");
                var reward = new Label($"{commission.Reward} 元");
                reward.AddToClassList("comm-reward");
                titleRow.Add(title);
                titleRow.Add(reward);
                card.Root.Add(titleRow);
                var text = new Label(commission.Description);
                text.AddToClassList("comm-text");
                card.Root.Add(text);
                card.Progress = new Label();
                card.Progress.AddToClassList("comm-progress");
                card.Root.Add(card.Progress);
                var target = commission;
                card.Claim = new Button(() => Claim(target)) { text = "領取獎勵" };
                card.Claim.AddToClassList("shop-buy");
                card.Claim.AddToClassList("shop-primary");
                card.Root.Add(card.Claim);
                list.Add(card.Root);
                cards.Add(card);
            }
            Refresh();
        }

        private void ToggleFromButton() => SetOpen(!IsOpen);
        private void CloseFromButton() => SetOpen(false);

        /// <summary>領取獎勵（按鈕與驗證共用）。</summary>
        public bool Claim(CommissionDefinition commission)
        {
            var claimed = board != null && board.Claim(commission);
            Refresh();
            return claimed;
        }

        /// <summary>委託的進度說明（UI 與驗證共用）。</summary>
        public static string Describe(CommissionDefinition commission, CommissionBoard.CommissionState state, double now, in AquariumRatingResult rating)
        {
            if (state.claimed) return "已領取";
            if (state.expired) return "已逾期";
            if (state.completed) return "已完成，可以領取";
            string progress;
            switch (commission.Kind)
            {
                case CommissionKind.KeepWaterScore:
                case CommissionKind.KeepHealthScore:
                case CommissionKind.KeepTotalScore:
                    var score = commission.Kind == CommissionKind.KeepWaterScore ? rating.Water.Score
                        : commission.Kind == CommissionKind.KeepHealthScore ? rating.Health.Score : rating.Total;
                    progress = $"已維持 {state.progress:F0}／{commission.DurationHours:F0} 小時（目前 {score:F0} 分，需要 {commission.Threshold:F0} 分以上）";
                    break;
                case CommissionKind.SchoolSize:
                    progress = $"{state.progress:F0}／{commission.Count} 條";
                    break;
                case CommissionKind.PlantCount:
                    progress = $"{state.progress:F0}／{commission.Count} 株";
                    break;
                default:
                    progress = $"{state.progress:F0}／{commission.Count} 次";
                    break;
            }
            if (commission.DeadlineHours > 0f)
                progress += $"；剩 {Mathf.Max(0f, (float)(state.startedAt + commission.DeadlineHours - now)):F0} 小時";
            return progress;
        }

        private void Refresh()
        {
            if (board == null) return;
            var monitor = AquariumRatingMonitor.Active;
            var rating = monitor != null && monitor.HasResult ? monitor.Current : default;
            var now = WaterQuality.Active != null ? WaterQuality.Active.ElapsedHours : 0.0;
            foreach (var card in cards)
            {
                var state = board.StateOf(card.Commission);
                card.Progress.text = Describe(card.Commission, state, now, rating);
                var claimable = state.completed && !state.claimed;
                card.Claim.style.display = claimable ? DisplayStyle.Flex : DisplayStyle.None;
                card.Root.EnableInClassList("comm-done", claimable);
                card.Root.EnableInClassList("comm-closed", state.claimed || state.expired);
            }
        }
    }
}

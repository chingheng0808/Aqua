using System.Collections.Generic;
using Aquarium.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Aquarium.Shop
{
    /// <summary>
    /// 維護面板（AQ-115）：與商店 UI 共用同一份 UIDocument 與樣式，右側顯示水質狀態、持有的耗材與維護動作。
    /// M 鍵（Viewing map 的 ToggleMaintenance）或右上角按鈕開關；面板開著時攝影機與時間加速照常可用。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(120)]
    public sealed class MaintenanceUI : MonoBehaviour
    {
        [SerializeField] private AquariumGame game;
        [SerializeField] private MaintenanceActions actions;
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private UIDocument document;

        private readonly List<(ProductDefinition product, Button button)> consumableButtons = new List<(ProductDefinition, Button)>();
        private readonly List<ProductDefinition> consumables = new List<ProductDefinition>();
        private InputAction toggleAction;
        private VisualElement panel;
        private Label message;
        private Button waterButton;
        private Row turbidity, algae, tannin, glass, health, fed;
        private Row ratingHealth, ratingWater, ratingStocking, ratingPlants, ratingLayout;
        private Label ratingTotal;
        private float nextRefresh;

        private sealed class Row
        {
            public VisualElement Fill;
            public Label Value;
            public Label Reason;
        }

        public bool IsOpen { get; private set; }
        public string Message => message != null ? message.text : string.Empty;

        public void Configure(AquariumGame aquariumGame, MaintenanceActions maintenance, InputActionAsset input, UIDocument uiDocument)
        {
            game = aquariumGame;
            actions = maintenance;
            inputActions = input;
            document = uiDocument;
        }

        private void OnEnable()
        {
            if (inputActions != null)
            {
                toggleAction = inputActions.FindAction("Viewing/ToggleMaintenance");
                if (toggleAction != null) toggleAction.performed += OnToggle;
            }
            if (game != null) game.Inventory.Changed += OnInventoryChanged;
            BuildUI();
            SetOpen(false);
        }

        private void OnDisable()
        {
            if (toggleAction != null) toggleAction.performed -= OnToggle;
            if (game != null) game.Inventory.Changed -= OnInventoryChanged;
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
            nextRefresh = Time.unscaledTime + 0.25f;
            Refresh();
        }

        /// <summary>使用耗材（按鈕與驗證共用）。</summary>
        public string Use(ProductDefinition product) => Show(actions != null ? actions.Use(product) : "無法使用");
        public string ChangeWater() => Show(actions != null ? actions.ChangeWater() : "無法換水");
        public string ScrubGlass() => Show(actions != null ? actions.ScrubGlass() : "無法刷玻璃");

        private string Show(string text)
        {
            if (message != null) message.text = text;
            Refresh();
            return text;
        }

        private void BuildUI()
        {
            if (document == null || document.rootVisualElement == null) return;
            var root = document.rootVisualElement;
            panel = root.Q<VisualElement>("maint-panel");
            message = root.Q<Label>("maint-message");
            var open = root.Q<Button>("maint-open");
            if (open != null)
            {
                open.clicked -= ToggleFromButton;
                open.clicked += ToggleFromButton;
            }
            var close = root.Q<Button>("maint-close");
            if (close != null)
            {
                close.clicked -= CloseFromButton;
                close.clicked += CloseFromButton;
            }
            waterButton = root.Q<Button>("maint-water");
            if (waterButton != null)
            {
                waterButton.clicked -= ChangeWaterFromButton;
                waterButton.clicked += ChangeWaterFromButton;
                if (actions != null) waterButton.text = $"換水 {actions.WaterChangeFraction:P0}";
            }
            var glassButton = root.Q<Button>("maint-glass");
            if (glassButton != null)
            {
                glassButton.clicked -= ScrubFromButton;
                glassButton.clicked += ScrubFromButton;
            }

            ratingTotal = root.Q<Label>("maint-rating-total");
            var rating = root.Q<VisualElement>("maint-rating");
            if (rating != null)
            {
                rating.Clear();
                ratingHealth = AddRow(rating, "魚的健康", true);
                ratingWater = AddRow(rating, "水質", true);
                ratingStocking = AddRow(rating, "飼養數量", true);
                ratingPlants = AddRow(rating, "水草", true);
                ratingLayout = AddRow(rating, "造景", true);
            }

            var status = root.Q<VisualElement>("maint-status");
            if (status != null)
            {
                status.Clear();
                turbidity = AddRow(status, "濁度");
                algae = AddRow(status, "藻類");
                tannin = AddRow(status, "單寧");
                glass = AddRow(status, "玻璃髒污");
                health = AddRow(status, "魚的健康");
                fed = AddRow(status, "上次餵食");
            }

            var list = root.Q<VisualElement>("maint-consumables");
            consumableButtons.Clear();
            if (list != null && game != null && game.Catalog != null)
            {
                list.Clear();
                game.Catalog.GetByCategory(ProductCategory.Consumable, consumables);
                foreach (var product in consumables)
                {
                    var button = new Button();
                    button.AddToClassList("shop-buy");
                    button.AddToClassList("maint-action");
                    button.clicked += () => Use(product);
                    list.Add(button);
                    consumableButtons.Add((product, button));
                }
            }
            Refresh();
        }

        private void ToggleFromButton() => SetOpen(!IsOpen);
        private void CloseFromButton() => SetOpen(false);
        private void ChangeWaterFromButton() => ChangeWater();
        private void ScrubFromButton() => ScrubGlass();

        private static Row AddRow(VisualElement parent, string label, bool withReason = false)
        {
            var row = new VisualElement();
            row.AddToClassList("maint-row");
            var name = new Label(label);
            name.AddToClassList("maint-row-label");
            var bar = new VisualElement();
            bar.AddToClassList("maint-bar");
            var fill = new VisualElement();
            fill.AddToClassList("maint-bar-fill");
            bar.Add(fill);
            var value = new Label();
            value.AddToClassList("maint-row-value");
            row.Add(name);
            row.Add(bar);
            row.Add(value);
            parent.Add(row);
            Label reason = null;
            if (withReason)
            {
                reason = new Label();
                reason.AddToClassList("maint-rating-reason");
                parent.Add(reason);
            }
            return new Row { Fill = fill, Value = value, Reason = reason };
        }

        private void OnInventoryChanged(string id, int count) => RefreshConsumables();

        private void Refresh()
        {
            RefreshConsumables();
            RefreshRating();
            var quality = actions != null ? actions.Quality : null;
            if (quality == null) return;
            var s = quality.State;
            // 濁度、藻類、單寧、玻璃越高越差；健康越高越好。
            SetRow(turbidity, s.turbidity, $"{s.turbidity:P0}", s.turbidity > 0.3f);
            SetRow(algae, s.algae, $"{s.algae:P0}", s.algae > 0.35f);
            SetRow(tannin, s.tannin, $"{s.tannin:P0}", s.tannin > 0.5f);
            SetRow(glass, s.glassDirt, $"{s.glassDirt:P0}", s.glassDirt > 0.35f);
            var average = quality.AverageHealth;
            SetRow(health, average, $"{average:P0}", average < 0.6f);
            var hungry = Mathf.Clamp01(s.hoursSinceFed / 48f);
            SetRow(fed, 1f - hungry, $"{s.hoursSinceFed:F0} 小時前", s.hoursSinceFed > 36f);
        }

        private void RefreshConsumables()
        {
            if (game == null) return;
            foreach (var (product, button) in consumableButtons)
            {
                var count = game.Inventory.Count(product.Id);
                button.text = $"{UseVerb(product.Consumable)}（剩 {count} 次）";
                button.SetEnabled(count > 0);
            }
        }

        /// <summary>評分（AQ-129）：總分與各分項；沒有評分元件時顯示「—」。</summary>
        private void RefreshRating()
        {
            var monitor = AquariumRatingMonitor.Active;
            if (monitor == null || !monitor.HasResult)
            {
                if (monitor != null) monitor.Refresh();
                if (monitor == null || !monitor.HasResult)
                {
                    if (ratingTotal != null) ratingTotal.text = "—";
                    return;
                }
            }
            var r = monitor.Current;
            if (ratingTotal != null) ratingTotal.text = $"{r.Total:F0} 分";
            SetRating(ratingHealth, r.Health);
            SetRating(ratingWater, r.Water);
            SetRating(ratingStocking, r.Stocking);
            SetRating(ratingPlants, r.Plants);
            SetRating(ratingLayout, r.Layout);
        }

        private static void SetRating(Row row, in RatingCategory category)
        {
            if (row == null) return;
            SetRow(row, category.Score / 100f, category.Counted ? $"{category.Score:F0}" : "—", category.Counted && category.Score < 60f);
            if (row.Reason != null) row.Reason.text = category.Reason;
        }

        private static string UseVerb(ConsumableKind kind) => kind switch
        {
            ConsumableKind.FishFood => "餵食",
            ConsumableKind.ActivatedCarbon => "放入活性碳",
            _ => "使用除藻劑",
        };

        private static void SetRow(Row row, float value, string text, bool bad)
        {
            if (row == null) return;
            row.Fill.style.width = Length.Percent(Mathf.Clamp01(value) * 100f);
            row.Fill.EnableInClassList("maint-bad", bad);
            row.Value.text = text;
        }
    }
}

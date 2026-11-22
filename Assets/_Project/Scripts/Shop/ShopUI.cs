using System.Collections.Generic;
using Aquarium.Aquascape;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Aquarium.Shop
{
    /// <summary>
    /// 商店 UI（AQ-108）：右上角的金錢與商店按鈕，以及依分類瀏覽、購買的商店面板。
    ///
    /// 輸入：Viewing／Aquascape map 的 ToggleShop（B）開啟商店；開啟時只啟用 Shop map（B、Esc 關閉，Tab 關閉並進入造景模式），
    /// 攝影機、時間加速與敲玻璃都在 Viewing map，因此商店開著時不會觸發。與造景模式互斥：開一個會關另一個。
    /// 與造景 UI 共用 PanelSettings（同一個面板），排序在造景 UI 之上。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(110)]
    public sealed class ShopUI : MonoBehaviour
    {
        public const string ShopMapName = "Shop";

        [SerializeField] private AquariumGame game;
        [SerializeField] private InputActionAsset actions;
        [SerializeField] private UIDocument document;

        private static readonly (ProductCategory category, string label)[] Tabs =
        {
            (ProductCategory.Livestock, "活體"),
            (ProductCategory.Plant, "水草"),
            (ProductCategory.Equipment, "設備"),
            (ProductCategory.Hardscape, "造景材料"),
            (ProductCategory.Consumable, "耗材"),
        };

        private readonly List<ProductDefinition> visible = new List<ProductDefinition>();
        private readonly List<Card> cards = new List<Card>();
        private readonly List<Button> tabButtons = new List<Button>();
        private InputActionMap viewingMap;
        private InputActionMap aquascapeMap;
        private InputActionMap shopMap;
        private AquascapeMode aquascape;
        private VisualElement panel;
        private ScrollView list;
        private Label moneyLabel;
        private Label panelMoneyLabel;
        private Label messageLabel;
        private Label toast;
        private float toastUntil;
        private const float ToastSeconds = 7f;
        private Button openButton;

        private sealed class Card
        {
            public ProductDefinition Product;
            public Label Owned;
            public Button Buy;
            public Button Remove;
            public Label Reason;
            public Label Advice;
            public Label Warning;
        }

        public bool IsOpen { get; private set; }
        public ProductCategory Category { get; private set; } = ProductCategory.Livestock;
        /// <summary>目前分頁的商品數（驗證用）。</summary>
        public int VisibleCount => visible.Count;
        public string Message => messageLabel != null ? messageLabel.text : string.Empty;

        public void Configure(AquariumGame aquariumGame, InputActionAsset inputActions, UIDocument uiDocument)
        {
            game = aquariumGame;
            actions = inputActions;
            document = uiDocument;
        }

        private void OnEnable()
        {
            if (game == null) game = AquariumGame.Current;
            aquascape = AquascapeMode.Current != null ? AquascapeMode.Current : FindAnyObjectByType<AquascapeMode>();
            if (actions != null)
            {
                viewingMap = actions.FindActionMap(AquascapeMode.ViewingMapName, true);
                aquascapeMap = actions.FindActionMap(AquascapeMode.AquascapeMapName, true);
                shopMap = actions.FindActionMap(ShopMapName, true);
                viewingMap.FindAction("ToggleShop", true).performed += OnToggle;
                aquascapeMap.FindAction("ToggleShop", true).performed += OnToggle;
                shopMap.FindAction("ToggleShop", true).performed += OnToggle;
                shopMap.FindAction("Cancel", true).performed += OnCancel;
                shopMap.FindAction("ToggleAquascape", true).performed += OnAquascape;
                // 沒有造景模式管理 map 時自行啟用觀賞 map。
                if (aquascape == null) viewingMap.Enable();
            }
            if (aquascape != null) aquascape.ModeChanged += OnAquascapeChanged;
            if (game != null)
            {
                game.Wallet.Changed += OnMoneyChanged;
                game.Inventory.Changed += OnInventoryChanged;
                game.Notice += ShowToast;
            }
            BuildUI();
            SetOpen(false);
        }

        private void OnDisable()
        {
            if (viewingMap != null)
            {
                viewingMap.FindAction("ToggleShop").performed -= OnToggle;
                aquascapeMap.FindAction("ToggleShop").performed -= OnToggle;
                shopMap.FindAction("ToggleShop").performed -= OnToggle;
                shopMap.FindAction("Cancel").performed -= OnCancel;
                shopMap.FindAction("ToggleAquascape").performed -= OnAquascape;
                if (IsOpen)
                {
                    shopMap.Disable();
                    if (aquascape == null || !aquascape.IsActive) viewingMap.Enable();
                }
            }
            if (aquascape != null) aquascape.ModeChanged -= OnAquascapeChanged;
            if (game != null)
            {
                game.Wallet.Changed -= OnMoneyChanged;
                game.Inventory.Changed -= OnInventoryChanged;
                game.Notice -= ShowToast;
            }
            IsOpen = false;
        }

        /// <summary>畫面上方的提示（AQ-122，例如魚死亡），顯示 ToastSeconds 秒。</summary>
        public void ShowToast(string message)
        {
            if (toast == null) return;
            toast.text = message;
            toast.EnableInClassList("shop-visible", true);
            toastUntil = Time.unscaledTime + ToastSeconds;
        }

        /// <summary>目前顯示中的提示；沒有時為空字串（驗證用）。</summary>
        public string Toast => toast != null && toast.ClassListContains("shop-visible") ? toast.text : string.Empty;

        private void Update()
        {
            if (toast != null && toastUntil > 0f && Time.unscaledTime >= toastUntil)
            {
                toast.EnableInClassList("shop-visible", false);
                toastUntil = 0f;
            }
        }

        private void OnToggle(InputAction.CallbackContext context) => SetOpen(!IsOpen);
        private void OnCancel(InputAction.CallbackContext context) => SetOpen(false);

        private void OnAquascape(InputAction.CallbackContext context)
        {
            SetOpen(false);
            if (aquascape != null) aquascape.SetActive(true);
        }

        private void OnAquascapeChanged(bool active)
        {
            if (active && IsOpen) SetOpen(false);
        }

        /// <summary>開啟或關閉商店。開啟時先離開造景模式，並只啟用 Shop map。</summary>
        public void SetOpen(bool open)
        {
            if (open && aquascape != null && aquascape.IsActive) aquascape.SetActive(false);
            IsOpen = open;
            if (shopMap != null)
            {
                if (open)
                {
                    viewingMap.Disable();
                    aquascapeMap.Disable();
                    shopMap.Enable();
                }
                else
                {
                    shopMap.Disable();
                    // 由造景模式觸發的關閉：造景模式已啟用它自己的 map，不要再打開觀賞 map。
                    if (aquascape == null || !aquascape.IsActive) viewingMap.Enable();
                }
            }
            panel?.EnableInClassList("shop-visible", open);
            openButton?.EnableInClassList("shop-active", open);
            if (open)
            {
                if (messageLabel != null) messageLabel.text = "";
                ShowCategory(Category);
            }
        }

        /// <summary>切換分頁並重建商品卡片。</summary>
        public void ShowCategory(ProductCategory category)
        {
            Category = category;
            for (var i = 0; i < tabButtons.Count; i++) tabButtons[i].EnableInClassList("shop-active", Tabs[i].category == category);
            visible.Clear();
            if (game != null && game.Catalog != null) game.Catalog.GetByCategory(category, visible);
            if (list == null) return;
            list.Clear();
            cards.Clear();
            foreach (var product in visible) list.Add(CreateCard(product));
            RefreshCards();
            list.scrollOffset = Vector2.zero;
        }

        private ProductDefinition pendingConfirm;

        /// <summary>
        /// 購買按鈕（AQ-134）：活體有入缸警告時，第一次只顯示警告、按鈕變成「仍要購買」，再按一次才購買（只警告、不禁止）。
        /// 回傳是否真的購買。
        /// </summary>
        public bool RequestBuy(ProductDefinition product)
        {
            if (product != null && product.Category == ProductCategory.Livestock && game != null && pendingConfirm != product)
            {
                var advice = game.StockingAdviceFor(product);
                if (advice.HasWarning)
                {
                    pendingConfirm = product;
                    if (messageLabel != null) messageLabel.text = $"購買 {product.DisplayName} 前請注意：{string.Join("；", advice.Warnings)}。再按一次「仍要購買」確認。";
                    RefreshCards();
                    return false;
                }
            }
            pendingConfirm = null;
            var result = Buy(product);
            RefreshCards();
            return result.Succeeded;
        }

        /// <summary>購買（UI 按鈕與驗證共用）。結果顯示在面板底部。</summary>
        public PurchaseResult Buy(ProductDefinition product)
        {
            var result = game != null ? game.Purchase(product) : new PurchaseResult(PurchaseStatus.Invalid, product);
            if (messageLabel != null) messageLabel.text = result.Message;
            return result;
        }

        /// <summary>從缸中撈出一條魚（UI 按鈕與驗證共用）。</summary>
        public bool RemoveFish(ProductDefinition product)
        {
            var removed = game != null && game.RemoveFish(product);
            if (messageLabel != null) messageLabel.text = removed ? $"已撈出一條 {product.DisplayName}" : "缸中沒有這種魚";
            return removed;
        }

        /// <summary>螢幕座標（左下原點）是否落在商店 UI 上（HUD 或開啟的面板）。</summary>
        public bool IsPointerOverUI(Vector2 screenPosition)
        {
            var root = document != null ? document.rootVisualElement : null;
            if (root?.panel == null) return false;
            var position = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(screenPosition.x, Screen.height - screenPosition.y));
            var picked = root.panel.Pick(position);
            for (var e = picked; e != null; e = e.parent)
                if (e.name == "shop-hud" || e.name == "shop-panel" || e.name == "maint-panel" || e.name == "settings-panel" || e.name == "comm-panel" || e.name == "fish-card" || e.name == "album-panel" || e.name == "album-preview" || e.name == "ency-panel" || e.name == "save-panel" || e.name == "pause-overlay") return true;
            return false;
        }

        private void BuildUI()
        {
            if (document == null || document.rootVisualElement == null) return;
            var root = document.rootVisualElement;
            // 文件根容器鋪滿畫面；不擋住場景與造景 UI 的點擊。
            root.pickingMode = PickingMode.Ignore;
            UI.RuntimeFont.Apply(root);
            panel = root.Q<VisualElement>("shop-panel");
            list = root.Q<ScrollView>("shop-list");
            moneyLabel = root.Q<Label>("shop-money");
            panelMoneyLabel = root.Q<Label>("shop-panel-money");
            messageLabel = root.Q<Label>("shop-message");
            toast = root.Q<Label>("shop-toast");
            openButton = root.Q<Button>("shop-open");
            if (openButton != null)
            {
                openButton.clicked -= ToggleFromButton;
                openButton.clicked += ToggleFromButton;
            }
            var close = root.Q<Button>("shop-close");
            if (close != null)
            {
                close.clicked -= CloseFromButton;
                close.clicked += CloseFromButton;
            }
            var tabs = root.Q<VisualElement>("shop-tabs");
            tabButtons.Clear();
            if (tabs != null)
            {
                tabs.Clear();
                foreach (var (category, label) in Tabs)
                {
                    var button = new Button { text = label };
                    button.AddToClassList("shop-tab");
                    button.clicked += () => ShowCategory(category);
                    tabs.Add(button);
                    tabButtons.Add(button);
                }
            }
            OnMoneyChanged(game != null ? game.Wallet.Money : 0);
        }

        private void ToggleFromButton() => SetOpen(!IsOpen);
        private void CloseFromButton() => SetOpen(false);

        private VisualElement CreateCard(ProductDefinition product)
        {
            var card = new VisualElement();
            card.AddToClassList("shop-card");

            var icon = new Label();
            icon.AddToClassList("shop-icon");
            if (product.Icon != null)
                icon.style.backgroundImage = new StyleBackground(product.Icon);
            else
            {
                icon.text = IconGlyph(product.Category);
                icon.AddToClassList(IconClass(product.Category));
            }
            card.Add(icon);

            var info = new VisualElement();
            info.AddToClassList("shop-info");
            var name = new Label(product.DisplayName);
            name.AddToClassList("shop-name");
            var description = new Label(product.Description);
            description.AddToClassList("shop-description");
            var owned = new Label();
            owned.AddToClassList("shop-owned");
            info.Add(name);
            info.Add(description);
            info.Add(owned);
            // 入缸建議（AQ-134）：活體才有。
            Label advice = null, warning = null;
            if (product.Category == ProductCategory.Livestock)
            {
                advice = new Label();
                advice.AddToClassList("shop-advice");
                warning = new Label();
                warning.AddToClassList("shop-warning");
                info.Add(advice);
                info.Add(warning);
            }
            card.Add(info);

            var side = new VisualElement();
            side.AddToClassList("shop-side");
            var price = new Label($"{product.Price:N0} 元");
            price.AddToClassList("shop-price");
            var buy = new Button { text = "購買" };
            buy.AddToClassList("shop-buy");
            buy.AddToClassList("shop-primary");
            buy.clicked += () => RequestBuy(product);
            var reason = new Label();
            reason.AddToClassList("shop-reason");
            side.Add(price);
            side.Add(buy);
            // 活體可以撈出（AQ-118），不退款。
            Button remove = null;
            if (product.Category == ProductCategory.Livestock)
            {
                remove = new Button { text = "撈出一條" };
                remove.AddToClassList("shop-buy");
                remove.AddToClassList("shop-remove");
                remove.clicked += () => RemoveFish(product);
                side.Add(remove);
            }
            side.Add(reason);
            card.Add(side);

            cards.Add(new Card { Product = product, Owned = owned, Buy = buy, Remove = remove, Reason = reason, Advice = advice, Warning = warning });
            return card;
        }

        private void RefreshCards()
        {
            if (game == null) return;
            foreach (var card in cards)
            {
                var count = game.Inventory.Count(card.Product.Id);
                card.Owned.text = OwnedText(card.Product, count);
                card.Remove?.SetEnabled(count > 0);
                var check = game.Check(card.Product);
                card.Buy.SetEnabled(check.Succeeded);
                card.Buy.text = check.Succeeded && check.Replaced != null ? "升級" : pendingConfirm == card.Product ? "仍要購買" : "購買";
                if (card.Advice != null)
                {
                    var stocking = game.StockingAdviceFor(card.Product);
                    card.Advice.text = stocking.Summary;
                    card.Warning.text = stocking.HasWarning ? "⚠ " + string.Join("\n⚠ ", stocking.Warnings) : string.Empty;
                }
                card.Reason.text = check.Succeeded ? (check.Replaced != null ? $"取代 {check.Replaced.DisplayName}" : "") : check.Message;
            }
        }

        private void OnMoneyChanged(int money)
        {
            var text = $"{money:N0} 元";
            if (moneyLabel != null) moneyLabel.text = text;
            if (panelMoneyLabel != null) panelMoneyLabel.text = text;
            RefreshCards();
        }

        private void OnInventoryChanged(string id, int count) => RefreshCards();

        /// <summary>依分類顯示擁有數量：缸中條數、可種叢數、可擺件數、安裝狀態、剩餘次數。</summary>
        public static string OwnedText(ProductDefinition product, int count)
        {
            switch (product.Category)
            {
                case ProductCategory.Livestock: return count > 0 ? $"缸中 {count} 條" : "缸中沒有";
                case ProductCategory.Plant: return $"擁有 {count} 叢（造景模式中種植）";
                case ProductCategory.Equipment: return count > 0 ? "已安裝" : "未安裝";
                case ProductCategory.Hardscape: return $"擁有 {count} 件（造景模式中擺放）";
                default: return $"剩 {count} 次";
            }
        }

        private static string IconGlyph(ProductCategory category) => category switch
        {
            ProductCategory.Livestock => "魚",
            ProductCategory.Plant => "草",
            ProductCategory.Equipment => "器",
            ProductCategory.Hardscape => "石",
            _ => "耗",
        };

        private static string IconClass(ProductCategory category) => category switch
        {
            ProductCategory.Livestock => "shop-icon-livestock",
            ProductCategory.Plant => "shop-icon-plant",
            ProductCategory.Equipment => "shop-icon-equipment",
            ProductCategory.Hardscape => "shop-icon-hardscape",
            _ => "shop-icon-consumable",
        };
    }
}

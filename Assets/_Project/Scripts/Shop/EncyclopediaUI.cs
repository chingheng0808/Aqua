using System.Collections.Generic;
using Aquarium.Fish;
using Aquarium.Plants;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Aquarium.Shop
{
    /// <summary>
    /// 圖鑑面板（AQ-136）：與商店 UI 共用同一份 UIDocument 與樣式，位置與商店相同（開啟一個就關閉另一個）。
    /// N 鍵（Viewing/ToggleEncyclopedia）或右上角按鈕開關；分頁為魚類、水草、設備。
    /// 未發現的項目顯示剪影與「？？？」，發現後顯示名稱、說明、缸中數量、飼養天數與拍攝次數，解鎖詳細資料後再顯示飼養資料。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(120)]
    public sealed class EncyclopediaUI : MonoBehaviour
    {
        private static readonly (ProductCategory category, string title)[] Tabs =
        {
            (ProductCategory.Livestock, "魚類"),
            (ProductCategory.Plant, "水草"),
            (ProductCategory.Equipment, "設備"),
        };

        [SerializeField] private Encyclopedia encyclopedia;
        [SerializeField] private ShopUI shop;
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private UIDocument document;

        private readonly List<Button> tabButtons = new List<Button>();
        private InputAction toggleAction;
        private VisualElement panel;
        private ScrollView list;
        private Label progress;

        public bool IsOpen { get; private set; }
        public ProductCategory Category { get; private set; } = ProductCategory.Livestock;

        public void Configure(Encyclopedia book, ShopUI shopUI, InputActionAsset input, UIDocument uiDocument)
        {
            encyclopedia = book;
            shop = shopUI;
            inputActions = input;
            document = uiDocument;
        }

        private void OnEnable()
        {
            if (inputActions != null)
            {
                toggleAction = inputActions.FindAction("Viewing/ToggleEncyclopedia");
                if (toggleAction != null) toggleAction.performed += OnToggle;
            }
            if (encyclopedia != null) encyclopedia.Changed += OnChanged;
            BuildUI();
            SetOpen(false);
        }

        private void OnDisable()
        {
            if (toggleAction != null) toggleAction.performed -= OnToggle;
            if (encyclopedia != null) encyclopedia.Changed -= OnChanged;
        }

        private void OnToggle(InputAction.CallbackContext context) => SetOpen(!IsOpen);

        public void SetOpen(bool open)
        {
            IsOpen = open;
            panel?.EnableInClassList("shop-visible", open);
            if (!open) return;
            if (shop != null && shop.IsOpen) shop.SetOpen(false);
            encyclopedia?.Refresh();
            Rebuild();
        }

        private void Update()
        {
            // 商店在同一個位置：它被打開時關閉圖鑑。
            if (IsOpen && shop != null && shop.IsOpen) SetOpen(false);
        }

        private void OnChanged()
        {
            if (IsOpen) Rebuild();
        }

        public void ShowCategory(ProductCategory category)
        {
            Category = category;
            Rebuild();
        }

        private void BuildUI()
        {
            if (document == null || document.rootVisualElement == null) return;
            var root = document.rootVisualElement;
            panel = root.Q<VisualElement>("ency-panel");
            list = root.Q<ScrollView>("ency-list");
            progress = root.Q<Label>("ency-progress");
            var open = root.Q<Button>("ency-open");
            if (open != null) open.clicked += () => SetOpen(!IsOpen);
            var close = root.Q<Button>("ency-close");
            if (close != null) close.clicked += () => SetOpen(false);
            var tabs = root.Q<VisualElement>("ency-tabs");
            tabButtons.Clear();
            if (tabs == null) return;
            tabs.Clear();
            foreach (var (category, title) in Tabs)
            {
                var value = category;
                var button = new Button(() => ShowCategory(value)) { text = title };
                button.AddToClassList("shop-tab");
                tabs.Add(button);
                tabButtons.Add(button);
            }
        }

        private void Rebuild()
        {
            if (list == null || encyclopedia == null) return;
            for (var i = 0; i < tabButtons.Count; i++) tabButtons[i].EnableInClassList("shop-active", Tabs[i].category == Category);
            if (progress != null) progress.text = $"已發現 {encyclopedia.DiscoveredCount}／{encyclopedia.Entries.Count}";
            list.Clear();
            foreach (var product in encyclopedia.Entries)
                if (product.Category == Category) list.Add(CreateCard(product));
        }

        private VisualElement CreateCard(ProductDefinition product)
        {
            var discovered = encyclopedia.IsDiscovered(product);
            var card = new VisualElement();
            card.AddToClassList("shop-card");
            if (!discovered) card.AddToClassList("ency-card-unknown");

            var icon = new Label();
            icon.AddToClassList("shop-icon");
            if (!discovered)
            {
                // 剪影：圖示壓黑，只留輪廓。
                icon.text = "？";
                icon.AddToClassList("ency-unknown");
                if (product.Icon != null)
                {
                    icon.text = string.Empty;
                    icon.style.backgroundImage = new StyleBackground(product.Icon);
                    icon.style.unityBackgroundImageTintColor = new Color(0.02f, 0.03f, 0.04f);
                }
            }
            else if (product.Icon != null) icon.style.backgroundImage = new StyleBackground(product.Icon);
            else
            {
                icon.text = product.Category == ProductCategory.Livestock ? "魚" : product.Category == ProductCategory.Plant ? "草" : "器";
                icon.AddToClassList(product.Category == ProductCategory.Livestock ? "shop-icon-livestock" : product.Category == ProductCategory.Plant ? "shop-icon-plant" : "shop-icon-equipment");
            }
            card.Add(icon);

            var info = new VisualElement();
            info.AddToClassList("shop-info");
            var name = new Label(discovered ? Encyclopedia.EntryName(product) : "？？？");
            name.AddToClassList("shop-name");
            info.Add(name);
            var description = new Label(discovered ? product.Description : UnlockHint(product));
            description.AddToClassList("shop-description");
            info.Add(description);
            if (discovered)
            {
                var stats = new Label(Stats(product));
                stats.AddToClassList("ency-stats");
                info.Add(stats);
                // 設備沒有飼養資料，說明已經在上面。
                if (product.Category == ProductCategory.Equipment)
                {
                    card.Add(info);
                    return card;
                }
                var detail = new Label(encyclopedia.IsStudied(product) ? Detail(product) : $"在缸中飼養滿 {Encyclopedia.StudyHours / 24f:F0} 天或拍下一張照片後解鎖飼養資料");
                detail.AddToClassList("ency-detail");
                info.Add(detail);
            }
            card.Add(info);
            return card;
        }

        public static string UnlockHint(ProductDefinition product) => product.Category switch
        {
            ProductCategory.Livestock => "尚未發現：購買放入缸中或拍到牠後解鎖",
            ProductCategory.Plant => "尚未發現：種進缸中後解鎖",
            _ => "尚未發現：購買安裝後解鎖",
        };

        private string Stats(ProductDefinition product)
        {
            var state = encyclopedia.StateOf(product);
            var count = encyclopedia.CountInTank(product);
            if (product.Category == ProductCategory.Equipment) return count > 0 ? "已安裝" : "目前未安裝";
            var unit = product.Category == ProductCategory.Livestock ? "條" : "株";
            var text = $"缸中 {count} {unit}｜成功飼養 {state.keptHours / 24.0:F1} 天";
            if (product.Category == ProductCategory.Livestock) text += $"｜拍攝 {state.photos} 次";
            return text;
        }

        /// <summary>詳細的飼養資料，直接取自 FishProfile／PlantProfile。</summary>
        public static string Detail(ProductDefinition product)
        {
            if (product.Fish != null)
            {
                var fish = product.Fish;
                return $"建議 {fish.MinGroupSize} 條以上｜{StockingAdvisor.ZoneName(fish.ActivityZone)}｜{fish.MinTankLiters:F0} 公升以上｜體長約 {fish.BodyLength * 100f:F1} cm" +
                       (fish.BottomBehavior ? "｜底棲：翻土、吸附缸壁" : string.Empty);
            }
            if (product.Plant != null)
            {
                var plant = product.Plant;
                var propagation = plant.Propagation switch
                {
                    PlantPropagation.Cuttings => "修剪可得插枝",
                    PlantPropagation.Division => "修剪可分株",
                    _ => "修剪不產生插枝",
                };
                var light = plant.LightRequirement > 1f ? "需要強光" : plant.LightRequirement < 0.5f ? "耐陰" : "中等光照";
                return $"長成約 {plant.GrowthHours / 24f:F0} 天｜{light}（{plant.LightRequirement:F1}）｜成株高 {plant.MatureHeight * 100f:F0} cm｜{propagation}" +
                       (plant.Epiphyte ? "｜附生在石頭或沉木上" : string.Empty);
            }
            return product.Description;
        }
    }
}

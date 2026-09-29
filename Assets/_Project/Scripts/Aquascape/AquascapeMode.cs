using System;
using System.Collections.Generic;
using Aquarium.Plants;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Aquarium.Aquascape
{
    /// <summary>
    /// 造景模式的骨架（AQ-66）：切換觀賞／造景兩個 action map、UI Toolkit 的模式按鈕、調色盤與狀態列。
    ///
    /// 按鍵只定義在 Input Actions 資產（Viewing／Aquascape 兩個 map，都有 ToggleAquascape）；
    /// 同一時間只啟用其中一個 map，Tab 不會一次觸發兩次。調色盤依 AquascapeCatalog 分成石頭、沉木、水草三組，
    /// 選取後發出 <see cref="SelectionChanged"/>，擺放與筆刷工具（後續 issue）據此動作。造景模式中魚照常游動。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    public sealed class AquascapeMode : MonoBehaviour
    {
        public const string ViewingMapName = "Viewing";
        public const string AquascapeMapName = "Aquascape";

        [SerializeField] private InputActionAsset actions;
        [SerializeField] private AquascapeCatalog catalog;
        [SerializeField] private UIDocument document;
        [Tooltip("依序嘗試的系統字型，用來顯示繁體中文；都找不到時沿用面板預設字型")]
        [SerializeField] private string[] fontFamilies = { "PingFang TC", "Heiti TC", "Noto Sans CJK TC", "Microsoft JhengHei", "Arial Unicode MS" };

        private readonly List<Button> paletteItems = new List<Button>();
        private InputActionMap viewingMap;
        private InputActionMap aquascapeMap;
        private Button modeButton;
        private VisualElement palette;
        private Label statusLabel;
        private VisualElement brushPanel;
        private Slider radiusSlider;
        private Slider densitySlider;
        private string toolStatus;
        private IAquascapeStock stock;
        private ScrollView paletteScroll;
        private float nextStockRefresh;

        /// <summary>場景中啟用的造景模式；沒有時為 null。</summary>
        public static AquascapeMode Current { get; private set; }
        public bool IsActive { get; private set; }
        /// <summary>調色盤目前選取的 HardscapeProfile 或 PlantProfile；沒有選取時為 null。</summary>
        public ScriptableObject Selected { get; private set; }
        public InputActionAsset Actions => actions;
        public AquascapeCatalog Catalog => catalog;
        public InputActionMap AquascapeMap => aquascapeMap;
        public int PaletteItemCount => paletteItems.Count;
        /// <summary>擺放工具正在用滾輪（例如旋轉石頭）時設為 true，攝影機就不縮放（AQ-67）。</summary>
        public bool ToolCapturesScroll { get; set; }
        /// <summary>水草筆刷半徑（公尺，1～10 cm，AQ-69）。</summary>
        public float BrushRadius { get; private set; } = 0.04f;
        /// <summary>水草筆刷密度（0.1～1）。</summary>
        public float BrushDensity { get; private set; } = 0.6f;

        /// <summary>設定筆刷參數並同步 UI 滑桿。</summary>
        public void SetBrush(float radius, float density)
        {
            BrushRadius = Mathf.Clamp(radius, 0.01f, 0.1f);
            BrushDensity = Mathf.Clamp(density, 0.1f, 1f);
            radiusSlider?.SetValueWithoutNotify(BrushRadius);
            densitySlider?.SetValueWithoutNotify(BrushDensity);
        }

        /// <summary>造景庫存（AQ-109）；null 時調色盤列出目錄中的全部項目。</summary>
        public IAquascapeStock Stock => stock;

        /// <summary>指定造景庫存：調色盤只列出擁有的項目並顯示剩餘數量。</summary>
        public void SetStock(IAquascapeStock aquascapeStock)
        {
            if (stock != null) stock.Changed -= RebuildPalette;
            stock = aquascapeStock;
            if (stock != null) stock.Changed += RebuildPalette;
            RebuildPalette();
        }

        public event Action<bool> ModeChanged;
        public event Action<ScriptableObject> SelectionChanged;

        public void Configure(InputActionAsset inputActions, AquascapeCatalog aquascapeCatalog, UIDocument uiDocument)
        {
            actions = inputActions;
            catalog = aquascapeCatalog;
            document = uiDocument;
        }

        private void OnEnable()
        {
            Current = this;
            if (actions == null) return;
            viewingMap = actions.FindActionMap(ViewingMapName, true);
            aquascapeMap = actions.FindActionMap(AquascapeMapName, true);
            viewingMap.FindAction("ToggleAquascape", true).performed += OnToggle;
            aquascapeMap.FindAction("ToggleAquascape", true).performed += OnToggle;
            aquascapeMap.FindAction("Cancel", true).performed += OnCancel;
            BuildUI();
            SetActive(false);
        }

        private void OnDisable()
        {
            if (viewingMap != null)
            {
                viewingMap.FindAction("ToggleAquascape").performed -= OnToggle;
                aquascapeMap.FindAction("ToggleAquascape").performed -= OnToggle;
                aquascapeMap.FindAction("Cancel").performed -= OnCancel;
                aquascapeMap.Disable();
                viewingMap.Enable();
            }
            if (stock != null) stock.Changed -= RebuildPalette;
            if (Current == this) Current = null;
        }

        /// <summary>造景模式中定期更新剩餘數量：放置、刪除、復原都會改變缸中的數量。</summary>
        private void Update()
        {
            if (!IsActive || stock == null || Time.unscaledTime < nextStockRefresh) return;
            nextStockRefresh = Time.unscaledTime + 0.25f;
            RefreshStock();
        }

        private void OnToggle(InputAction.CallbackContext context) => SetActive(!IsActive);

        private void OnCancel(InputAction.CallbackContext context)
        {
            if (Selected != null) Select(null);
        }

        /// <summary>進入或離開造景模式；離開時清除選取。</summary>
        public void SetActive(bool active)
        {
            IsActive = active;
            if (viewingMap != null)
            {
                if (active) { viewingMap.Disable(); aquascapeMap.Enable(); }
                else { aquascapeMap.Disable(); viewingMap.Enable(); }
            }
            if (!active && Selected != null) Select(null);
            modeButton?.EnableInClassList("aq-active", active);
            if (modeButton != null) modeButton.text = active ? "離開造景（Tab）" : "造景模式（Tab）";
            palette?.EnableInClassList("aq-visible", active);
            RefreshStatus();
            ModeChanged?.Invoke(active);
        }

        /// <summary>選取調色盤項目（再選一次同一項或傳 null 取消選取）。</summary>
        public void Select(ScriptableObject profile)
        {
            if (profile != null && profile == Selected) profile = null;
            Selected = profile;
            foreach (var item in paletteItems) item.EnableInClassList("aq-selected", item.userData == (object)profile && profile != null);
            brushPanel?.EnableInClassList("aq-visible", profile is PlantProfile);
            RefreshStatus();
            SelectionChanged?.Invoke(profile);
        }

        /// <summary>工具（擺放、筆刷）在狀態列顯示目前的操作提示；傳 null 回到預設提示。</summary>
        public void SetToolStatus(string text)
        {
            toolStatus = text;
            RefreshStatus();
        }

        public string StatusText => statusLabel != null ? statusLabel.text : string.Empty;

        /// <summary>螢幕座標（左下原點）是否落在造景 UI 上；UI 上的點擊不應傳到場景。</summary>
        public bool IsPointerOverUI(Vector2 screenPosition)
        {
            var panel = document != null && document.rootVisualElement != null ? document.rootVisualElement.panel : null;
            if (panel == null) return false;
            var panelPosition = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screenPosition.x, Screen.height - screenPosition.y));
            // 文件的根容器（TemplateContainer）與 aq-root 鋪滿整個畫面，點在它們上面不算 UI。
            var picked = panel.Pick(panelPosition);
            var root = document.rootVisualElement;
            return picked != null && picked != root && picked != root.parent && picked.name != "aq-root";
        }

        private void RefreshStatus()
        {
            if (statusLabel == null) return;
            string text;
            if (!IsActive) text = "觀賞模式｜按 Tab 或右上角按鈕進入造景模式";
            else if (!string.IsNullOrEmpty(toolStatus)) text = toolStatus;
            else if (Selected == null) text = "造景模式｜從左側調色盤選取石頭、沉木或水草｜Tab 離開";
            else if (stock != null && stock.Available(Selected) <= 0) text = $"已選取：{DisplayName(Selected)}｜已用完，按 B 到商店購買｜Esc 取消選取";
            else text = $"已選取：{DisplayName(Selected)}｜Esc 取消選取｜Tab 離開";
            statusLabel.text = text;
        }

        private void BuildUI()
        {
            if (document == null || document.rootVisualElement == null) return;
            var root = document.rootVisualElement;
            ApplyFont(root);
            modeButton = root.Q<Button>("aq-mode-button");
            palette = root.Q<VisualElement>("aq-palette");
            statusLabel = root.Q<Label>("aq-status");
            brushPanel = root.Q<VisualElement>("aq-brush");
            radiusSlider = root.Q<Slider>("aq-brush-radius");
            densitySlider = root.Q<Slider>("aq-brush-density");
            radiusSlider?.RegisterValueChangedCallback(e => SetBrush(e.newValue, BrushDensity));
            densitySlider?.RegisterValueChangedCallback(e => SetBrush(BrushRadius, e.newValue));
            SetBrush(BrushRadius, BrushDensity);
            if (modeButton != null)
            {
                modeButton.clicked -= ToggleFromButton;
                modeButton.clicked += ToggleFromButton;
            }

            paletteScroll = root.Q<ScrollView>("aq-palette-scroll");
            RebuildPalette();
        }

        /// <summary>依目錄與庫存重建調色盤；選取中的項目不再擁有時取消選取。</summary>
        private void RebuildPalette()
        {
            if (Selected != null && stock != null && !stock.Owns(Selected)) Select(null);
            paletteItems.Clear();
            if (paletteScroll == null || catalog == null) return;
            paletteScroll.Clear();
            AddGroup(paletteScroll, "石頭", ProfilesOf(HardscapeKind.Rock));
            AddGroup(paletteScroll, "沉木", ProfilesOf(HardscapeKind.Wood));
            AddGroup(paletteScroll, "水草", PlantProfiles());
            if (paletteItems.Count == 0)
            {
                var empty = new Label("還沒有造景材料或水草\n按 B 到商店購買");
                empty.AddToClassList("aq-group-title");
                paletteScroll.Add(empty);
            }
            RefreshStock();
        }

        /// <summary>更新調色盤上的剩餘數量；用完的項目變暗但仍可選取（狀態列提示購買）。</summary>
        private void RefreshStock()
        {
            foreach (var item in paletteItems)
            {
                var profile = item.userData as ScriptableObject;
                if (stock == null)
                {
                    item.text = DisplayName(profile);
                    continue;
                }
                var available = stock.Available(profile);
                item.text = $"{DisplayName(profile)}（剩 {available}）";
                item.EnableInClassList("aq-depleted", available <= 0);
            }
            RefreshStatus();
        }

        /// <summary>調色盤會列出的項目（依目錄順序；有庫存時只列擁有的）。驗證用。</summary>
        public List<ScriptableObject> PaletteProfiles()
        {
            var result = ProfilesOf(HardscapeKind.Rock);
            result.AddRange(ProfilesOf(HardscapeKind.Wood));
            result.AddRange(PlantProfiles());
            return result;
        }

        private List<ScriptableObject> PlantProfiles()
        {
            var result = new List<ScriptableObject>();
            if (catalog == null) return result;
            foreach (var plant in catalog.Plants) if (plant != null && (stock == null || stock.Owns(plant))) result.Add(plant);
            return result;
        }

        private void ToggleFromButton() => SetActive(!IsActive);

        private List<ScriptableObject> ProfilesOf(HardscapeKind kind)
        {
            var result = new List<ScriptableObject>();
            if (catalog == null) return result;
            foreach (var item in catalog.Hardscape)
                if (item != null && item.Kind == kind && (stock == null || stock.Owns(item))) result.Add(item);
            return result;
        }

        private void AddGroup(ScrollView scroll, string title, List<ScriptableObject> profiles)
        {
            if (profiles.Count == 0) return;
            var label = new Label(title);
            label.AddToClassList("aq-group-title");
            scroll.Add(label);
            foreach (var profile in profiles)
            {
                var button = new Button { text = DisplayName(profile), userData = profile };
                button.AddToClassList("aq-palette-item");
                button.clicked += () => Select(profile);
                scroll.Add(button);
                paletteItems.Add(button);
            }
        }

        private static string DisplayName(ScriptableObject profile)
        {
            switch (profile)
            {
                case HardscapeProfile hardscape: return hardscape.DisplayName;
                case PlantProfile plant: return plant.DisplayName;
                default: return profile != null ? profile.name : string.Empty;
            }
        }

        /// <summary>以系統字型建立動態 FontAsset 顯示繁體中文；不把字型檔複製進專案。</summary>
        private void ApplyFont(VisualElement root) => UI.RuntimeFont.Apply(root, fontFamilies);
    }
}

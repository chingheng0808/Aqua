using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Aquarium.Shop
{
    /// <summary>
    /// 存檔槽面板（AQ-138）：與商店 UI 共用同一份 UIDocument 與樣式，位置與商店、圖鑑相同（開啟一個就關閉其他）。
    /// G 鍵（Viewing/ToggleSaves）或右上角按鈕開關。每個槽顯示名稱、最後存檔時間、金錢、魚數、水草數與遊戲天數，
    /// 可載入（切換）、重新命名、刪除（按兩次確認；使用中的槽不能刪除），以及新增空槽（從起始狀態開始）。
    /// 輸入名稱時暫停所有快捷鍵。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(120)]
    public sealed class SaveSlotUI : MonoBehaviour
    {
        [SerializeField] private GameSave save;
        [SerializeField] private ShopUI shop;
        [SerializeField] private EncyclopediaUI encyclopedia;
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private UIDocument document;

        private readonly List<InputActionMap> pausedMaps = new List<InputActionMap>();
        private InputAction toggleAction;
        private VisualElement panel;
        private ScrollView list;
        private Label message;
        private string confirmDelete;
        private string renaming;

        public bool IsOpen { get; private set; }

        public void Configure(GameSave gameSave, ShopUI shopUI, EncyclopediaUI encyclopediaUI, InputActionAsset input, UIDocument uiDocument)
        {
            save = gameSave;
            shop = shopUI;
            encyclopedia = encyclopediaUI;
            inputActions = input;
            document = uiDocument;
        }

        private void OnEnable()
        {
            if (inputActions != null)
            {
                toggleAction = inputActions.FindAction("Viewing/ToggleSaves");
                if (toggleAction != null) toggleAction.performed += OnToggle;
            }
            if (save != null) save.SlotsChanged += OnSlotsChanged;
            BuildUI();
            SetOpen(false);
        }

        private void OnDisable()
        {
            if (toggleAction != null) toggleAction.performed -= OnToggle;
            if (save != null) save.SlotsChanged -= OnSlotsChanged;
            ResumeShortcuts();
        }

        private void OnToggle(InputAction.CallbackContext context) => SetOpen(!IsOpen);

        public void SetOpen(bool open)
        {
            IsOpen = open;
            panel?.EnableInClassList("shop-visible", open);
            confirmDelete = null;
            renaming = null;
            if (!open)
            {
                ResumeShortcuts();
                return;
            }
            if (shop != null && shop.IsOpen) shop.SetOpen(false);
            if (encyclopedia != null && encyclopedia.IsOpen) encyclopedia.SetOpen(false);
            if (message != null) message.text = string.Empty;
            Rebuild();
        }

        private void Update()
        {
            // 商店、圖鑑在同一個位置：它們被打開時關閉存檔面板。
            if (IsOpen && ((shop != null && shop.IsOpen) || (encyclopedia != null && encyclopedia.IsOpen))) SetOpen(false);
        }

        private void OnSlotsChanged()
        {
            if (IsOpen) Rebuild();
        }

        private void BuildUI()
        {
            if (document == null || document.rootVisualElement == null) return;
            var root = document.rootVisualElement;
            panel = root.Q<VisualElement>("save-panel");
            list = root.Q<ScrollView>("save-list");
            message = root.Q<Label>("save-message");
            var open = root.Q<Button>("save-open");
            if (open != null) open.clicked += () => SetOpen(!IsOpen);
            var close = root.Q<Button>("save-close");
            if (close != null) close.clicked += () => SetOpen(false);
            var create = root.Q<Button>("save-new");
            if (create != null) create.clicked += CreateSlot;
        }

        private void CreateSlot()
        {
            if (save == null) return;
            var info = save.CreateSlot();
            Say(info != null ? $"已新增並切換到「{info.name}」：從起始狀態開始" : "目前無法新增存檔");
        }

        private void Say(string text)
        {
            if (message != null) message.text = text;
        }

        private void Rebuild()
        {
            if (list == null || save == null) return;
            list.Clear();
            if (save.Index == null)
            {
                list.Add(new Label("存檔槽只在遊戲進行中（Play）可用"));
                return;
            }
            foreach (var info in save.Index.slots) list.Add(CreateRow(info));
        }

        private VisualElement CreateRow(SaveSlotInfo info)
        {
            var active = info.id == save.Slot;
            var card = new VisualElement();
            card.AddToClassList("shop-card");
            if (active) card.AddToClassList("save-active");

            var body = new VisualElement();
            body.AddToClassList("shop-info");
            var title = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            if (renaming == info.id)
            {
                var field = new TextField { value = info.name, maxLength = SaveSlots.MaxNameLength * 2 };
                field.AddToClassList("save-rename");
                field.RegisterCallback<FocusInEvent>(_ => PauseShortcuts());
                field.RegisterCallback<FocusOutEvent>(_ => ResumeShortcuts());
                field.RegisterCallback<KeyDownEvent>(evt =>
                {
                    if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter) CommitRename(info.id, field.value);
                    else if (evt.keyCode == KeyCode.Escape) CancelRename();
                });
                title.Add(field);
                var ok = new Button(() => CommitRename(info.id, field.value)) { text = "確定" };
                ok.AddToClassList("shop-buy");
                title.Add(ok);
                field.schedule.Execute(() => field.Focus());
            }
            else
            {
                var name = new Label(info.name);
                name.AddToClassList("shop-name");
                title.Add(name);
                if (active)
                {
                    var tag = new Label("使用中");
                    tag.AddToClassList("save-tag");
                    title.Add(tag);
                }
            }
            body.Add(title);
            var summary = new Label(SaveSlots.Describe(info));
            summary.AddToClassList("shop-description");
            body.Add(summary);
            card.Add(body);

            var side = new VisualElement();
            side.AddToClassList("shop-side");
            var load = new Button(() => Load(info)) { text = active ? "使用中" : "載入" };
            load.AddToClassList("shop-buy");
            load.SetEnabled(!active);
            side.Add(load);
            var rename = new Button(() => StartRename(info.id)) { text = "重新命名" };
            rename.AddToClassList("shop-buy");
            side.Add(rename);
            var confirming = confirmDelete == info.id;
            var delete = new Button(() => Delete(info)) { text = confirming ? "確定刪除？" : "刪除" };
            delete.AddToClassList("shop-buy");
            if (confirming) delete.AddToClassList("save-confirm");
            delete.SetEnabled(!active);
            side.Add(delete);
            card.Add(side);
            return card;
        }

        private void Load(SaveSlotInfo info)
        {
            confirmDelete = null;
            Say(save.SwitchTo(info.id) ? $"已切換到「{info.name}」" : "現在無法切換（拖曳或筆刷進行中）");
            Rebuild();
        }

        private void StartRename(string id)
        {
            confirmDelete = null;
            renaming = id;
            Rebuild();
        }

        private void CommitRename(string id, string name)
        {
            renaming = null;
            ResumeShortcuts();
            save.RenameSlot(id, name);
            Rebuild();
        }

        private void CancelRename()
        {
            renaming = null;
            ResumeShortcuts();
            Rebuild();
        }

        /// <summary>刪除要按兩次：第一次按鈕變成「確定刪除？」，第二次才刪除。</summary>
        private void Delete(SaveSlotInfo info)
        {
            if (confirmDelete != info.id)
            {
                confirmDelete = info.id;
                Say($"再按一次「確定刪除？」刪除「{info.name}」，這個動作無法復原");
                Rebuild();
                return;
            }
            confirmDelete = null;
            Say(save.DeleteSlot(info.id) ? $"已刪除「{info.name}」" : "使用中的存檔不能刪除");
            Rebuild();
        }

        private void PauseShortcuts()
        {
            if (inputActions == null || pausedMaps.Count > 0) return;
            foreach (var map in inputActions.actionMaps)
                if (map.enabled)
                {
                    pausedMaps.Add(map);
                    map.Disable();
                }
        }

        private void ResumeShortcuts()
        {
            foreach (var map in pausedMaps) map.Enable();
            pausedMaps.Clear();
        }
    }
}

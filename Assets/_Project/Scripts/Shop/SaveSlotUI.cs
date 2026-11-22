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
    /// 上方是目前存檔的魚缸（AQ-139）：切換、新增（空魚缸）、重新命名、刪除（按兩次確認；使用中的魚缸不能刪除）。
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
            if (save != null)
            {
                save.SlotsChanged += OnSlotsChanged;
                save.TanksChanged += OnSlotsChanged;
            }
            BuildUI();
            SetOpen(false);
        }

        private void OnDisable()
        {
            if (toggleAction != null) toggleAction.performed -= OnToggle;
            if (save != null)
            {
                save.SlotsChanged -= OnSlotsChanged;
                save.TanksChanged -= OnSlotsChanged;
            }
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
            // 魚缸（AQ-139）。
            var tankHeader = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            var tankTitle = new Label("魚缸（這個存檔）");
            tankTitle.AddToClassList("maint-section");
            tankHeader.Add(tankTitle);
            var newTank = new Button(CreateTank) { text = "新增魚缸" };
            newTank.AddToClassList("shop-buy");
            newTank.AddToClassList("save-new");
            tankHeader.Add(newTank);
            list.Add(tankHeader);
            foreach (var tank in save.Tanks) list.Add(CreateTankRow(tank));
            var slotTitle = new Label("存檔槽");
            slotTitle.AddToClassList("maint-section");
            list.Add(slotTitle);
            foreach (var info in save.Index.slots) list.Add(CreateRow(info));
        }

        private void CreateTank()
        {
            var record = save.CreateTank();
            Say(record != null ? $"已新增並切換到「{record.name}」：空的魚缸，附贈標準水族燈" : "目前無法新增魚缸");
            Rebuild();
        }

        private VisualElement CreateTankRow(GameSaveData.TankRecord tank)
        {
            var active = tank.id == save.TankId;
            var key = "tank:" + tank.id;
            var fish = active ? (Fish.FishSchool.Active != null ? Fish.FishSchool.Active.Count : tank.fishCount) : tank.fishCount;
            return CreateCard(key, tank.name, active, active ? "目前的魚缸" : $"魚 {fish} 條｜水草 {tank.plantCount} 株",
                active ? "使用中" : "切換", () =>
                {
                    Say(save.SwitchTank(tank.id) ? $"已切換到「{tank.name}」" : "現在無法切換（拖曳或筆刷進行中）");
                    Rebuild();
                },
                name => save.RenameTank(tank.id, name),
                () => save.DeleteTank(tank.id), $"「{tank.name}」與裡面的魚、造景、設備");
        }

        private VisualElement CreateRow(SaveSlotInfo info)
        {
            var active = info.id == save.Slot;
            return CreateCard("slot:" + info.id, info.name, active, SaveSlots.Describe(info), active ? "使用中" : "載入", () =>
                {
                    Say(save.SwitchTo(info.id) ? $"已切換到「{info.name}」" : "現在無法切換（拖曳或筆刷進行中）");
                    Rebuild();
                },
                name => save.RenameSlot(info.id, name),
                () => save.DeleteSlot(info.id), $"「{info.name}」");
        }

        /// <summary>存檔槽與魚缸共用的列：名稱（可改名）、摘要、切換、重新命名、刪除（按兩次確認；使用中的不能刪）。</summary>
        private VisualElement CreateCard(string key, string title, bool active, string summaryText, string loadText, System.Action load,
            System.Func<string, bool> rename, System.Func<bool> delete, string deleteLabel)
        {
            var card = new VisualElement();
            card.AddToClassList("shop-card");
            if (active) card.AddToClassList("save-active");

            var body = new VisualElement();
            body.AddToClassList("shop-info");
            var header = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            if (renaming == key)
            {
                var field = new TextField { value = title, maxLength = SaveSlots.MaxNameLength * 2 };
                field.AddToClassList("save-rename");
                field.RegisterCallback<FocusInEvent>(_ => PauseShortcuts());
                field.RegisterCallback<FocusOutEvent>(_ => ResumeShortcuts());
                field.RegisterCallback<KeyDownEvent>(evt =>
                {
                    if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter) CommitRename(rename, field.value);
                    else if (evt.keyCode == KeyCode.Escape) CancelRename();
                });
                header.Add(field);
                var ok = new Button(() => CommitRename(rename, field.value)) { text = "確定" };
                ok.AddToClassList("shop-buy");
                header.Add(ok);
                field.schedule.Execute(() => field.Focus());
            }
            else
            {
                var name = new Label(title);
                name.AddToClassList("shop-name");
                header.Add(name);
                if (active)
                {
                    var tag = new Label("使用中");
                    tag.AddToClassList("save-tag");
                    header.Add(tag);
                }
            }
            body.Add(header);
            var summary = new Label(summaryText);
            summary.AddToClassList("shop-description");
            body.Add(summary);
            card.Add(body);

            var side = new VisualElement();
            side.AddToClassList("shop-side");
            var loadButton = new Button(() =>
            {
                confirmDelete = null;
                load();
            }) { text = loadText };
            loadButton.AddToClassList("shop-buy");
            loadButton.AddToClassList("shop-primary");
            loadButton.SetEnabled(!active);
            side.Add(loadButton);
            var renameButton = new Button(() => StartRename(key)) { text = "重新命名" };
            renameButton.AddToClassList("shop-buy");
            side.Add(renameButton);
            var confirming = confirmDelete == key;
            var deleteButton = new Button(() => Delete(key, delete, deleteLabel)) { text = confirming ? "確定刪除？" : "刪除" };
            deleteButton.AddToClassList("shop-buy");
            if (confirming) deleteButton.AddToClassList("save-confirm");
            deleteButton.SetEnabled(!active);
            side.Add(deleteButton);
            card.Add(side);
            return card;
        }

        private void StartRename(string key)
        {
            confirmDelete = null;
            renaming = key;
            Rebuild();
        }

        private void CommitRename(System.Func<string, bool> rename, string name)
        {
            renaming = null;
            ResumeShortcuts();
            rename(name);
            Rebuild();
        }

        private void CancelRename()
        {
            renaming = null;
            ResumeShortcuts();
            Rebuild();
        }

        /// <summary>刪除要按兩次：第一次按鈕變成「確定刪除？」，第二次才刪除。</summary>
        private void Delete(string key, System.Func<bool> delete, string label)
        {
            if (confirmDelete != key)
            {
                confirmDelete = key;
                Say($"再按一次「確定刪除？」刪除{label}，這個動作無法復原");
                Rebuild();
                return;
            }
            confirmDelete = null;
            Say(delete() ? $"已刪除{label}" : "使用中的項目不能刪除");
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

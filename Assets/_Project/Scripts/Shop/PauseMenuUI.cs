using System;
using Aquarium.Fish;
using Aquarium.Lighting;
using Aquarium.Settings;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Aquarium.Shop
{
    /// <summary>
    /// Esc 暫停選單（AQ-142）：觀賞模式按 Esc（Viewing/Pause）開啟，提供繼續、設定、存檔、離開遊戲。
    ///
    /// 有其他面板開著（維護、委託、設定、相簿、圖鑑、存檔）或選了魚時，Esc 先把它們關閉，不開選單。
    /// 開啟時暫停日夜週期（水質與它共用暫停），關閉時還原原本的暫停狀態。離開遊戲前先存檔，再結束程式（Editor 中停止 Play）。
    /// 攝影模式、造景模式與商店開啟時 Viewing map 不啟用，它們自己的 Esc 行為不受影響。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(130)]
    public sealed class PauseMenuUI : MonoBehaviour
    {
        [SerializeField] private GameSave save;
        [SerializeField] private AquariumDayCycle dayCycle;
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private UIDocument document;

        private InputAction pauseAction;
        private VisualElement overlay;
        private bool pausedBefore;

        /// <summary>結束程式的方式；驗證時替換成記錄呼叫，不真的結束。</summary>
        public static Action QuitAction = DefaultQuit;

        public bool IsOpen { get; private set; }

        public void Configure(GameSave gameSave, AquariumDayCycle cycle, InputActionAsset input, UIDocument uiDocument)
        {
            save = gameSave;
            dayCycle = cycle;
            inputActions = input;
            document = uiDocument;
        }

        private void OnEnable()
        {
            if (inputActions != null)
            {
                pauseAction = inputActions.FindAction("Viewing/Pause");
                if (pauseAction != null) pauseAction.performed += OnPause;
            }
            BuildUI();
            Hide();
        }

        private void OnDisable()
        {
            if (pauseAction != null) pauseAction.performed -= OnPause;
            if (IsOpen) SetOpen(false);
        }

        private void OnPause(InputAction.CallbackContext context) => HandleEscape();

        /// <summary>Esc：先關閉開著的面板或取消選魚；都沒有時切換暫停選單。回傳是否開啟了選單。</summary>
        public bool HandleEscape()
        {
            if (IsOpen)
            {
                SetOpen(false);
                return false;
            }
            if (CloseOpenPanels()) return false;
            SetOpen(true);
            return true;
        }

        /// <summary>關閉所有開著的面板與資訊卡；回傳是否有關閉任何東西。</summary>
        public bool CloseOpenPanels()
        {
            var closed = false;
            var maintenance = GetComponent<MaintenanceUI>();
            if (maintenance != null && maintenance.IsOpen) { maintenance.SetOpen(false); closed = true; }
            var commissions = GetComponent<CommissionUI>();
            if (commissions != null && commissions.IsOpen) { commissions.SetOpen(false); closed = true; }
            var settings = GetComponent<GraphicsSettingsUI>();
            if (settings != null && settings.IsOpen) { settings.SetOpen(false); closed = true; }
            var album = GetComponent<PhotoAlbumUI>();
            if (album != null && album.IsOpen) { album.SetOpen(false); closed = true; }
            var encyclopedia = GetComponent<EncyclopediaUI>();
            if (encyclopedia != null && encyclopedia.IsOpen) { encyclopedia.SetOpen(false); closed = true; }
            var saves = GetComponent<SaveSlotUI>();
            if (saves != null && saves.IsOpen) { saves.SetOpen(false); closed = true; }
            if (FishSelection.Active != null && FishSelection.Active.Selected != null) { FishSelection.Active.Clear(); closed = true; }
            return closed;
        }

        public void SetOpen(bool open)
        {
            if (open == IsOpen) return;
            IsOpen = open;
            if (open)
            {
                pausedBefore = dayCycle != null && dayCycle.Paused;
                if (dayCycle != null) dayCycle.Paused = true;
                overlay?.EnableInClassList("shop-visible", true);
            }
            else
            {
                if (dayCycle != null) dayCycle.Paused = pausedBefore;
                Hide();
            }
        }

        private void Hide() => overlay?.EnableInClassList("shop-visible", false);

        private void BuildUI()
        {
            if (document == null || document.rootVisualElement == null) return;
            var root = document.rootVisualElement;
            overlay = root.Q<VisualElement>("pause-overlay");
            Bind(root, "pause-resume", () => SetOpen(false));
            Bind(root, "pause-settings", () => OpenPanel(() => GetComponent<GraphicsSettingsUI>()?.SetOpen(true)));
            Bind(root, "pause-saves", () => OpenPanel(() => GetComponent<SaveSlotUI>()?.SetOpen(true)));
            Bind(root, "pause-quit", Quit);
        }

        private static void Bind(VisualElement root, string name, Action action)
        {
            var button = root.Q<Button>(name);
            if (button != null) button.clicked += action;
        }

        private void OpenPanel(Action open)
        {
            SetOpen(false);
            open();
        }

        /// <summary>離開遊戲：先存檔再結束（Editor 中停止 Play）。</summary>
        public void Quit()
        {
            if (save != null && save.isActiveAndEnabled) save.SaveNow();
            SetOpen(false);
            QuitAction?.Invoke();
        }

        private static void DefaultQuit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}

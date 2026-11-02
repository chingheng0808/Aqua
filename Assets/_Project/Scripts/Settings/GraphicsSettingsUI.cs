using System.Collections.Generic;
using Aquarium.Shop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Aquarium.Settings
{
    /// <summary>
    /// 設定面板（AQ-123）：與商店 UI 共用同一份 UIDocument 與樣式，選擇畫質等級與幀率上限，顯示目前 FPS；
    /// 以及主音量、環境、設備、介面的音量與靜音（AQ-135）。
    /// O 鍵（Viewing map 的 ToggleSettings）或右上角按鈕開關；與維護面板在同一個位置，開啟其中一個時關閉另一個。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(120)]
    public sealed class GraphicsSettingsUI : MonoBehaviour
    {
        private static readonly string[] QualityNames = { "低", "中", "高" };

        [SerializeField] private PlayerGraphicsSettings settings;
        [SerializeField] private MaintenanceUI maintenance;
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private UIDocument document;
        [SerializeField] private PlayerAudioSettings audioSettings;

        private readonly List<Button> qualityButtons = new List<Button>();
        private readonly List<Button> frameRateButtons = new List<Button>();
        private InputAction toggleAction;
        private VisualElement panel;
        private Label fpsLabel;
        private float nextRefresh;

        public bool IsOpen { get; private set; }

        public void Configure(PlayerGraphicsSettings graphics, MaintenanceUI maintenanceUI, InputActionAsset input, UIDocument uiDocument,
            PlayerAudioSettings audio = null)
        {
            audioSettings = audio;
            settings = graphics;
            maintenance = maintenanceUI;
            inputActions = input;
            document = uiDocument;
        }

        private void OnEnable()
        {
            if (inputActions != null)
            {
                toggleAction = inputActions.FindAction("Viewing/ToggleSettings");
                if (toggleAction != null) toggleAction.performed += OnToggle;
            }
            if (settings != null) settings.Changed += Refresh;
            BuildUI();
            SetOpen(false);
        }

        private void OnDisable()
        {
            if (toggleAction != null) toggleAction.performed -= OnToggle;
            if (settings != null) settings.Changed -= Refresh;
        }

        private void OnToggle(InputAction.CallbackContext context) => SetOpen(!IsOpen);

        public void SetOpen(bool open)
        {
            IsOpen = open;
            panel?.EnableInClassList("shop-visible", open);
            if (open)
            {
                if (maintenance != null && maintenance.IsOpen) maintenance.SetOpen(false);
                Refresh();
            }
        }

        private void Update()
        {
            if (!IsOpen) return;
            // 維護面板在同一個位置：它被打開時關閉設定面板。
            if (maintenance != null && maintenance.IsOpen)
            {
                SetOpen(false);
                return;
            }
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.5f;
            RefreshFps();
        }

        private void BuildUI()
        {
            if (document == null || document.rootVisualElement == null) return;
            var root = document.rootVisualElement;
            panel = root.Q<VisualElement>("settings-panel");
            fpsLabel = root.Q<Label>("settings-fps");
            var open = root.Q<Button>("settings-open");
            if (open != null)
            {
                open.clicked -= ToggleFromButton;
                open.clicked += ToggleFromButton;
            }
            var close = root.Q<Button>("settings-close");
            if (close != null)
            {
                close.clicked -= CloseFromButton;
                close.clicked += CloseFromButton;
            }

            qualityButtons.Clear();
            var quality = root.Q<VisualElement>("settings-quality");
            if (quality != null)
            {
                quality.Clear();
                for (var i = 0; i < QualityNames.Length; i++)
                {
                    var level = (GraphicsQuality)i;
                    qualityButtons.Add(AddOption(quality, QualityNames[i], () => settings?.SetQuality(level)));
                }
            }
            frameRateButtons.Clear();
            var frameRate = root.Q<VisualElement>("settings-framerate");
            if (frameRate != null)
            {
                frameRate.Clear();
                foreach (var rate in PlayerGraphicsSettings.FrameRates)
                {
                    var value = rate;
                    frameRateButtons.Add(AddOption(frameRate, value > 0 ? $"{value} fps" : "無限制", () => settings?.SetFrameRate(value)));
                }
            }
            BuildAudioUI(root);
            Aquarium.Wallpaper.WallpaperSettingsUI.Build(panel);
            ConstrainSettingsPanel();
            Refresh();
        }

        private void ConstrainSettingsPanel()
        {
            if (panel == null) return;
            panel.style.maxHeight = new Length(82, LengthUnit.Percent);
            var body = panel.Q<ScrollView>("settings-scroll");
            if (body == null)
            {
                body = new ScrollView { name = "settings-scroll" };
                body.style.flexShrink = 1;
                body.style.minHeight = 0;
                panel.Add(body);
            }
            foreach (var child in new List<VisualElement>(panel.Children()))
                if (child != body && !child.ClassListContains("shop-header")) body.Add(child);
        }

        /// <summary>音量（AQ-135）：四組音量滑桿（數值顯示在標籤上）與靜音。</summary>
        private void BuildAudioUI(VisualElement root)
        {
            var container = root.Q<VisualElement>("settings-audio");
            if (container == null) return;
            container.Clear();
            if (audioSettings == null) return;
            for (var i = 0; i < PlayerAudioSettings.ChannelNames.Length; i++)
            {
                var channel = (AudioChannel)i;
                var name = PlayerAudioSettings.ChannelNames[i];
                var slider = new Slider(0f, 1f) { value = audioSettings.Volume(channel) };
                slider.AddToClassList("settings-volume");
                slider.label = $"{name} {slider.value * 100f:F0}%";
                slider.RegisterValueChangedCallback(evt =>
                {
                    slider.label = $"{name} {evt.newValue * 100f:F0}%";
                    audioSettings.SetVolume(channel, evt.newValue);
                });
                container.Add(slider);
            }
            var mute = new Toggle("靜音") { value = audioSettings.Muted };
            mute.AddToClassList("settings-volume");
            mute.RegisterValueChangedCallback(evt => audioSettings.SetMuted(evt.newValue));
            container.Add(mute);
        }

        private static Button AddOption(VisualElement parent, string text, System.Action onClick)
        {
            var button = new Button(onClick) { text = text };
            button.AddToClassList("shop-tab");
            parent.Add(button);
            return button;
        }

        private void ToggleFromButton() => SetOpen(!IsOpen);
        private void CloseFromButton() => SetOpen(false);

        private void Refresh()
        {
            if (settings == null) return;
            for (var i = 0; i < qualityButtons.Count; i++)
                qualityButtons[i].EnableInClassList("shop-active", i == (int)settings.Quality);
            for (var i = 0; i < frameRateButtons.Count && i < PlayerGraphicsSettings.FrameRates.Length; i++)
                frameRateButtons[i].EnableInClassList("shop-active", PlayerGraphicsSettings.FrameRates[i] == settings.FrameRate);
            RefreshFps();
        }

        private void RefreshFps()
        {
            if (fpsLabel != null && settings != null) fpsLabel.text = $"目前 {settings.CurrentFps:F0} fps";
        }
    }
}

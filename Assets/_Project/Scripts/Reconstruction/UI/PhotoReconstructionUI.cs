using System;
using System.Collections.Generic;
using Aquarium.Shop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Aquarium.Reconstruction.UI
{
    /// <summary>
    /// 照片重建的畫面（AQ-164、165、167、168、169、170）：左上角「照片重建」開啟。
    /// 照片與缸角 → 辨識中 → 清單確認 → 位置確認 → 外觀確認 → 預覽與套用，可以前後切換而不遺失修訂；
    /// 流程由 PhotoReconstructionFlow 管理，任何失敗或取消都不修改目前的魚缸（預覽在 ScenePreviewSession 中原地顯示並暫停存檔）。
    /// 介面是執行期建立的 UIDocument（不改共用的商店 UXML），開啟時暫停所有快捷鍵。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class PhotoReconstructionUI : MonoBehaviour
    {
        [SerializeField] private GameSave save;
        [SerializeField] private PanelSettings panelSettings;
        [SerializeField] private ReconstructionServiceSettings service;
        [SerializeField] private InputActionAsset inputActions;

        private static readonly Color Panel = new Color(0.08f, 0.11f, 0.12f, 0.94f);
        private static readonly Color Accent = new Color(0.36f, 0.78f, 0.74f);

        private UIDocument document;
        private VisualElement overlay;
        private VisualElement body;
        private VisualElement footer;
        private Label title;
        private Label steps;
        private readonly List<InputActionMap> pausedMaps = new List<InputActionMap>();

        private PhotoReconstructionFlow flow;
        private ScenePreviewSession preview;
        private string sessionId;
        private string screen;
        private float screenStarted;
        private int screenEdits;

        public bool IsOpen { get; private set; }
        public PhotoReconstructionFlow Flow => flow;

        public void Configure(GameSave gameSave, PanelSettings panel, ReconstructionServiceSettings serviceSettings, InputActionAsset input)
        {
            save = gameSave;
            panelSettings = panel;
            service = serviceSettings;
            inputActions = input;
        }

        private void OnEnable()
        {
            if (panelSettings == null) return;
            var go = new GameObject("__PhotoReconstructionUI") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            document = go.AddComponent<UIDocument>();
            document.panelSettings = panelSettings;
            document.sortingOrder = 40;
            var root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            // 與商店共用同一個 PanelSettings 時，各文件的根元素是並排的兄弟元素，不會自動撐滿畫面。
            root.style.position = Position.Absolute;
            root.style.left = root.style.right = root.style.top = root.style.bottom = 0;
            Aquarium.UI.RuntimeFont.Apply(root);

            var open = MakeButton("照片重建", () => SetOpen(!IsOpen));
            open.AddToClassList("aq-button-pill");
            open.style.marginLeft = 0;
            open.style.position = Position.Absolute;
            open.style.left = 16;
            open.style.top = 16;
            root.Add(open);

            overlay = new VisualElement { style = { position = Position.Absolute, left = 0, right = 0, top = 0, bottom = 0, display = DisplayStyle.None } };
            var header = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, backgroundColor = Panel, paddingLeft = 16, paddingRight = 16, height = 44, flexShrink = 0 } };
            title = new Label { style = { fontSize = 18, color = Color.white, unityFontStyleAndWeight = FontStyle.Bold, marginRight = 24 } };
            steps = new Label { style = { fontSize = 13, color = new Color(1, 1, 1, 0.7f), flexGrow = 1 } };
            header.Add(title);
            header.Add(steps);
            header.Add(MakeButton("關閉", Close));
            body = new VisualElement { style = { flexGrow = 1, flexDirection = FlexDirection.Row } };
            footer = new VisualElement { style = { flexDirection = FlexDirection.Row, justifyContent = Justify.FlexEnd, alignItems = Align.Center, backgroundColor = Panel, paddingLeft = 16, paddingRight = 16, height = 52, flexShrink = 0 } };
            overlay.Add(header);
            overlay.Add(body);
            overlay.Add(footer);
            root.Add(overlay);
        }

        private void OnDisable()
        {
            pendingPreview = -1f;
            if (IsOpen) Close();
            if (document != null) Destroy(document.gameObject);
        }

        public void SetOpen(bool open)
        {
            if (open == IsOpen) return;
            if (!open)
            {
                Close();
                return;
            }
            IsOpen = true;
            overlay.style.display = DisplayStyle.Flex;
            PauseShortcuts();
            if (flow == null || flow.State == ReconstructionState.Applied || flow.State == ReconstructionState.Cancelled)
            {
                flow = new PhotoReconstructionFlow();
                preview = new ScenePreviewSession(save);
                sessionId = Guid.NewGuid().ToString("N").Substring(0, 8);
                ResetCalibration();
                ReconstructionMetrics.Log(sessionId, "start");
            }
            Render();
        }

        /// <summary>關閉：取消辨識或預覽，目前的魚缸回到開啟前（已套用的除外）。</summary>
        private void Close()
        {
            pendingPreview = -1f;
            if (!IsOpen) return;
            IsOpen = false;
            cancelRequested = true;
            recognitionGeneration++;
            if (preview != null && preview.Active) preview.Cancel();
            if (flow != null && flow.State != ReconstructionState.Applied)
            {
                LeaveScreen();
                ReconstructionMetrics.Log(sessionId, "abandon", flow.State.ToString());
                flow.Cancel();
            }
            overlay.style.display = DisplayStyle.None;
            ResumeShortcuts();
            ReleasePhoto();
        }

        /// <summary>依目前的狀態重畫畫面。</summary>
        private void Render()
        {
            body.Clear();
            footer.Clear();
            body.style.backgroundColor = new Color(0, 0, 0, 0);
            var state = flow.State;
            steps.text = StepText(state);
            switch (state)
            {
                case ReconstructionState.Calibrating:
                case ReconstructionState.Cancelled:
                    EnterScreen("photo");
                    RenderCalibration();
                    break;
                case ReconstructionState.Recognizing:
                    EnterScreen("recognizing");
                    RenderRecognizing();
                    break;
                case ReconstructionState.Failed:
                    RenderFailure();
                    break;
                case ReconstructionState.AwaitingInventoryReview:
                    EnterScreen("inventory");
                    RenderInventory();
                    break;
                case ReconstructionState.AwaitingPlacementReview:
                    EnterScreen("placement");
                    RenderPlacement();
                    break;
                case ReconstructionState.AwaitingLookReview:
                    EnterScreen("look");
                    RenderLook();
                    break;
                case ReconstructionState.ReadyForPreview:
                    EnterScreen("preview");
                    RenderPreview();
                    break;
                case ReconstructionState.Applied:
                    RenderApplied();
                    break;
            }
            // 內建欄位（下拉選單、數值、勾選、滑桿）的標籤預設是深色，在深色面板上看不清楚。
            overlay.Query(className: "unity-base-field__label").ForEach(label => label.style.color = new Color(1f, 1f, 1f, 0.85f));
        }

        private static string StepText(ReconstructionState state)
        {
            var names = new[] { "照片與缸角", "辨識", "清單", "位置", "外觀", "預覽" };
            var current = state switch
            {
                ReconstructionState.Recognizing or ReconstructionState.Failed => 1,
                ReconstructionState.AwaitingInventoryReview => 2,
                ReconstructionState.AwaitingPlacementReview => 3,
                ReconstructionState.AwaitingLookReview => 4,
                ReconstructionState.ReadyForPreview or ReconstructionState.Applied => 5,
                _ => 0,
            };
            var parts = new string[names.Length];
            for (var i = 0; i < names.Length; i++) parts[i] = i == current ? $"<b>{i + 1}. {names[i]}</b>" : $"{i + 1}. {names[i]}";
            return string.Join("　›　", parts);
        }

        // ------------------------------------------------------------------
        // 共用
        // ------------------------------------------------------------------

        private void Go(ReconstructionState to)
        {
            if (!flow.TryTransition(to)) return;
            if (!CanPreview)
            {
                pendingPreview = -1f;
                preview?.Cancel();
            }
            Render();
        }

        private void EnterScreen(string name)
        {
            if (screen == name) return;
            LeaveScreen();
            screen = name;
            screenStarted = Time.realtimeSinceStartup;
            screenEdits = 0;
        }

        private void LeaveScreen()
        {
            if (screen == null) return;
            ReconstructionMetrics.Log(sessionId, "screen", screen, Time.realtimeSinceStartup - screenStarted, screenEdits);
            screen = null;
        }

        private void Edited()
        {
            screenEdits++;
            if (flow?.Draft != null) DraftStore.SaveRevision(flow.Draft);
        }

        private static Button MakeButton(string text, Action click, bool primary = false)
        {
            var button = new Button(click) { text = text };
            button.style.marginLeft = 6;
            button.style.height = 30;
            // 外觀由共用主題 AquariumTokens.uss 的 aq-button 提供；不寫行內顏色，hover／停用狀態才會生效。
            button.AddToClassList("aq-button");
            if (primary) button.AddToClassList("aq-button-primary");
            return button;
        }

        private static Label Text(string text, int size = 13, float alpha = 0.9f)
        {
            var label = new Label(text) { style = { fontSize = size, color = new Color(1, 1, 1, alpha), whiteSpace = WhiteSpace.Normal, marginBottom = 4 } };
            label.enableRichText = true;
            return label;
        }

        private static VisualElement Column(float widthPercent, bool opaque = true)
        {
            var column = new VisualElement { style = { width = Length.Percent(widthPercent), paddingLeft = 16, paddingRight = 16, paddingTop = 12, paddingBottom = 12 } };
            if (opaque) column.style.backgroundColor = Panel;
            return column;
        }

        private void PauseShortcuts()
        {
            pausedMaps.Clear();
            if (inputActions == null) return;
            foreach (var map in inputActions.actionMaps)
                if (map.enabled)
                {
                    map.Disable();
                    pausedMaps.Add(map);
                }
        }

        private void ResumeShortcuts()
        {
            foreach (var map in pausedMaps) map.Enable();
            pausedMaps.Clear();
        }

        /// <summary>
        /// 以照片（本機校正圖）為背景的圖片元件，依寬高比縮放；回傳的 content 是圖片實際範圍，子元素以 0..1 比例定位。
        /// </summary>
        private static VisualElement FittedImage(Texture texture, VisualElement container, out VisualElement content)
        {
            var frame = new VisualElement { style = { flexGrow = 1, alignItems = Align.Center, justifyContent = Justify.Center } };
            var inner = new VisualElement { style = { backgroundImage = new StyleBackground(texture as Texture2D) } };
            frame.Add(inner);
            frame.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                if (texture == null) return;
                var size = frame.contentRect.size;
                var scale = Mathf.Min(size.x / texture.width, size.y / texture.height);
                inner.style.width = texture.width * scale;
                inner.style.height = texture.height * scale;
            });
            container.Add(frame);
            content = inner;
            return frame;
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Aquarium.Lighting;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace Aquarium.Viewing
{
    /// <summary>
    /// 攝影模式（AQ-132）：K 進入／離開。進入時暫停遊戲時間、隱藏其他 UI，畫面右側顯示攝影面板：
    /// 視角（正面、微距、跟拍、作品構圖）、焦距（視野角）、景深（對焦距離、光圈）、曝光、日夜時刻、凍結動作。
    /// 景深與曝光以本物件的執行期 Volume（高優先權）覆寫，不修改場景或 URP 資產；離開時全部還原。
    /// 拍照時先隱藏面板一幀再擷取，輸出含後製、不含 UI 的 PNG 到 persistentDataPath/Photos，不覆寫開發用的 Screenshots/latest.png。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PhotoMode : MonoBehaviour
    {
        public const string PhotoMapName = "Photo";

        [SerializeField] private AquariumCameraRig cameraRig;
        [SerializeField] private AquariumDayCycle dayCycle;
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private PanelSettings panelSettings;
        [Tooltip("攝影 Volume 的優先權：高於場景與觀賞模式的後製")]
        [SerializeField] private float volumePriority = 50f;

        /// <summary>進入攝影模式前的狀態，離開時還原。</summary>
        private struct Snapshot
        {
            public bool HasDayCycle;
            public float Hour;
            public bool Paused;
            public float TimeScale;
            public bool HasRig;
            public ViewMode Mode;
        }

        private Snapshot snapshot;
        private readonly Dictionary<CinemachineCamera, float> originalFov = new Dictionary<CinemachineCamera, float>();
        private readonly List<(UIDocument document, DisplayStyle display)> hiddenDocuments = new List<(UIDocument, DisplayStyle)>();
        private readonly List<InputActionMap> pausedMaps = new List<InputActionMap>();
        private InputAction toggleAction, exitAction, captureAction;
        private Volume volume;
        private VolumeProfile profile;
        private DepthOfField dof;
        private ColorAdjustments color;
        private UIDocument panelDocument;
        private VisualElement panel;
        private Label message;
        private bool capturing;
        private float baseExposure;

        /// <summary>場景中啟用的攝影模式；沒有時為 null。</summary>
        public static PhotoMode Active { get; private set; }

        public bool IsActive { get; private set; }
        public float FieldOfView { get; private set; } = 40f;
        public bool DepthOfFieldEnabled { get; private set; }
        public float FocusDistance { get; private set; } = 0.4f;
        public float Aperture { get; private set; } = 2.8f;
        public float Exposure { get; private set; }
        public bool FreezeMotion { get; private set; }
        public string LastPhotoPath { get; private set; } = string.Empty;

        /// <summary>拍好一張相片時觸發（參數：相片路徑、縮圖路徑、拍攝時的視角）；相簿（AQ-130）由此登記。</summary>
        public event Action<string, string, ViewMode> PhotoTaken;

        /// <summary>縮圖的寬度（像素）。</summary>
        public const int ThumbnailWidth = 320;

        /// <summary>縮圖的資料夾。</summary>
        public static string ThumbnailDirectory => Path.Combine(PhotoDirectory, "Thumbnails");

        /// <summary>目前的視角（沒有觀賞攝影機時為正面）。</summary>
        public ViewMode CurrentView => cameraRig != null ? cameraRig.Mode : ViewMode.Front;
        /// <summary>進入或離開時觸發。</summary>
        public event Action<bool> ActiveChanged;

        /// <summary>玩家相片的資料夾。</summary>
        public static string PhotoDirectory => Path.Combine(Application.persistentDataPath, "Photos");

        public void Configure(AquariumCameraRig rig, AquariumDayCycle cycle, InputActionAsset input, PanelSettings panelSettingsAsset)
        {
            cameraRig = rig;
            dayCycle = cycle;
            inputActions = input;
            panelSettings = panelSettingsAsset;
        }

        private void OnEnable()
        {
            Active = this;
            if (inputActions == null) return;
            toggleAction = inputActions.FindAction("Viewing/TogglePhoto");
            exitAction = inputActions.FindAction(PhotoMapName + "/Exit");
            captureAction = inputActions.FindAction(PhotoMapName + "/Capture");
            if (toggleAction != null) toggleAction.performed += OnToggle;
            if (exitAction != null) exitAction.performed += OnExit;
            if (captureAction != null) captureAction.performed += OnCapture;
        }

        private void OnDisable()
        {
            if (toggleAction != null) toggleAction.performed -= OnToggle;
            if (exitAction != null) exitAction.performed -= OnExit;
            if (captureAction != null) captureAction.performed -= OnCapture;
            if (IsActive) Exit();
            if (Active == this) Active = null;
        }

        private void OnToggle(InputAction.CallbackContext context)
        {
            if (!IsActive) Enter();
        }

        private void OnExit(InputAction.CallbackContext context) => Exit();
        private void OnCapture(InputAction.CallbackContext context) => Capture();

        /// <summary>進入攝影模式：記下目前狀態、暫停遊戲時間、隱藏其他 UI、顯示攝影面板。</summary>
        public void Enter()
        {
            if (IsActive) return;
            IsActive = true;
            snapshot = new Snapshot { TimeScale = Time.timeScale };
            if (dayCycle != null)
            {
                snapshot.HasDayCycle = true;
                snapshot.Hour = dayCycle.Hour;
                snapshot.Paused = dayCycle.Paused;
                dayCycle.Paused = true;
            }
            if (cameraRig != null)
            {
                snapshot.HasRig = true;
                snapshot.Mode = cameraRig.Mode;
                var lens = cameraRig.CameraFor(cameraRig.Mode);
                if (lens != null) FieldOfView = lens.Lens.FieldOfView;
            }
            Exposure = 0f;
            // 對焦距離從觀賞攝影機目前的對焦開始（微距模式持續追焦），開啟景深時不會整張失焦。
            var shots = FindAnyObjectByType<FishShotController>();
            if (shots != null) FocusDistance = Mathf.Clamp(shots.CurrentFocusDistance, 0.05f, 3f);
            DepthOfFieldEnabled = false;
            FreezeMotion = false;
            // 曝光以目前畫面的曝光為基準加減，不覆蓋場景本來的調色。
            var stack = VolumeManager.instance.stack;
            var current = stack != null ? stack.GetComponent<ColorAdjustments>() : null;
            baseExposure = current != null ? current.postExposure.value : 0f;
            EnsureVolume();
            ApplyVolume();
            PauseInput();
            HideOtherDocuments();
            ShowPanel(true);
            ActiveChanged?.Invoke(true);
        }

        /// <summary>離開攝影模式：還原所有暫時的設定。</summary>
        public void Exit()
        {
            if (!IsActive) return;
            IsActive = false;
            // 只在凍結過時才寫回：編輯模式中設定 Time.timeScale 會寫進 ProjectSettings。
            if (!Mathf.Approximately(Time.timeScale, snapshot.TimeScale)) Time.timeScale = snapshot.TimeScale;
            if (snapshot.HasDayCycle && dayCycle != null)
            {
                dayCycle.Hour = snapshot.Hour;
                dayCycle.Paused = snapshot.Paused;
                dayCycle.Apply();
            }
            foreach (var pair in originalFov)
                if (pair.Key != null) SetFov(pair.Key, pair.Value);
            originalFov.Clear();
            if (snapshot.HasRig && cameraRig != null && cameraRig.Mode != snapshot.Mode) cameraRig.SetMode(snapshot.Mode);
            ReleaseVolume();
            ShowPanel(false);
            RestoreDocuments();
            ResumeInput();
            ActiveChanged?.Invoke(false);
        }

        // ------------------------------------------------------------------
        // 參數（面板與驗證共用）

        public void SetView(ViewMode mode)
        {
            if (!IsActive || cameraRig == null) return;
            cameraRig.SetMode(mode);
            var lens = cameraRig.CameraFor(mode);
            if (lens != null) FieldOfView = lens.Lens.FieldOfView;
        }

        /// <summary>目前視角攝影機的視野角（度）；離開時還原。</summary>
        public void SetFieldOfView(float degrees)
        {
            FieldOfView = Mathf.Clamp(degrees, 5f, 80f);
            if (!IsActive || cameraRig == null) return;
            var lens = cameraRig.CameraFor(cameraRig.Mode);
            if (lens == null) return;
            if (!originalFov.ContainsKey(lens)) originalFov[lens] = lens.Lens.FieldOfView;
            SetFov(lens, FieldOfView);
        }

        public void SetDepthOfField(bool enabled, float focusDistance, float aperture)
        {
            DepthOfFieldEnabled = enabled;
            FocusDistance = Mathf.Clamp(focusDistance, 0.05f, 3f);
            Aperture = Mathf.Clamp(aperture, 1f, 22f);
            ApplyVolume();
        }

        /// <summary>曝光補償（EV）。</summary>
        public void SetExposure(float ev)
        {
            Exposure = Mathf.Clamp(ev, -3f, 3f);
            ApplyVolume();
        }

        /// <summary>暫時預覽日夜時刻；離開時回到原本的時刻。</summary>
        public void SetHour(float hour)
        {
            if (!IsActive || dayCycle == null) return;
            dayCycle.Hour = hour;
            dayCycle.Apply();
        }

        /// <summary>凍結動作：魚、水草與粒子都停住（Time.timeScale = 0），方便構圖。</summary>
        public void SetFreeze(bool freeze)
        {
            FreezeMotion = freeze;
            if (IsActive) Time.timeScale = freeze ? 0f : snapshot.TimeScale;
        }

        private static void SetFov(CinemachineCamera camera, float fov)
        {
            var lens = camera.Lens;
            lens.FieldOfView = fov;
            camera.Lens = lens;
        }

        private void EnsureVolume()
        {
            if (profile != null) return;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.hideFlags = HideFlags.DontSave;
            dof = profile.Add<DepthOfField>(true);
            dof.mode.Override(DepthOfFieldMode.Bokeh);
            color = profile.Add<ColorAdjustments>(true);
            color.postExposure.overrideState = true;
            volume = GetComponent<Volume>();
            if (volume == null) volume = gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = volumePriority;
            volume.sharedProfile = profile;
        }

        private void ApplyVolume()
        {
            if (profile == null) return;
            volume.enabled = IsActive;
            color.postExposure.value = baseExposure + Exposure;
            // 景深關閉時也覆寫成關閉，觀賞模式（微距）的景深不會混進攝影模式。
            dof.mode.Override(DepthOfFieldEnabled ? DepthOfFieldMode.Bokeh : DepthOfFieldMode.Off);
            dof.focusDistance.Override(FocusDistance);
            dof.aperture.Override(Aperture);
            dof.focalLength.Override(Mathf.Lerp(150f, 35f, Mathf.InverseLerp(10f, 60f, FieldOfView)));
        }

        private void ReleaseVolume()
        {
            if (volume != null)
            {
                volume.sharedProfile = null;
                volume.enabled = false;
            }
            if (profile != null)
            {
                if (Application.isPlaying) Destroy(profile); else DestroyImmediate(profile);
            }
            profile = null;
            dof = null;
            color = null;
        }

        /// <summary>執行期 Volume 是否存在（驗證用）。</summary>
        public bool HasRuntimeVolume => profile != null && volume != null && volume.enabled;

        // ------------------------------------------------------------------
        // 輸入與 UI

        private void PauseInput()
        {
            pausedMaps.Clear();
            if (inputActions == null) return;
            foreach (var map in inputActions.actionMaps)
                if (map.enabled && map.name != PhotoMapName)
                {
                    pausedMaps.Add(map);
                    map.Disable();
                }
            inputActions.FindActionMap(PhotoMapName)?.Enable();
        }

        private void ResumeInput()
        {
            if (inputActions != null) inputActions.FindActionMap(PhotoMapName)?.Disable();
            foreach (var map in pausedMaps) map.Enable();
            pausedMaps.Clear();
        }

        private void HideOtherDocuments()
        {
            hiddenDocuments.Clear();
            // 包含 HideFlags 的執行期 UI（例如日夜週期的時刻標籤），只取場景中啟用的。
            foreach (var document in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (document == panelDocument || !document.gameObject.scene.IsValid() || !document.isActiveAndEnabled ||
                    document.rootVisualElement == null) continue;
                hiddenDocuments.Add((document, document.rootVisualElement.style.display.value));
                document.rootVisualElement.style.display = DisplayStyle.None;
            }
        }

        private void RestoreDocuments()
        {
            foreach (var (document, display) in hiddenDocuments)
                if (document != null && document.rootVisualElement != null) document.rootVisualElement.style.display = display;
            hiddenDocuments.Clear();
        }

        /// <summary>被隱藏的其他 UI 數量（驗證用）。</summary>
        public int HiddenDocumentCount => hiddenDocuments.Count;

        // ------------------------------------------------------------------
        // 拍照

        /// <summary>下一張相片的路徑：PhotoDirectory/Aquarium_年月日_時分秒(_序號).png。</summary>
        public static string NextPhotoPath(DateTime now)
        {
            Directory.CreateDirectory(PhotoDirectory);
            var stem = $"Aquarium_{now:yyyyMMdd_HHmmss}";
            var path = Path.Combine(PhotoDirectory, stem + ".png");
            for (var i = 2; File.Exists(path); i++) path = Path.Combine(PhotoDirectory, $"{stem}_{i}.png");
            return path;
        }

        /// <summary>拍照：隱藏面板一幀後擷取（含後製、不含 UI）。</summary>
        public void Capture()
        {
            if (!IsActive || capturing || !Application.isPlaying) return;
            StartCoroutine(CaptureRoutine());
        }

        private IEnumerator CaptureRoutine()
        {
            capturing = true;
            var path = NextPhotoPath(DateTime.Now);
            if (panel != null) panel.style.display = DisplayStyle.None;
            // 下一幀畫面已經沒有面板；在該幀結束時擷取（含後製與 UI 疊加層，面板已隱藏）。
            yield return null;
            yield return new WaitForEndOfFrame();
            var shot = ScreenCapture.CaptureScreenshotAsTexture();
            var thumbnail = string.Empty;
            try
            {
                File.WriteAllBytes(path, shot.EncodeToPNG());
                thumbnail = SaveThumbnail(shot, path);
            }
            finally
            {
                Destroy(shot);
            }
            yield return null;
            if (panel != null && IsActive) panel.style.display = DisplayStyle.Flex;
            capturing = false;
            LastPhotoPath = path;
            if (message != null) message.text = $"已儲存：{Path.GetFileName(path)}";
            PhotoTaken?.Invoke(path, thumbnail, CurrentView);
        }

        /// <summary>以雙線性取樣縮小成寬 <see cref="ThumbnailWidth"/> 的 JPG，回傳路徑。</summary>
        public static string SaveThumbnail(Texture2D source, string photoPath)
        {
            Directory.CreateDirectory(ThumbnailDirectory);
            var width = Mathf.Min(ThumbnailWidth, source.width);
            var height = Mathf.Max(1, Mathf.RoundToInt(source.height * (float)width / source.width));
            var thumbnail = new Texture2D(width, height, TextureFormat.RGB24, false);
            var pixels = new Color[width * height];
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                pixels[y * width + x] = source.GetPixelBilinear((x + 0.5f) / width, (y + 0.5f) / height);
            thumbnail.SetPixels(pixels);
            thumbnail.Apply();
            var path = Path.Combine(ThumbnailDirectory, Path.GetFileNameWithoutExtension(photoPath) + ".jpg");
            File.WriteAllBytes(path, thumbnail.EncodeToJPG(85));
            if (Application.isPlaying) Destroy(thumbnail); else DestroyImmediate(thumbnail);
            return path;
        }

        private void ShowPanel(bool show)
        {
            if (show) BuildPanel();
            if (panel != null) panel.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>每次進入時重建面板內容，滑桿從目前的數值開始。</summary>
        private void BuildPanel()
        {
            if (panelSettings == null || !Application.isPlaying) return;
            if (panelDocument == null)
            {
                var host = new GameObject("__PhotoModePanel") { hideFlags = HideFlags.DontSave };
                host.transform.SetParent(transform, false);
                panelDocument = host.AddComponent<UIDocument>();
                panelDocument.panelSettings = panelSettings;
                panelDocument.sortingOrder = 30;
            }
            var root = panelDocument.rootVisualElement;
            root.Clear();
            root.pickingMode = PickingMode.Ignore;
            UI.RuntimeFont.Apply(root);

            panel = new VisualElement();
            panel.style.position = Position.Absolute;
            panel.style.right = 16;
            panel.style.top = 16;
            panel.style.width = 300;
            panel.style.paddingLeft = panel.style.paddingRight = panel.style.paddingTop = panel.style.paddingBottom = 16;
            panel.style.backgroundColor = new Color(16f / 255f, 20f / 255f, 22f / 255f, 1f);
            panel.style.borderTopLeftRadius = panel.style.borderTopRightRadius = panel.style.borderBottomLeftRadius = panel.style.borderBottomRightRadius = 16;
            panel.style.borderTopWidth = panel.style.borderBottomWidth = panel.style.borderLeftWidth = panel.style.borderRightWidth = 1;
            panel.style.borderTopColor = panel.style.borderBottomColor = panel.style.borderLeftColor = panel.style.borderRightColor = new Color(1f, 1f, 1f, 0.08f);
            root.Add(panel);

            var title = new Label("攝影模式（K／Esc 離開、空白鍵拍照）");
            title.style.fontSize = 14;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = new Color(0.92f, 0.94f, 0.93f);
            title.style.marginBottom = 6;
            panel.Add(title);

            var views = new VisualElement();
            views.style.flexDirection = FlexDirection.Row;
            views.style.flexWrap = Wrap.Wrap;
            foreach (var (label, mode) in new[] { ("正面", ViewMode.Front), ("微距", ViewMode.Macro), ("跟拍", ViewMode.Follow), ("作品構圖", ViewMode.Portrait) })
            {
                var view = new Button(() => SetView(mode)) { text = label };
                view.AddToClassList("aq-button");
                view.style.height = 28;
                views.Add(view);
            }
            panel.Add(views);

            AddSlider("視野角", 10f, 60f, FieldOfView, SetFieldOfView, "0°");
            var dofToggle = new Toggle("景深") { value = DepthOfFieldEnabled };
            dofToggle.RegisterValueChangedCallback(e => SetDepthOfField(e.newValue, FocusDistance, Aperture));
            Style(dofToggle);
            panel.Add(dofToggle);
            AddSlider("對焦", 0.05f, 1.5f, FocusDistance, v => SetDepthOfField(DepthOfFieldEnabled, v, Aperture), "0.00 m");
            AddSlider("光圈 f/", 1.4f, 16f, Aperture, v => SetDepthOfField(DepthOfFieldEnabled, FocusDistance, v), "0.0");
            AddSlider("曝光", -2f, 2f, 0f, SetExposure, "+0.0 EV;-0.0 EV;0 EV");
            AddSlider("時刻", 0f, 24f, dayCycle != null ? dayCycle.Hour : 12f, SetHour, "00.0 時");
            var freeze = new Toggle("凍結動作") { value = false };
            freeze.RegisterValueChangedCallback(e => SetFreeze(e.newValue));
            Style(freeze);
            panel.Add(freeze);

            var actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            actions.style.marginTop = 8;
            // 外觀由共用主題 AquariumTokens.uss 的 aq-button 提供。
            var capture = new Button(Capture) { text = "拍照" };
            capture.AddToClassList("aq-button");
            capture.AddToClassList("aq-button-primary");
            capture.style.height = 32;
            actions.Add(capture);
            var exit = new Button(Exit) { text = "離開" };
            exit.AddToClassList("aq-button");
            exit.style.height = 32;
            actions.Add(exit);
            panel.Add(actions);
            message = new Label();
            message.style.fontSize = 12;
            message.style.whiteSpace = WhiteSpace.Normal;
            message.style.color = new Color(0.59f, 0.9f, 0.78f);
            panel.Add(message);
        }

        /// <summary>滑桿：數值顯示在標籤上（輸入框在深色面板上看不清楚）。</summary>
        private void AddSlider(string label, float min, float max, float value, Action<float> onChange, string format = "0.##")
        {
            var slider = new Slider($"{label} {value.ToString(format)}", min, max) { value = value };
            slider.RegisterValueChangedCallback(e =>
            {
                slider.label = $"{label} {e.newValue.ToString(format)}";
                onChange(e.newValue);
            });
            Style(slider);
            slider.labelElement.style.minWidth = 140;
            panel.Add(slider);
        }

        private static void Style(VisualElement element)
        {
            element.style.color = new Color(0.86f, 0.9f, 0.88f);
            element.style.fontSize = 12;
            element.style.marginTop = 4;
        }
    }
}

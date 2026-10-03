using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Aquarium.Shop
{
    /// <summary>
    /// 相簿面板（AQ-130）：與商店 UI 共用同一份 UIDocument 與樣式，畫面左側列出攝影挑戰與相片縮圖（新的在前），
    /// 點縮圖放大預覽，可開啟原圖或刪除。L 鍵（Viewing/ToggleAlbum）或右上角按鈕開關；與委託面板同一個位置，開啟一個就關閉另一個。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(120)]
    public sealed class PhotoAlbumUI : MonoBehaviour
    {
        [SerializeField] private PhotoAlbum album;
        [SerializeField] private CommissionUI commissions;
        [SerializeField] private InputActionAsset inputActions;
        [SerializeField] private UIDocument document;

        private readonly List<Texture2D> loaded = new List<Texture2D>();
        private InputAction toggleAction;
        private VisualElement panel, preview;
        private ScrollView list;
        private Image previewImage;
        private Label previewCaption;
        private PhotoEntry previewEntry;
        private Texture2D previewTexture;

        public bool IsOpen { get; private set; }

        public void Configure(PhotoAlbum photoAlbum, CommissionUI commissionUI, InputActionAsset input, UIDocument uiDocument)
        {
            album = photoAlbum;
            commissions = commissionUI;
            inputActions = input;
            document = uiDocument;
        }

        private void OnEnable()
        {
            if (inputActions != null)
            {
                toggleAction = inputActions.FindAction("Viewing/ToggleAlbum");
                if (toggleAction != null) toggleAction.performed += OnToggle;
            }
            if (album != null) album.Changed += OnAlbumChanged;
            BuildUI();
            SetOpen(false);
        }

        private void OnDisable()
        {
            if (toggleAction != null) toggleAction.performed -= OnToggle;
            if (album != null) album.Changed -= OnAlbumChanged;
            ReleaseTextures();
        }

        private void OnToggle(InputAction.CallbackContext context) => SetOpen(!IsOpen);

        public void SetOpen(bool open)
        {
            IsOpen = open;
            panel?.EnableInClassList("shop-visible", open);
            if (open)
            {
                if (commissions != null && commissions.IsOpen) commissions.SetOpen(false);
                if (album != null) album.PruneMissing();
                Rebuild();
            }
            else ClosePreview();
        }

        private void Update()
        {
            // 委託面板在同一個位置：它被打開時關閉相簿。
            if (IsOpen && commissions != null && commissions.IsOpen) SetOpen(false);
        }

        private void OnAlbumChanged()
        {
            if (IsOpen) Rebuild();
        }

        private void BuildUI()
        {
            if (document == null || document.rootVisualElement == null) return;
            var root = document.rootVisualElement;
            panel = root.Q<VisualElement>("album-panel");
            list = root.Q<ScrollView>("album-list");
            preview = root.Q<VisualElement>("album-preview");
            previewImage = root.Q<Image>("album-preview-image");
            previewCaption = root.Q<Label>("album-preview-caption");
            Bind(root.Q<Button>("album-open"), () => SetOpen(!IsOpen));
            Bind(root.Q<Button>("album-close"), () => SetOpen(false));
            Bind(root.Q<Button>("album-preview-close"), ClosePreview);
            Bind(root.Q<Button>("album-preview-open"), OpenOriginal);
            Bind(root.Q<Button>("album-preview-delete"), DeletePreview);
        }

        private static void Bind(Button button, System.Action action)
        {
            if (button != null) button.clicked += action;
        }

        /// <summary>重建挑戰清單與縮圖（新的在前）；縮圖讀不到時略過。</summary>
        private void Rebuild()
        {
            if (list == null || album == null) return;
            ReleaseTextures();
            list.Clear();
            var heading = new Label("攝影挑戰");
            heading.AddToClassList("maint-section");
            list.Add(heading);
            foreach (var challenge in PhotoChallenges.All)
            {
                var done = album.IsCompleted(challenge.Id);
                var row = new Label($"{(done ? "✓" : "・")} {challenge.Title}（{challenge.Reward} 元）：{challenge.Description}");
                row.AddToClassList(done ? "comm-progress" : "comm-text");
                list.Add(row);
            }
            var photosHeading = new Label($"相片（{album.Photos.Count} 張；攝影模式按 K 拍照）");
            photosHeading.AddToClassList("maint-section");
            list.Add(photosHeading);
            var grid = new VisualElement();
            grid.AddToClassList("album-grid");
            for (var i = album.Photos.Count - 1; i >= 0; i--)
            {
                var entry = album.Photos[i];
                var texture = Load(File.Exists(entry.thumbnail) ? entry.thumbnail : entry.path);
                if (texture == null) continue;
                var thumb = new Button(() => OpenPreview(entry)) { text = string.Empty };
                thumb.AddToClassList("album-thumb");
                thumb.style.backgroundImage = new StyleBackground(texture);
                grid.Add(thumb);
            }
            list.Add(grid);
        }

        private Texture2D Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            var texture = new Texture2D(2, 2);
            if (!texture.LoadImage(File.ReadAllBytes(path)))
            {
                Destroy(texture);
                return null;
            }
            loaded.Add(texture);
            return texture;
        }

        private void OpenPreview(PhotoEntry entry)
        {
            if (preview == null || previewImage == null) return;
            if (previewTexture != null) Destroy(previewTexture);
            previewTexture = null;
            if (File.Exists(entry.path))
            {
                previewTexture = new Texture2D(2, 2);
                previewTexture.LoadImage(File.ReadAllBytes(entry.path));
            }
            previewEntry = entry;
            previewImage.image = previewTexture;
            if (previewCaption != null)
            {
                var names = new List<string>();
                foreach (var id in entry.challenges)
                    if (PhotoChallenges.TryGet(id, out var challenge)) names.Add(challenge.Title);
                var taken = System.DateTime.TryParse(entry.takenAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out var time)
                    ? time.ToLocalTime().ToString("yyyy/MM/dd HH:mm") : entry.takenAt;
                previewCaption.text = $"{taken}｜遊戲時刻 {entry.context.hour:00.0} 時｜評分 {entry.context.rating:F0}" +
                                      (names.Count > 0 ? $"｜完成：{string.Join("、", names)}" : string.Empty);
            }
            preview.EnableInClassList("shop-visible", true);
        }

        private void ClosePreview()
        {
            preview?.EnableInClassList("shop-visible", false);
            if (previewTexture != null) Destroy(previewTexture);
            previewTexture = null;
            previewEntry = null;
        }

        private void OpenOriginal()
        {
            if (previewEntry != null && File.Exists(previewEntry.path)) Application.OpenURL("file://" + previewEntry.path);
        }

        private void DeletePreview()
        {
            var entry = previewEntry;
            ClosePreview();
            if (album != null && entry != null) album.Delete(entry);
        }

        private void ReleaseTextures()
        {
            foreach (var texture in loaded)
                if (texture != null) Destroy(texture);
            loaded.Clear();
        }
    }
}

using System.Collections.Generic;
using Aquarium.Fish;
using Aquarium.Simulation;
using Aquarium.Viewing;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Aquarium.Shop
{
    /// <summary>
    /// 個體資訊卡（AQ-127）：顯示選取的魚的物種、健康、進食、目前行為與入缸時間；
    /// 「跟拍」把觀賞攝影機切到跟拍並鎖定這條魚，「下一條同種魚」依序切換。魚死亡或被撈出時自動關閉。
    /// 與商店 UI 共用同一份 UIDocument 與樣式。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(120)]
    public sealed class FishInfoUI : MonoBehaviour
    {
        [SerializeField] private FishSelection selection;
        [SerializeField] private AquariumGame game;
        [SerializeField] private AquariumCameraRig cameraRig;
        [SerializeField] private FishShotController shots;
        [SerializeField] private UIDocument document;
        [Tooltip("輸入暱稱時暫停這份 Input Actions 的所有快捷鍵（AQ-126）")]
        [SerializeField] private InputActionAsset inputActions;

        private VisualElement card;
        private Label title;
        private Label species;
        private Label info;
        private TextField nameField;
        private readonly List<InputActionMap> pausedMaps = new List<InputActionMap>();
        private float nextRefresh;

        public string Title => title != null ? title.text : string.Empty;
        public string Info => info != null ? info.text : string.Empty;
        public bool IsOpen { get; private set; }

        public void Configure(FishSelection fishSelection, AquariumGame aquariumGame, AquariumCameraRig rig, FishShotController shotController,
            UIDocument uiDocument, InputActionAsset input = null)
        {
            inputActions = input;
            selection = fishSelection;
            game = aquariumGame;
            cameraRig = rig;
            shots = shotController;
            document = uiDocument;
        }

        private void OnEnable()
        {
            if (selection != null) selection.Changed += OnSelectionChanged;
            BuildUI();
            OnSelectionChanged(selection != null ? selection.Selected : null);
        }

        private void OnDisable()
        {
            if (selection != null) selection.Changed -= OnSelectionChanged;
            ResumeShortcuts();
        }

        private void BuildUI()
        {
            if (document == null || document.rootVisualElement == null) return;
            var root = document.rootVisualElement;
            card = root.Q<VisualElement>("fish-card");
            title = root.Q<Label>("fish-card-title");
            info = root.Q<Label>("fish-card-info");
            species = root.Q<Label>("fish-card-species");
            nameField = root.Q<TextField>("fish-card-name");
            if (nameField != null)
            {
                nameField.maxLength = FishAgent.MaxNicknameLength;
                nameField.RegisterCallback<FocusInEvent>(_ => PauseShortcuts());
                nameField.RegisterCallback<FocusOutEvent>(_ => ResumeShortcuts());
                nameField.RegisterCallback<KeyDownEvent>(OnNameKey, TrickleDown.TrickleDown);
            }
            Bind(root.Q<Button>("fish-card-save"), RenameFromButton);
            Bind(root.Q<Button>("fish-card-close"), CloseFromButton);
            Bind(root.Q<Button>("fish-card-follow"), FollowFromButton);
            Bind(root.Q<Button>("fish-card-next"), NextFromButton);
        }

        private static void Bind(Button button, System.Action action)
        {
            if (button == null) return;
            button.clicked -= action;
            button.clicked += action;
        }

        private void CloseFromButton() => selection?.Clear();
        private void RenameFromButton() => Rename(nameField != null ? nameField.value : string.Empty);

        private void OnNameKey(KeyDownEvent e)
        {
            if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
            RenameFromButton();
            nameField?.Blur();
        }

        /// <summary>
        /// 輸入暱稱時暫停所有啟用中的 action map，B、M、J、Tab 等快捷鍵才不會在打字時觸發；離開輸入框後恢復。
        /// </summary>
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

        /// <summary>為選取的魚命名（按鈕、Enter 與驗證共用），回傳實際的暱稱；空白則取消命名。</summary>
        public string Rename(string value)
        {
            var fish = selection != null ? selection.Selected : null;
            if (fish == null) return string.Empty;
            fish.EnsureId();
            var result = fish.SetNickname(value);
            Refresh();
            return result;
        }
        private void FollowFromButton() => Follow();
        private void NextFromButton() => Next();

        /// <summary>跟拍目前選取的魚（按鈕與驗證共用）。</summary>
        public bool Follow()
        {
            var fish = selection != null ? selection.Selected : null;
            if (fish == null || shots == null || cameraRig == null) return false;
            shots.SetTarget(fish.transform);
            cameraRig.SetMode(ViewMode.Follow);
            return true;
        }

        /// <summary>選取下一條同種魚；跟拍中時攝影機也換過去。</summary>
        public void Next()
        {
            if (selection == null || selection.Selected == null) return;
            selection.Select(selection.NextSameSpecies(selection.Selected));
            if (cameraRig != null && cameraRig.Mode == ViewMode.Follow && shots != null) shots.SetTarget(selection.Selected.transform);
        }

        private void OnSelectionChanged(FishAgent fish)
        {
            IsOpen = fish != null;
            card?.EnableInClassList("shop-visible", IsOpen);
            Refresh();
        }

        private void Update()
        {
            if (!IsOpen || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.5f;
            Refresh();
        }

        /// <summary>重新填入資訊（驗證直接呼叫）。</summary>
        public void Refresh()
        {
            var fish = selection != null ? selection.Selected : null;
            if (fish == null || title == null || info == null) return;
            var speciesName = SpeciesName(fish.Profile);
            // 標題是暱稱（沒有命名時是物種）；物種與個體 ID 在下一行。
            title.text = string.IsNullOrEmpty(fish.Nickname) ? speciesName : fish.Nickname;
            if (species != null) species.text = $"{speciesName}｜個體 {fish.EnsureId()}";
            if (nameField != null && nameField.focusController?.focusedElement != nameField) nameField.SetValueWithoutNotify(fish.Nickname);
            info.text = Describe(fish, selection.School, WaterQuality.Active);
        }

        /// <summary>物種的顯示名稱：商店商品名稱，沒有時用 Profile 名稱。</summary>
        public string SpeciesName(FishProfile profile)
        {
            if (profile == null) return "未知的魚";
            if (game != null && game.Catalog != null)
                foreach (var product in game.Catalog.Products)
                    if (product != null && product.Category == ProductCategory.Livestock && product.Fish == profile) return product.DisplayName;
            return profile.name.Replace("FishProfile_", "");
        }

        /// <summary>資訊卡的內容（UI 與驗證共用）。</summary>
        public static string Describe(FishAgent fish, FishSchool school, WaterQuality quality)
        {
            var healthValue = fish.TryGetComponent<FishHealth>(out var health) ? health.Value : 1f;
            var healthWord = healthValue >= 0.9f ? "很好" : healthValue >= 0.6f ? "普通" : healthValue >= 0.3f ? "虛弱" : "非常虛弱";
            var feeding = false;
            var satiety = 0f;
            var behavior = "巡游";
            if (school != null && fish.IsRegistered)
            {
                school.TryGetFeedInfo(fish.Index, out _, out feeding, out satiety);
                school.TryGetBehaviorInfo(fish.Index, out var state, out _, out _, out _, out _);
                var bottom = fish.Profile != null && fish.Profile.BottomBehavior;
                if (school.StartleLevelOf(fish.Index) > 0.3f) behavior = "受驚逃竄";
                else if (feeding) behavior = "正在進食";
                else if (bottom && state == FishBehavior.Forage) behavior = "翻土覓食";
                else if (bottom && state == FishBehavior.Cling) behavior = "吸附在缸壁上";
                else if (bottom && state == FishBehavior.Breathe) behavior = "上浮換氣";
                else if (bottom) behavior = "貼底滑行";
            }
            var meal = feeding ? "正在吃飼料" : satiety > 0f ? "最近吃過" : "這一餐還沒吃到";
            if (quality != null) meal += $"（缸中上次餵食 {quality.State.hoursSinceFed:F0} 小時前）";
            string entered;
            if (double.IsNaN(fish.EnteredAtHours) || quality == null) entered = "開缸時就在";
            else
            {
                var hours = Mathf.Max(0f, (float)(quality.ElapsedHours - fish.EnteredAtHours));
                entered = hours < 24f ? $"{hours:F0} 小時前" : $"{hours / 24f:F1} 天前";
            }
            // 體長（AQ-146）：物種平均乘上個體差異。
            var length = fish.Motor != null ? fish.Motor.BodyLength : fish.Profile != null ? fish.Profile.BodyLength : 0f;
            return $"體長：{length * 100f:F1} cm\n健康：{healthValue * 100f:F0}%（{healthWord}）\n進食：{meal}\n目前：{behavior}\n入缸：{entered}";
        }
    }
}

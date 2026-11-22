using Aquarium.Tank;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Aquarium.Lighting
{
    /// <summary>
    /// 魚缸櫃正面的定時燈具開關：點擊開關開啟「魚缸燈光」面板（定時／常亮／關閉、開關燈時刻、月光燈）。
    /// 開關跟著缸體尺寸擺在缸櫃正面右上角；翹板角度與指示燈顏色反映目前狀態（綠：亮、琥珀：定時中熄燈、紅：關閉）。
    /// 設定寫入 <see cref="AquariumDayCycle.SetSchedule"/>，由遊戲存檔保存。版面在 LightSwitchUI.uxml／.uss。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AquariumLightSwitch : MonoBehaviour
    {
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private const float Step = 0.25f; // 15 分鐘

        [SerializeField] private AquariumDayCycle dayCycle;
        [SerializeField] private TankDimensions tank;
        [SerializeField] private Camera viewCamera;
        [SerializeField] private InputActionAsset actions;
        [SerializeField] private PanelSettings panelSettings;
        [SerializeField] private VisualTreeAsset panelLayout;
        [SerializeField] private Transform rocker;
        [SerializeField] private Renderer led;
        [SerializeField] private Collider clickArea;
        [Tooltip("開關在缸櫃正面的位置：距右緣、距頂面（公尺）")]
        [SerializeField] private Vector2 inset = new Vector2(0.07f, 0.05f);

        private InputAction tapAction, pointAction;
        private MaterialPropertyBlock block;
        private Vector3 placedFor = new Vector3(-1f, -1f, -1f);
        private UIDocument document;
        private VisualElement panel, scheduleRows;
        private Label status, onValue, offValue, brightnessValue;
        private Button modeSchedule, modeOn, modeOff, moon;
        private Slider brightness;
        private float lastStatusMinute = -1f;

        public bool IsOpen { get; private set; }
        public AquariumDayCycle DayCycle => dayCycle;

        public void Configure(AquariumDayCycle cycle, TankDimensions tankDimensions, Camera camera, InputActionAsset inputActions,
            PanelSettings panel, VisualTreeAsset layout, Transform rockerTransform, Renderer ledRenderer, Collider area)
        {
            dayCycle = cycle; tank = tankDimensions; viewCamera = camera; actions = inputActions; panelSettings = panel;
            panelLayout = layout; rocker = rockerTransform; led = ledRenderer; clickArea = area;
        }

        private void OnEnable()
        {
            if (viewCamera == null) viewCamera = Camera.main;
            if (actions != null)
            {
                tapAction = actions.FindAction("Viewing/Tap", false);
                pointAction = actions.FindAction("Viewing/Point", false);
            }
            if (dayCycle != null) dayCycle.ScheduleChanged += Refresh;
            BuildPanel();
            Place();
            Refresh();
        }

        private void OnDisable()
        {
            if (dayCycle != null) dayCycle.ScheduleChanged -= Refresh;
            if (document != null) Destroy(document.gameObject);
            document = null;
            IsOpen = false;
        }

        private void Update()
        {
            Place();
            HandleClick();
            // 定時模式下，熄燈／開燈的時刻到了指示燈要跟著變；面板開著時每分鐘更新狀態文字。
            var minute = dayCycle != null ? Mathf.Floor(dayCycle.Hour * 60f) : 0f;
            if (minute != lastStatusMinute)
            {
                lastStatusMinute = minute;
                Refresh();
            }
        }

        /// <summary>貼在缸櫃正面右上角；缸體尺寸改變時重新擺放。</summary>
        private void Place()
        {
            if (tank == null) return;
            var outer = tank.OuterSize;
            if (outer == placedFor) return;
            placedFor = outer;
            var origin = tank.transform.position; // 缸櫃頂面中心
            var standHalfWidth = (outer.x + 0.06f) * 0.5f;
            var standHalfDepth = (outer.z + 0.04f) * 0.5f;
            transform.SetPositionAndRotation(
                new Vector3(origin.x + standHalfWidth - inset.x, origin.y - inset.y, origin.z - standHalfDepth),
                Quaternion.identity);
            Physics.SyncTransforms(); // 點擊判定用碰撞區；只在擺位改變時同步一次
        }

        private void HandleClick()
        {
            if (tapAction == null || pointAction == null || viewCamera == null || clickArea == null || !tapAction.WasPressedThisFrame()) return;
            var mode = Aquascape.AquascapeMode.Current;
            var position = pointAction.ReadValue<Vector2>();
            if (mode != null && (mode.IsActive || mode.IsPointerOverUI(position))) return;
            if (IsOpen && IsOverPanel(position)) return;
            if (clickArea.Raycast(viewCamera.ScreenPointToRay(position), out _, 50f)) SetOpen(!IsOpen);
        }

        private bool IsOverPanel(Vector2 screenPosition)
        {
            var p = panel?.panel;
            if (p == null) return false;
            var picked = p.Pick(RuntimePanelUtils.ScreenToPanel(p, new Vector2(screenPosition.x, Screen.height - screenPosition.y)));
            return picked != null && (picked == panel || panel.Contains(picked));
        }

        public void SetOpen(bool open)
        {
            if (panel == null) return;
            IsOpen = open;
            panel.EnableInClassList("ls-visible", open);
            Refresh();
        }

        private void BuildPanel()
        {
            if (panelSettings == null || panelLayout == null) return;
            var go = new GameObject("__LightSwitchUI") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            document = go.AddComponent<UIDocument>();
            document.panelSettings = panelSettings;
            document.sortingOrder = 42;
            var root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            panelLayout.CloneTree(root);
            // 共用 PanelSettings 時 UIDocument 根元素的定位無法由 USS 覆寫，只在根元素以程式撐滿畫面（同 PhotoReconstructionUI）。
            root.style.position = Position.Absolute;
            root.style.left = root.style.right = root.style.top = root.style.bottom = 0;
            Aquarium.UI.RuntimeFont.Apply(root);
            panel = root.Q("ls-panel");
            scheduleRows = root.Q("ls-schedule");
            status = root.Q<Label>("ls-status");
            onValue = root.Q<Label>("ls-on-value");
            offValue = root.Q<Label>("ls-off-value");
            modeSchedule = root.Q<Button>("ls-mode-schedule");
            modeOn = root.Q<Button>("ls-mode-on");
            modeOff = root.Q<Button>("ls-mode-off");
            moon = root.Q<Button>("ls-moon");
            modeSchedule.clicked += () => Change(s => { s.mode = LampMode.Schedule; return s; });
            modeOn.clicked += () => Change(s => { s.mode = LampMode.AlwaysOn; return s; });
            modeOff.clicked += () => Change(s => { s.mode = LampMode.Off; return s; });
            root.Q<Button>("ls-on-minus").clicked += () => Change(s => { s.onHour -= Step; return s; });
            root.Q<Button>("ls-on-plus").clicked += () => Change(s => { s.onHour += Step; return s; });
            root.Q<Button>("ls-off-minus").clicked += () => Change(s => { s.offHour -= Step; return s; });
            root.Q<Button>("ls-off-plus").clicked += () => Change(s => { s.offHour += Step; return s; });
            moon.clicked += () => Change(s => { s.moonlight = !s.moonlight; return s; });
            root.Q<Button>("ls-close").clicked += () => SetOpen(false);
            // 亮度：寫入這座魚缸的燈光倍率（與照片重建共用 LampBrightness，由存檔保存）；色溫維持原值。
            brightnessValue = root.Q<Label>("ls-brightness-value");
            brightness = root.Q<Slider>("ls-brightness");
            brightness?.RegisterValueChangedCallback(e => SetBrightness(e.newValue));
            var reset = root.Q<Button>("ls-brightness-reset");
            if (reset != null) reset.clicked += () => SetBrightness(1f);
        }

        private void SetBrightness(float value)
        {
            if (dayCycle == null) return;
            // 對齊 5% 刻度，拖曳時數值不會出現 103% 這類零碎值。
            value = Mathf.Round(Mathf.Clamp(value, 0.2f, 2f) * 20f) / 20f;
            if (!Mathf.Approximately(value, dayCycle.LampBrightness)) dayCycle.SetLampLook(dayCycle.LampKelvin, value);
            RefreshBrightness();
        }

        private void RefreshBrightness()
        {
            if (dayCycle == null) return;
            var value = dayCycle.LampBrightness;
            brightness?.SetValueWithoutNotify(value);
            if (brightnessValue != null) brightnessValue.text = $"{Mathf.RoundToInt(value * 100f)}%";
        }

        private void Change(System.Func<LampSchedule, LampSchedule> edit)
        {
            if (dayCycle == null) return;
            var value = edit(dayCycle.Schedule);
            value.onHour = Mathf.Repeat(value.onHour, 24f);
            value.offHour = Mathf.Repeat(value.offHour, 24f);
            if (Mathf.Approximately(value.onHour, value.offHour)) return; // 開燈與關燈不可同一時刻
            dayCycle.SetSchedule(value);
        }

        /// <summary>更新翹板、指示燈與面板文字。</summary>
        public void Refresh()
        {
            if (dayCycle == null) return;
            var s = dayCycle.Schedule;
            var on = dayCycle.IsLampOnAt(dayCycle.Hour);
            if (rocker != null) rocker.localRotation = Quaternion.Euler(s.mode == LampMode.Off ? 10f : -10f, 0f, 0f);
            if (led != null)
            {
                block ??= new MaterialPropertyBlock();
                led.GetPropertyBlock(block);
                var color = s.mode == LampMode.Off ? new Color(0.9f, 0.12f, 0.08f)
                    : on ? new Color(0.15f, 0.95f, 0.35f) : new Color(1f, 0.6f, 0.1f);
                block.SetColor(BaseColorId, color);
                block.SetVector(EmissionColorId, (Vector4)(color.linear * 8f));
                led.SetPropertyBlock(block);
            }
            if (panel == null) return;
            modeSchedule.EnableInClassList("ls-active", s.mode == LampMode.Schedule);
            modeOn.EnableInClassList("ls-active", s.mode == LampMode.AlwaysOn);
            modeOff.EnableInClassList("ls-active", s.mode == LampMode.Off);
            scheduleRows.EnableInClassList("ls-hidden", s.mode != LampMode.Schedule);
            onValue.text = LampSchedule.Format(s.onHour);
            offValue.text = LampSchedule.Format(s.offHour);
            moon.text = s.moonlight ? "夜間月光燈：開" : "夜間月光燈：關";
            moon.EnableInClassList("ls-active", s.moonlight);
            RefreshBrightness();
            var now = LampSchedule.Format(dayCycle.Hour);
            if (dayCycle.LampScale <= 0f) status.text = $"缸內 {now} · 尚未安裝燈具（請到商店的設備購買）";
            else if (s.mode == LampMode.AlwaysOn) status.text = $"缸內 {now} · 燈具常亮";
            else if (s.mode == LampMode.Off) status.text = $"缸內 {now} · 燈具已關閉";
            else status.text = on
                ? $"缸內 {now} · 亮燈中，{LampSchedule.Format(s.offHour)} 熄燈"
                : $"缸內 {now} · 熄燈中，{LampSchedule.Format(s.onHour)} 開燈";
        }
    }
}

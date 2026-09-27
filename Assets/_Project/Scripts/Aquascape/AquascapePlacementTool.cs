using Aquarium.Tank;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aquarium.Aquascape
{
    /// <summary>擺放工具一幀的輸入；由 Input Actions 整理而來，驗證可直接合成。</summary>
    public struct PlacementInput
    {
        public Ray Ray;
        public bool OverUI;
        public bool PrimaryDown, PrimaryHeld, PrimaryUp;
        /// <summary>這一幀的滾輪量（上為正）。</summary>
        public float Scroll;
        public bool Shift, Alt, Ctrl;
        /// <summary>滑鼠位移（像素）。</summary>
        public Vector2 Look;
        public bool Delete;
    }

    /// <summary>
    /// 造景物的擺放互動（AQ-68），只在造景模式作用，所有改動都經過 <see cref="AquascapeOperations"/>。
    ///
    /// 調色盤選了石頭或沉木：預覽（偏綠＋邊緣光）跟著游標即時貼合，左鍵放下，可連續放置，Esc 取消。
    /// 沒有選調色盤時：左鍵點選已放置的物件（邊緣光＋底砂上的投影圈）；按住拖曳沿表面移動；
    /// 按住 Shift 拖曳傾斜（±35°）；滾輪轉 Y 軸；Alt＋滾輪縮放（0.5～2 倍）；Delete／Backspace 刪除。
    /// 貼合對象是射線打到的第一個表面，可把石頭疊在沉木上。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AquascapePlacementTool : MonoBehaviour
    {
        [SerializeField] private AquascapeMode mode;
        [SerializeField] private AquascapeOperations operations;
        [SerializeField] private Camera viewCamera;
        [Tooltip("選取時底砂上投影圈的材質")]
        [SerializeField] private Material ringMaterial;

        [Header("操作量")]
        [Tooltip("累積多少滾輪量算一段")]
        [Min(0.01f)] [SerializeField] private float scrollStep = 1f;
        [Tooltip("每段滾輪轉動的角度")]
        [SerializeField] private float yawPerStep = 15f;
        [Tooltip("每段 Alt＋滾輪的縮放比例")]
        [Min(1f)] [SerializeField] private float scalePerStep = 1.05f;
        [Tooltip("Shift 拖曳時每像素的傾斜角度")]
        [Min(0f)] [SerializeField] private float tiltPerPixel = 0.2f;

        private static readonly Color PreviewTint = new Color(0.65f, 1f, 0.72f);
        private static readonly Color PreviewRim = new Color(0.4f, 1f, 0.6f);
        private static readonly Color SelectRim = new Color(0.55f, 0.95f, 0.8f);

        private HardscapeProfile previewProfile;
        private HardscapeObject preview;
        private float previewYaw;
        private float previewScale = 1f;
        private HardscapeObject selected;
        private bool dragging;
        private float scrollAccumulator;
        private LineRenderer ring;
        private bool bound;
        private InputAction pointAction, primaryAction, scrollAction, shiftAction, altAction, ctrlAction, lookAction, deleteAction;

        public HardscapeObject Selected => selected;
        public HardscapeObject Preview => preview;

        public void Configure(AquascapeMode aquascapeMode, AquascapeOperations aquascapeOperations, Camera camera, Material selectionRing)
        {
            mode = aquascapeMode;
            operations = aquascapeOperations;
            viewCamera = camera;
            ringMaterial = selectionRing;
        }

        /// <summary>訂閱模式與調色盤事件；OnEnable 會呼叫，驗證也可直接呼叫。</summary>
        public void Bind()
        {
            if (bound || mode == null) return;
            mode.SelectionChanged += OnSelectionChanged;
            mode.ModeChanged += OnModeChanged;
            bound = true;
        }

        private void OnEnable()
        {
            if (mode == null) mode = AquascapeMode.Current;
            if (operations == null) operations = GetComponent<AquascapeOperations>();
            if (viewCamera == null) viewCamera = Camera.main;
            Bind();
        }

        private void OnDisable()
        {
            if (bound && mode != null)
            {
                mode.SelectionChanged -= OnSelectionChanged;
                mode.ModeChanged -= OnModeChanged;
            }
            bound = false;
            ClearPreview();
            Deselect();
        }

        private void OnModeChanged(bool active)
        {
            if (active) return;
            ClearPreview();
            Deselect();
        }

        private void OnSelectionChanged(ScriptableObject profile)
        {
            ClearPreview();
            if (profile is HardscapeProfile hardscape)
            {
                Deselect();
                previewProfile = hardscape;
                preview = HardscapeObject.Create(hardscape, null, transform);
                preview.name = "__Preview";
                preview.MakePreview();
                preview.SetHighlight(0.8f, PreviewRim, PreviewTint);
                preview.gameObject.SetActive(false);
                previewYaw = 0f;
                previewScale = 1f;
            }
            RefreshStatus();
        }

        private void Update()
        {
            if (mode == null || !mode.IsActive || viewCamera == null) return;
            if (!BindActions()) return;
            var point = pointAction.ReadValue<Vector2>();
            Tick(new PlacementInput
            {
                Ray = viewCamera.ScreenPointToRay(point),
                OverUI = mode.IsPointerOverUI(point),
                PrimaryDown = primaryAction.WasPressedThisFrame(),
                PrimaryHeld = primaryAction.IsPressed(),
                PrimaryUp = primaryAction.WasReleasedThisFrame(),
                Scroll = scrollAction.ReadValue<Vector2>().y,
                Shift = shiftAction.IsPressed(),
                Alt = altAction.IsPressed(),
                Ctrl = ctrlAction.IsPressed(),
                Look = lookAction.ReadValue<Vector2>(),
                Delete = deleteAction.WasPressedThisFrame(),
            });
        }

        private bool BindActions()
        {
            if (pointAction != null) return true;
            var map = mode.AquascapeMap;
            if (map == null) return false;
            pointAction = map.FindAction("Point");
            ctrlAction = map.FindAction("Ctrl");
            primaryAction = map.FindAction("Primary");
            scrollAction = map.FindAction("Scroll");
            shiftAction = map.FindAction("Shift");
            altAction = map.FindAction("Alt");
            lookAction = map.FindAction("Look");
            deleteAction = map.FindAction("Delete");
            return pointAction != null;
        }

        /// <summary>處理一幀的輸入。Update 由 Input Actions 組出輸入；驗證以固定步長直接呼叫。</summary>
        public void Tick(PlacementInput input)
        {
            if (mode == null || !mode.IsActive || operations == null)
            {
                if (mode != null) mode.ToolCapturesScroll = false;
                return;
            }
            // 選了水草時由筆刷處理輸入（AQ-69），擺放工具不動作。
            if (mode.Selected is Plants.PlantProfile)
            {
                if (selected != null) Deselect();
                return;
            }
            mode.ToolCapturesScroll = preview != null || selected != null;
            var steps = ScrollSteps(input.Scroll);

            if (preview != null)
            {
                if (steps != 0)
                {
                    if (input.Alt) previewScale = ClampScale(previewProfile, previewScale * Mathf.Pow(scalePerStep, steps));
                    else previewYaw += yawPerStep * steps;
                }
                RaycastHit hit = default;
                var onSubstrate = false;
                var visible = !input.OverUI && HardscapeObject.Raycast(input.Ray, 10f, preview, out hit, out onSubstrate, out _);
                preview.gameObject.SetActive(visible);
                if (visible)
                {
                    preview.Place(hit.point, onSubstrate, previewYaw, Vector2.zero, previewScale);
                    if (input.PrimaryDown) operations.PlaceHardscape(previewProfile, hit.point, onSubstrate, previewYaw, Vector2.zero, previewScale);
                }
                RefreshStatus();
                return;
            }

            if (input.PrimaryDown && !input.OverUI)
            {
                HardscapeObject.Raycast(input.Ray, 10f, null, out _, out _, out var clicked);
                if (clicked != null)
                {
                    Select(clicked);
                    dragging = true;
                    operations.BeginGesture(selected);
                }
                else Deselect();
            }

            if (selected != null && dragging && input.PrimaryHeld)
            {
                var pose = selected.Pose;
                if (input.Shift)
                {
                    pose.Tilt = HardscapeObject.ClampTilt(pose.Tilt + new Vector2(-input.Look.y, input.Look.x) * tiltPerPixel, selected.Profile.MaxTilt);
                    operations.Repose(selected, pose);
                }
                else if (HardscapeObject.Raycast(input.Ray, 10f, selected, out var surface, out var onSubstrate, out _))
                {
                    pose.Contact = surface.point;
                    pose.OnSubstrate = onSubstrate;
                    operations.Repose(selected, pose);
                }
            }
            if (dragging && (input.PrimaryUp || !input.PrimaryHeld))
            {
                dragging = false;
                operations.EndGesture();
            }

            if (selected != null && steps != 0 && !dragging)
            {
                var pose = selected.Pose;
                if (input.Alt) pose.Scale = ClampScale(selected.Profile, pose.Scale * Mathf.Pow(scalePerStep, steps));
                else pose.Yaw += yawPerStep * steps;
                operations.Repose(selected, pose);
            }

            if (selected != null && input.Delete && !dragging)
            {
                var item = selected;
                Deselect();
                operations.Delete(item);
            }

            UpdateRing();
            RefreshStatus();
        }

        private int ScrollSteps(float scroll)
        {
            scrollAccumulator += scroll;
            var steps = (int)(scrollAccumulator / scrollStep);
            scrollAccumulator -= steps * scrollStep;
            if (Mathf.Abs(scroll) < 1e-5f) scrollAccumulator = 0f;
            return steps;
        }

        private static float ClampScale(HardscapeProfile profile, float scale) =>
            profile != null ? Mathf.Clamp(scale, profile.ScaleRange.x, profile.ScaleRange.y) : scale;

        public void Select(HardscapeObject item)
        {
            if (selected == item) return;
            Deselect();
            selected = item;
            if (selected != null) selected.SetHighlight(0.6f, SelectRim, Color.white);
            UpdateRing();
        }

        public void Deselect()
        {
            if (dragging && operations != null) operations.EndGesture();
            dragging = false;
            if (selected != null) selected.SetHighlight(0f, SelectRim, Color.white);
            selected = null;
            UpdateRing();
        }

        private void ClearPreview()
        {
            if (preview != null)
            {
                if (Application.isPlaying) Destroy(preview.gameObject); else DestroyImmediate(preview.gameObject);
            }
            preview = null;
            previewProfile = null;
        }

        /// <summary>選取物件在底砂上的投影圈：沿佔地半徑取樣底砂高度，略高於表面。</summary>
        private void UpdateRing()
        {
            if (selected == null)
            {
                if (ring != null) ring.enabled = false;
                return;
            }
            if (ring == null)
            {
                var go = new GameObject("__SelectionRing");
                go.transform.SetParent(transform, false);
                ring = go.AddComponent<LineRenderer>();
                ring.loop = true;
                ring.useWorldSpace = true;
                ring.widthMultiplier = 0.003f;
                ring.positionCount = 48;
                ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                ring.sharedMaterial = ringMaterial;
            }
            ring.enabled = true;
            var center = selected.transform.position;
            var radius = selected.FootprintRadius * 1.15f + 0.01f;
            var substrate = SubstrateHeightfield.Find(center);
            for (var i = 0; i < 48; i++)
            {
                var angle = i / 48f * Mathf.PI * 2f;
                var p = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
                p.y = substrate != null ? substrate.SampleSurfaceY(p) + 0.003f : center.y;
                ring.SetPosition(i, p);
            }
        }

        private void RefreshStatus()
        {
            if (mode == null) return;
            if (preview != null)
                mode.SetToolStatus($"放置：{previewProfile.DisplayName}｜左鍵放下（可連續放置）｜滾輪旋轉、Alt＋滾輪縮放｜Esc 取消");
            else if (selected != null)
                mode.SetToolStatus($"已選取：{selected.Profile.DisplayName}｜拖曳移動、Shift＋拖曳傾斜｜滾輪旋轉、Alt＋滾輪縮放｜Delete 刪除");
            else mode.SetToolStatus(null);
        }
    }
}

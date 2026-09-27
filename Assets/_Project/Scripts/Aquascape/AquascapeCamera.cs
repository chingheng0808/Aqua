using Aquarium.Tank;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aquarium.Aquascape
{
    /// <summary>
    /// 造景模式的攝影機（AQ-67）：以缸中心為目標環繞、縮放、平移，限制在缸前方的半球內。
    ///
    /// 只在造景模式啟用：進入時記下觀賞視角，離開時平滑回到原位。階段 6 的觀賞攝影機會取代或整合這個元件。
    /// 輸入（Aquascape map）：右鍵拖曳環繞、滾輪縮放、中鍵或 Shift＋右鍵拖曳平移；
    /// 擺放工具使用滾輪時（<see cref="AquascapeMode.ToolCapturesScroll"/>）或游標在 UI 上時不縮放。
    /// <see cref="Orbit"/>、<see cref="Zoom"/>、<see cref="Pan"/>、<see cref="Step"/> 公開給驗證以固定步長驅動。
    /// </summary>
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public sealed class AquascapeCamera : MonoBehaviour
    {
        [SerializeField] private AquascapeMode mode;
        [SerializeField] private SwimBounds tank;

        [Header("操作")]
        [Tooltip("每像素滑鼠位移轉動的角度")]
        [Min(0f)] [SerializeField] private float orbitDegreesPerPixel = 0.25f;
        [Tooltip("每單位滾輪改變的距離比例")]
        [Min(0f)] [SerializeField] private float zoomPerScroll = 0.0015f;
        [Tooltip("每像素滑鼠位移平移的距離（乘上目前距離）")]
        [Min(0f)] [SerializeField] private float panPerPixel = 0.0012f;
        [Tooltip("阻尼時間（秒）；越小越跟手")]
        [Min(0.001f)] [SerializeField] private float smoothTime = 0.12f;

        [Header("限制")]
        [Range(0f, 89f)] [SerializeField] private float yawLimit = 70f;
        [Range(-30f, 0f)] [SerializeField] private float pitchMin = -5f;
        [Range(0f, 89f)] [SerializeField] private float pitchMax = 60f;
        [Min(0.05f)] [SerializeField] private float distanceMin = 0.35f;
        [Min(0.1f)] [SerializeField] private float distanceMax = 1.6f;
        [Tooltip("攝影機與前玻璃至少保持的距離")]
        [Min(0f)] [SerializeField] private float glassMargin = 0.06f;

        private float yaw, pitch, distance;
        private Vector3 target;
        private float currentYaw, currentPitch, currentDistance;
        private Vector3 currentTarget;
        private float yawVelocity, pitchVelocity, distanceVelocity;
        private Vector3 targetVelocity;
        private Vector3 savedPosition;
        private Quaternion savedRotation;
        private bool orbiting;
        private bool returning;
        private InputAction pointAction, secondaryAction, middleAction, scrollAction, lookAction, shiftAction;

        public bool IsOrbiting => orbiting;
        public bool IsReturning => returning;
        public Vector3 Target => target;

        public void Configure(AquascapeMode aquascapeMode, SwimBounds tankBounds)
        {
            mode = aquascapeMode;
            tank = tankBounds;
        }

        private void OnEnable()
        {
            if (mode == null) mode = AquascapeMode.Current;
            if (mode != null) mode.ModeChanged += OnModeChanged;
        }

        /// <summary>AquascapeMode 的執行順序較晚，map 在第一次讀輸入時才綁定。</summary>
        private bool BindActions()
        {
            if (lookAction != null) return true;
            var map = mode != null ? mode.AquascapeMap : null;
            if (map == null) return false;
            pointAction = map.FindAction("Point");
            secondaryAction = map.FindAction("Secondary");
            middleAction = map.FindAction("Middle");
            scrollAction = map.FindAction("Scroll");
            lookAction = map.FindAction("Look");
            shiftAction = map.FindAction("Shift");
            return lookAction != null;
        }

        private void OnDisable()
        {
            if (mode != null) mode.ModeChanged -= OnModeChanged;
        }

        private void OnModeChanged(bool active)
        {
            if (active) Begin();
            else End();
        }

        /// <summary>進入造景模式：記下觀賞視角，以缸中心為目標換算目前的 yaw／pitch／距離。</summary>
        public void Begin()
        {
            if (!returning)
            {
                savedPosition = transform.position;
                savedRotation = transform.rotation;
            }
            returning = false;
            target = TankCenter;
            var offset = transform.position - target;
            distance = Mathf.Clamp(offset.magnitude, distanceMin, distanceMax);
            var direction = offset.sqrMagnitude > 1e-8f ? offset.normalized : Vector3.back;
            // 攝影機在目標的 -Z 側往 +Z 看：yaw 0 = 正面。
            yaw = Mathf.Atan2(-direction.x, -direction.z) * Mathf.Rad2Deg;
            pitch = Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) * Mathf.Rad2Deg;
            Constrain();
            currentYaw = yaw; currentPitch = pitch; currentDistance = distance; currentTarget = target;
            yawVelocity = pitchVelocity = distanceVelocity = 0f;
            targetVelocity = Vector3.zero;
            orbiting = true;
        }

        /// <summary>離開造景模式：之後的 <see cref="Step"/> 平滑回到觀賞視角。</summary>
        public void End()
        {
            if (!orbiting) return;
            orbiting = false;
            returning = true;
        }

        /// <summary>
        /// 改變離開造景模式後要回到的姿態（預設是進入時的觀賞視角）。觀賞攝影機（AQ-77）在進出造景模式之間
        /// 可能已換了模式，以此讓造景攝影機回到觀賞攝影機目前的位置，交接時不跳鏡。
        /// </summary>
        public void SetReturnPose(Vector3 position, Quaternion rotation)
        {
            savedPosition = position;
            savedRotation = rotation;
        }

        /// <summary>環繞（度）：x = 水平、y = 垂直（正值往上看下來）。</summary>
        public void Orbit(Vector2 degrees)
        {
            yaw += degrees.x;
            pitch += degrees.y;
            Constrain();
        }

        /// <summary>縮放：正值拉近。</summary>
        public void Zoom(float amount)
        {
            distance *= Mathf.Exp(-amount);
            Constrain();
        }

        /// <summary>在畫面平面上平移目標（公尺），目標限制在缸內。</summary>
        public void Pan(Vector2 meters)
        {
            var rotation = Quaternion.Euler(pitch, yaw, 0f);
            target += rotation * new Vector3(meters.x, meters.y, 0f);
            Constrain();
        }

        private void LateUpdate()
        {
            if (orbiting) ReadInput();
            if (orbiting || returning) Step(Time.unscaledDeltaTime);
        }

        private void ReadInput()
        {
            if (!BindActions()) return;
            var look = lookAction.ReadValue<Vector2>();
            var overUI = mode != null && pointAction != null && mode.IsPointerOverUI(pointAction.ReadValue<Vector2>());
            var secondary = secondaryAction.IsPressed();
            var panning = middleAction.IsPressed() || (secondary && shiftAction.IsPressed());
            if (panning) Pan(-look * (panPerPixel * distance));
            else if (secondary) Orbit(new Vector2(look.x, -look.y) * orbitDegreesPerPixel);
            if (!overUI && !mode.ToolCapturesScroll)
            {
                var scroll = scrollAction.ReadValue<Vector2>().y;
                if (Mathf.Abs(scroll) > 0f) Zoom(scroll * zoomPerScroll);
            }
        }

        /// <summary>推進一步：造景中朝目標視角阻尼；離開後朝觀賞視角阻尼，接近時結束。</summary>
        public void Step(float deltaTime)
        {
            if (orbiting)
            {
                currentYaw = Mathf.SmoothDamp(currentYaw, yaw, ref yawVelocity, smoothTime, Mathf.Infinity, deltaTime);
                currentPitch = Mathf.SmoothDamp(currentPitch, pitch, ref pitchVelocity, smoothTime, Mathf.Infinity, deltaTime);
                currentDistance = Mathf.SmoothDamp(currentDistance, distance, ref distanceVelocity, smoothTime, Mathf.Infinity, deltaTime);
                currentTarget = Vector3.SmoothDamp(currentTarget, target, ref targetVelocity, smoothTime, Mathf.Infinity, deltaTime);
                var rotation = Quaternion.Euler(currentPitch, currentYaw, 0f);
                var position = currentTarget - rotation * Vector3.forward * currentDistance;
                transform.SetPositionAndRotation(KeepOutsideGlass(position), rotation);
                return;
            }
            if (!returning) return;
            var t = 1f - Mathf.Exp(-deltaTime / (smoothTime * 0.6f));
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, savedPosition, t),
                Quaternion.Slerp(transform.rotation, savedRotation, t));
            if ((transform.position - savedPosition).sqrMagnitude < 1e-8f && Quaternion.Angle(transform.rotation, savedRotation) < 0.01f)
            {
                transform.SetPositionAndRotation(savedPosition, savedRotation);
                returning = false;
            }
        }

        private void Constrain()
        {
            yaw = Mathf.Clamp(Mathf.DeltaAngle(0f, yaw), -yawLimit, yawLimit);
            pitch = Mathf.Clamp(pitch, pitchMin, pitchMax);
            distance = Mathf.Clamp(distance, distanceMin, distanceMax);
            if (tank != null)
            {
                var bounds = tank.WorldBounds;
                target = new Vector3(
                    Mathf.Clamp(target.x, bounds.min.x, bounds.max.x),
                    Mathf.Clamp(target.y, bounds.min.y, bounds.max.y),
                    Mathf.Clamp(target.z, bounds.min.z, bounds.max.z));
                // 目標視角的位置也要在玻璃外：不夠遠就加大距離。
                var rotation = Quaternion.Euler(pitch, yaw, 0f);
                var forward = rotation * Vector3.forward;
                var limitZ = FrontGlassZ - glassMargin;
                var position = target - forward * distance;
                if (position.z > limitZ && forward.z > 1e-3f) distance = Mathf.Min(distanceMax, (target.z - limitZ) / forward.z);
            }
        }

        /// <summary>位置不能越過前玻璃，也不能低於水體底部（底砂最低處），避免從底砂下方往上看。</summary>
        private Vector3 KeepOutsideGlass(Vector3 position)
        {
            if (tank == null) return position;
            position.z = Mathf.Min(position.z, FrontGlassZ - glassMargin);
            position.y = Mathf.Max(position.y, tank.WorldBounds.min.y + 0.01f);
            return position;
        }

        private Vector3 TankCenter => tank != null ? tank.WorldBounds.center : transform.position + transform.forward;
        private float FrontGlassZ => tank != null ? tank.WorldBounds.min.z : float.PositiveInfinity;
    }
}

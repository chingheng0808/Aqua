using System;
using Aquarium.Aquascape;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aquarium.Viewing
{
    /// <summary>觀賞攝影機的模式（AQ-77）。</summary>
    public enum ViewMode
    {
        /// <summary>正面觀賞：缸前平視整個造景。</summary>
        Front,
        /// <summary>微距：隔著前玻璃特寫單條魚，淺景深（AQ-79）。</summary>
        Macro,
        /// <summary>跟拍：沿玻璃跟著一條魚移動（AQ-80）。</summary>
        Follow,
    }

    /// <summary>
    /// 觀賞攝影機架構（AQ-77）：主攝影機掛 CinemachineBrain，每個模式一台 CinemachineCamera，
    /// 以優先權切換、由 Brain 的預設 blend 平滑過渡。按鍵在 Input Actions 的 Viewing 動作表：
    /// 1 正面觀賞、2 微距、3 跟拍、C 依序循環。
    ///
    /// 造景模式（Tab）啟用時切回正面觀賞並停用 Brain，交給 AquascapeCamera 操作主攝影機；
    /// 離開後 AquascapeCamera 平滑回到正面觀賞的位置，回到後才重新啟用 Brain，交接不跳鏡。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AquariumCameraRig : MonoBehaviour
    {
        public const int ActivePriority = 20;
        public const int InactivePriority = 0;
        private const string ViewingMapName = "Viewing";

        [SerializeField] private CinemachineBrain brain;
        [SerializeField] private CinemachineCamera frontCamera;
        [SerializeField] private CinemachineCamera macroCamera;
        [SerializeField] private CinemachineCamera followCamera;
        [SerializeField] private InputActionAsset actions;
        [Tooltip("造景模式；未指定時用場景中啟用的 AquascapeMode")]
        [SerializeField] private AquascapeMode aquascape;
        [SerializeField] private ViewMode startMode = ViewMode.Front;

        [Header("過渡")]
        [Tooltip("切換模式時的過渡秒數")]
        [Min(0f)] [SerializeField] private float blendSeconds = 1.2f;

        private ViewMode mode;
        private bool suspended;
        private AquascapeCamera aquascapeCamera;
        private InputActionMap viewingMap;
        private InputAction frontAction, macroAction, followAction, cycleAction;
        private bool ownsMap;

        public ViewMode Mode => mode;
        public CinemachineBrain Brain => brain;
        /// <summary>造景模式中（Brain 暫停）。</summary>
        public bool Suspended => suspended;
        public event Action<ViewMode> ModeChanged;

        public CinemachineCamera CameraFor(ViewMode viewMode)
        {
            switch (viewMode)
            {
                case ViewMode.Macro: return macroCamera;
                case ViewMode.Follow: return followCamera;
                default: return frontCamera;
            }
        }

        public void Configure(CinemachineBrain cinemachineBrain, CinemachineCamera front, CinemachineCamera macro,
            CinemachineCamera follow, InputActionAsset inputActions, AquascapeMode aquascapeMode)
        {
            brain = cinemachineBrain;
            frontCamera = front;
            macroCamera = macro;
            followCamera = follow;
            actions = inputActions;
            aquascape = aquascapeMode;
            ApplyBlend();
        }

        private void OnEnable()
        {
            if (aquascape == null) aquascape = AquascapeMode.Current;
            ApplyBlend();
            SetMode(startMode);
            if (aquascape != null) aquascape.ModeChanged += OnAquascapeChanged;
            BindActions();
        }

        private void OnDisable()
        {
            if (aquascape != null) aquascape.ModeChanged -= OnAquascapeChanged;
            UnbindActions();
        }

        /// <summary>主攝影機上的造景攝影機（沒有時為 null）。</summary>
        private AquascapeCamera AquascapeCameraOnBrain
        {
            get
            {
                if (aquascapeCamera == null && brain != null) aquascapeCamera = brain.GetComponent<AquascapeCamera>();
                return aquascapeCamera;
            }
        }

        private void Update()
        {
            // 造景攝影機回到觀賞位置後才交還 Brain。
            if (!suspended || brain == null) return;
            if (aquascape != null && aquascape.IsActive) return;
            var orbit = AquascapeCameraOnBrain;
            if (orbit != null && (orbit.IsOrbiting || orbit.IsReturning)) return;
            suspended = false;
            brain.enabled = true;
        }

        /// <summary>切換模式；active 的相機提高優先權，Brain 以預設 blend 過渡。</summary>
        public void SetMode(ViewMode viewMode)
        {
            mode = viewMode;
            foreach (ViewMode candidate in Enum.GetValues(typeof(ViewMode)))
            {
                var camera = CameraFor(candidate);
                if (camera == null) continue;
                camera.Priority.Enabled = true;
                camera.Priority.Value = candidate == viewMode ? ActivePriority : InactivePriority;
            }
            // 直接改優先權的值不會觸發重新排序；Prioritize 讓 Brain 下一次更新就看到新的最高優先相機。
            var active = CameraFor(viewMode);
            if (active != null) active.Prioritize();
            ModeChanged?.Invoke(viewMode);
        }

        /// <summary>依 正面 → 微距 → 跟拍 循環。</summary>
        public void Cycle() => SetMode((ViewMode)(((int)mode + 1) % Enum.GetValues(typeof(ViewMode)).Length));

        private void OnAquascapeChanged(bool active)
        {
            if (brain == null) return;
            if (active)
            {
                SetMode(ViewMode.Front);
                brain.enabled = false;
                suspended = true;
            }
            else if (AquascapeCameraOnBrain != null && frontCamera != null)
            {
                // 回到正面觀賞相機目前的位置（進入造景前可能在其他模式）。
                AquascapeCameraOnBrain.SetReturnPose(frontCamera.transform.position, frontCamera.transform.rotation);
            }
        }

        private void ApplyBlend()
        {
            if (brain == null) return;
            brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, blendSeconds);
        }

        private void BindActions()
        {
            if (actions == null) return;
            viewingMap = actions.FindActionMap(ViewingMapName);
            if (viewingMap == null) return;
            frontAction = viewingMap.FindAction("CameraFront");
            macroAction = viewingMap.FindAction("CameraMacro");
            followAction = viewingMap.FindAction("CameraFollow");
            cycleAction = viewingMap.FindAction("CameraCycle");
            if (frontAction != null) frontAction.performed += OnFront;
            if (macroAction != null) macroAction.performed += OnMacro;
            if (followAction != null) followAction.performed += OnFollow;
            if (cycleAction != null) cycleAction.performed += OnCycle;
            // 沒有造景模式管理動作表時自己啟用（造景模式會在進出時切換 Viewing／Aquascape）。
            if (aquascape == null && !viewingMap.enabled)
            {
                viewingMap.Enable();
                ownsMap = true;
            }
        }

        private void UnbindActions()
        {
            if (frontAction != null) frontAction.performed -= OnFront;
            if (macroAction != null) macroAction.performed -= OnMacro;
            if (followAction != null) followAction.performed -= OnFollow;
            if (cycleAction != null) cycleAction.performed -= OnCycle;
            if (ownsMap && viewingMap != null) viewingMap.Disable();
            ownsMap = false;
            frontAction = macroAction = followAction = cycleAction = null;
        }

        private void OnFront(InputAction.CallbackContext context) => SetMode(ViewMode.Front);
        private void OnMacro(InputAction.CallbackContext context) => SetMode(ViewMode.Macro);
        private void OnFollow(InputAction.CallbackContext context) => SetMode(ViewMode.Follow);
        private void OnCycle(InputAction.CallbackContext context) => Cycle();
    }
}

using Aquarium.Fish;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aquarium.Tank
{
    [DefaultExecutionOrder(-100)]
    public sealed class TankTapInput : MonoBehaviour
    {
        [SerializeField] private Camera viewCamera;
        [SerializeField] private FishSchool school;
        [Tooltip("Input Actions 資產；使用 Viewing map 的 Tap 與 Point（AQ-66）")]
        [SerializeField] private InputActionAsset actions;
        [Tooltip("受驚範圍（公尺），從玻璃命中點起算。預設約等於缸深，敲前玻璃時後排的魚也會有輕微反應")]
        [Min(.01f)] [SerializeField] private float radius = .45f;
        [Range(0f, 1f)] [SerializeField] private float strength = 1f;
        private readonly RaycastHit[] hits = new RaycastHit[32];
        private InputAction tapAction;
        private InputAction pointAction;

        public void Configure(Camera camera, FishSchool target, InputActionAsset inputActions = null)
        {
            viewCamera = camera;
            school = target;
            if (inputActions != null) actions = inputActions;
        }

        private void OnEnable()
        {
            if (viewCamera == null) viewCamera = Camera.main;
            if (school == null) school = FishSchool.Active;
            if (actions == null) return;
            tapAction = actions.FindAction("Viewing/Tap", true);
            pointAction = actions.FindAction("Viewing/Point", true);
            // 沒有造景模式管理 map 時自行啟用；有造景模式時由它決定哪個 map 啟用。
            tapAction.Enable();
            pointAction.Enable();
        }

        private void Update()
        {
            if (tapAction == null || viewCamera == null || !tapAction.WasPressedThisFrame()) return;
            // 造景模式中不敲玻璃；點在 UI 上也不算（AQ-66）。
            var mode = Aquascape.AquascapeMode.Current;
            var position = pointAction.ReadValue<Vector2>();
            if (mode != null && (mode.IsActive || mode.IsPointerOverUI(position))) return;
            var ray = viewCamera.ScreenPointToRay(position);
            // 點到魚就選取（AQ-127），不敲玻璃。
            if (FishSelection.Active != null && FishSelection.Active.TrySelect(ray)) return;
            Tap(ray);
        }

        /// <summary>輸入與驗證共用入口。選最近的玻璃；trigger 僅供射線，不造成實體碰撞。</summary>
        public bool Tap(Ray ray)
        {
            if (school == null) return false;
            var count = Physics.RaycastNonAlloc(ray, hits, 10f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
            var best = float.PositiveInfinity;
            var point = Vector3.zero;
            for (var i = 0; i < count; i++)
            {
                if (hits[i].distance >= best || !hits[i].collider.TryGetComponent<TankGlass>(out _)) continue;
                best = hits[i].distance;
                point = hits[i].point;
            }
            if (float.IsPositiveInfinity(best)) return false;
            school.EmitStartle(point, radius, strength);
            return true;
        }
    }
}

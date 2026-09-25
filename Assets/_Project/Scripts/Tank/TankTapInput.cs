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
        [Tooltip("受驚範圍（公尺），從玻璃命中點起算。預設約等於缸深，敲前玻璃時後排的魚也會有輕微反應")]
        [Min(.01f)] [SerializeField] private float radius = .45f;
        [Range(0f, 1f)] [SerializeField] private float strength = 1f;
        private readonly RaycastHit[] hits = new RaycastHit[32];

        public void Configure(Camera camera, FishSchool target) { viewCamera = camera; school = target; }
        private void OnEnable()
        {
            if (viewCamera == null) viewCamera = Camera.main;
            if (school == null) school = FishSchool.Active;
        }
        private void Update()
        {
            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && viewCamera != null)
                Tap(viewCamera.ScreenPointToRay(mouse.position.ReadValue()));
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

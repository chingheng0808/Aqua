using System;
using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 觀賞模式中選取一條魚（AQ-127）：以射線對每條魚的「頭到尾的膠囊」求最近的交點，不需要碰撞體。
    /// TankTapInput 點擊時先問這裡：點到魚就選取（不敲玻璃），沒點到才敲玻璃。
    /// 選取的魚死亡、被撈出或停用時自動清除。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-90)]
    public sealed class FishSelection : MonoBehaviour
    {
        [SerializeField] private FishSchool school;
        [Tooltip("膠囊半徑在魚體半高之外多加的容許距離（公尺）：小魚在畫面上只有幾個像素，太嚴會很難點到")]
        [Min(0f)] [SerializeField] private float pickTolerance = 0.008f;

        /// <summary>場景中啟用的選取；沒有時為 null。</summary>
        public static FishSelection Active { get; private set; }

        public FishAgent Selected { get; private set; }
        public FishSchool School => school;

        /// <summary>選取改變時觸發（null = 清除）。</summary>
        public event Action<FishAgent> Changed;

        public void Configure(FishSchool fishSchool) => school = fishSchool;

        private void OnEnable() => Active = this;

        private void OnDisable()
        {
            if (Active == this) Active = null;
        }

        private void Update() => Tick();

        /// <summary>選取的魚已經不在缸中（死亡、撈出、停用）就清除（驗證直接呼叫）。</summary>
        public void Tick()
        {
            // 以 ReferenceEquals 判斷「沒有選取」：魚被銷毀後 Unity 的 == null 為真，但仍要清除並通知。
            if (ReferenceEquals(Selected, null)) return;
            if (Selected == null || !Selected.isActiveAndEnabled || !Selected.IsRegistered ||
                (Selected.TryGetComponent<FishHealth>(out var health) && health.Dead))
                Select(null);
        }

        /// <summary>以射線選取最近的魚；回傳是否點到魚。</summary>
        public bool TrySelect(Ray ray)
        {
            var hit = Pick(ray);
            if (hit == null) return false;
            Select(hit);
            return true;
        }

        public void Select(FishAgent fish)
        {
            if (ReferenceEquals(Selected, fish)) return;
            Selected = fish;
            Changed?.Invoke(fish);
        }

        public void Clear() => Select(null);

        /// <summary>射線最先碰到的魚（頭尾膠囊），沒有時回傳 null。</summary>
        public FishAgent Pick(Ray ray)
        {
            if (school == null) return null;
            FishAgent best = null;
            var bestDistance = float.PositiveInfinity;
            var direction = ray.direction.normalized;
            for (var i = 0; i < school.Count; i++)
            {
                var t = school.FishAt(i);
                if (t == null || !t.TryGetComponent<FishAgent>(out var agent) || agent.Profile == null) continue;
                // 實際體長含個體差異（AQ-146）。
                var length = (agent.Motor != null ? agent.Motor.BodyLength : agent.Profile.BodyLength) * t.lossyScale.z;
                var radius = FishNavigationSettings.Default.BodyHalfHeightBodyLengths * length + pickTolerance;
                var half = t.forward * (length * 0.5f);
                if (!RayCapsule(ray.origin, direction, t.position - half, t.position + half, radius, out var distance)) continue;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = agent;
            }
            return best;
        }

        /// <summary>同物種的下一條魚（依魚群槽位順序循環）；沒有其他同種魚時回傳目前這條。</summary>
        public FishAgent NextSameSpecies(FishAgent current)
        {
            if (school == null || current == null) return current;
            var start = current.Index;
            for (var step = 1; step <= school.Count; step++)
            {
                var t = school.FishAt((start + step) % school.Count);
                if (t != null && t.TryGetComponent<FishAgent>(out var agent) && agent.Profile == current.Profile) return agent;
            }
            return current;
        }

        /// <summary>射線與膠囊（線段 a–b、半徑 r）的最近交點距離；以射線到線段的最短距離判斷，不需要精確的進入點。</summary>
        private static bool RayCapsule(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, float radius, out float distance)
        {
            // 射線 P(s) = origin + s·d、線段 Q(u) = a + u·(b − a)，求兩者最短距離。
            var segment = b - a;
            var w = origin - a;
            var dd = Vector3.Dot(segment, segment);
            var de = Vector3.Dot(direction, segment);
            var dw = Vector3.Dot(direction, w);
            var ew = Vector3.Dot(segment, w);
            var denominator = dd - de * de;
            float s, u;
            if (denominator < 1e-9f)
            {
                u = 0f;
                s = -dw;
            }
            else
            {
                u = Mathf.Clamp01((ew - de * dw) / denominator);
                s = Vector3.Dot(a + segment * u - origin, direction);
            }
            s = Mathf.Max(0f, s);
            var closest = Vector3.Distance(origin + direction * s, a + segment * u);
            distance = s;
            return closest <= radius;
        }
    }
}

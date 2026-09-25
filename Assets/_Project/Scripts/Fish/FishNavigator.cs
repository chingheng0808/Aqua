using Aquarium.Tank;
using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>獨立的目標點導航與預測式缸壁迴避，不搜尋或影響其他魚。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(FishMotor))]
    public sealed class FishNavigator : MonoBehaviour
    {
        [SerializeField] private SwimBounds swimBounds;
        [SerializeField] private int seed = 1;
        [Min(0f)] [SerializeField] private float bodyClearance = 0.055f;
        [Min(0.01f)] [SerializeField] private float arrivalDistance = 0.09f;
        [Min(0f)] [SerializeField] private float targetInset = 0.035f;
        [Min(0.1f)] [SerializeField] private float targetLifetime = 4f;
        [Min(0f)] [SerializeField] private float lookAheadSeconds = 0.8f;
        [Min(0.001f)] [SerializeField] private float avoidanceDistance = 0.075f;
        [Min(1f)] [SerializeField] private float avoidanceWeight = 4f;
        [Range(0f, 60f)] [SerializeField] private float maxPitch = 25f;
        [Min(0f)] [SerializeField] private float headingNoise = 0.12f;
        [Min(0f)] [SerializeField] private float noiseFrequency = 0.25f;

        public SwimBounds SwimBounds => swimBounds;
        public Vector3 Target => target;
        public int HardClampCount { get; private set; }
        public int TargetChangeCount { get; private set; }
        public float LookAheadDistance { get; private set; }

        private System.Random random;
        private Vector3 target;
        private float elapsed;
        private float targetAge;

        public void Configure(SwimBounds bounds, int randomSeed)
        {
            swimBounds = bounds;
            seed = randomSeed;
            random = null;
        }

        public Bounds GetCenterBounds(FishProfile profile)
        {
            var scale = transform.lossyScale;
            var maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            // 預留半身加尾鰭及 shader 的最大側向位移，避免只有魚中心留在缸內。
            var radius = Mathf.Max(bodyClearance, profile.BodyLength * 0.9f + profile.WaveAmplitude + profile.MaxTurnBend);
            return swimBounds.GetInsetBounds(radius * maxScale);
        }

        internal Vector3 Steer(FishMotor motor, float deltaTime)
        {
            if (swimBounds == null) return transform.forward;
            var bounds = GetCenterBounds(motor.Profile);
            if (random == null)
            {
                random = new System.Random(seed);
                PickTarget(bounds);
            }

            elapsed += deltaTime;
            targetAge += deltaTime;
            var reach = Mathf.Max(arrivalDistance, Mathf.Min(motor.Speed * 0.5f, bounds.extents.magnitude * 0.25f));
            if ((target - transform.position).sqrMagnitude < reach * reach ||
                targetAge >= Mathf.Max(0.1f, targetLifetime) || !bounds.Contains(target))
            {
                PickTarget(bounds);
            }

            var direction = (target - transform.position).normalized;
            var noiseTime = elapsed * noiseFrequency;
            direction += new Vector3(
                Mathf.PerlinNoise(seed * 0.13f, noiseTime) - 0.5f,
                (Mathf.PerlinNoise(seed * 0.17f, noiseTime + 9f) - 0.5f) * 0.4f,
                Mathf.PerlinNoise(seed * 0.19f, noiseTime + 27f) - 0.5f) * headingNoise;

            // 納入接下來短時間內的加速，避免滑行低速時開始衝刺卻來不及轉彎。
            var projectedSpeed = Mathf.Min(motor.Profile.BurstSpeed,
                motor.Speed + motor.Profile.BurstAcceleration * 0.25f);
            var turnRate = Mathf.Max(0.01f, motor.Profile.MaxTurnRate * Mathf.Deg2Rad);
            // 探測過遠會同時碰到相對的牆，導致高速魚在原地反覆選方向。
            var maxProbe = Mathf.Min(bounds.extents.x, bounds.extents.y, bounds.extents.z) * 1.1f;
            LookAheadDistance = Mathf.Min(maxProbe,
                projectedSpeed * Mathf.Max(0f, lookAheadSeconds) + projectedSpeed / turnRate * 0.5f);
            var predicted = transform.position + transform.forward * LookAheadDistance;
            var min = bounds.min;
            var max = bounds.max;
            var wall = new Vector3(
                WallWeight(predicted.x - min.x) - WallWeight(max.x - predicted.x),
                WallWeight(predicted.y - min.y) - WallWeight(max.y - predicted.y),
                WallWeight(predicted.z - min.z) - WallWeight(max.z - predicted.z));
            direction += wall * avoidanceWeight;

            // 正面朝牆時給側向轉彎一個確定方向，避免 180 度方向的旋轉軸不穩定。
            if (Vector3.Dot(direction.normalized, transform.forward) < -0.85f)
            {
                direction += Vector3.Cross(Vector3.up, transform.forward) * ((seed & 1) == 0 ? 0.6f : -0.6f);
            }
            var horizontal = new Vector3(direction.x, 0f, direction.z);
            if (horizontal.sqrMagnitude < 1e-8f)
            {
                horizontal = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
                if (horizontal.sqrMagnitude < 1e-8f) horizontal = Vector3.forward;
                direction.x = horizontal.x;
                direction.z = horizontal.z;
            }
            var verticalLimit = horizontal.magnitude * Mathf.Tan(Mathf.Clamp(maxPitch, 0f, 60f) * Mathf.Deg2Rad);
            direction.y = Mathf.Clamp(direction.y, -verticalLimit, verticalLimit);
            return direction.normalized;
        }

        internal float GetSpeedLimit(FishMotor motor, float deltaTime)
        {
            // 沒有邊界就不限速，與 Steer 的「沒有邊界就自由游」一致。
            // 回傳 0 會讓速度被夾成 0，魚直接僵住。
            if (swimBounds == null) return float.PositiveInfinity;
            var bounds = GetCenterBounds(motor.Profile);
            var position = transform.position;
            var forward = transform.forward;
            var limit = float.PositiveInfinity;
            // 轉向速率有限時，必須保留轉彎時間；極高的速度不能只靠更遠的探測距離處理。
            var rate = Mathf.Min(motor.Profile.MaxTurnRate * Mathf.Deg2Rad * 0.7f, 0.8f / deltaTime);
            for (var axis = 0; axis < 3; axis++)
            {
                var component = forward[axis];
                if (Mathf.Abs(component) < 0.0001f) continue;
                var distance = component > 0f ? bounds.max[axis] - position[axis] : position[axis] - bounds.min[axis];
                limit = Mathf.Min(limit, Mathf.Max(0f, distance) * rate / Mathf.Abs(component));
            }
            return limit;
        }

        internal void ConstrainPosition(FishProfile profile)
        {
            if (swimBounds == null) return;
            var bounds = GetCenterBounds(profile);
            var clamped = bounds.ClosestPoint(transform.position);
            if ((clamped - transform.position).sqrMagnitude > 1e-12f)
            {
                transform.position = clamped;
                HardClampCount++;
                // 外部移動或改變邊界後重新選點，平常不依賴這個保險轉向。
                targetAge = targetLifetime;
            }
        }

        private float WallWeight(float distance) =>
            Mathf.SmoothStep(1f, 0f, Mathf.Clamp01(distance / Mathf.Max(0.001f, avoidanceDistance)));

        private void PickTarget(Bounds bounds)
        {
            var inset = Vector3.Min(bounds.extents * 0.4f, Vector3.one * Mathf.Max(0f, targetInset));
            var min = bounds.min + inset;
            var max = bounds.max - inset;
            // 選離目前位置較遠的點；限制嘗試次數，狹小魚缸也不會卡在迴圈內。
            var bestDistance = -1f;
            for (var i = 0; i < 6; i++)
            {
                var candidate = new Vector3(
                    Mathf.Lerp(min.x, max.x, (float)random.NextDouble()),
                    Mathf.Lerp(min.y, max.y, (float)random.NextDouble()),
                    Mathf.Lerp(min.z, max.z, (float)random.NextDouble()));
                var distance = (candidate - transform.position).sqrMagnitude;
                if (distance > bestDistance)
                {
                    target = candidate;
                    bestDistance = distance;
                }
                if (distance > arrivalDistance * arrivalDistance * 4f) break;
            }
            targetAge = 0f;
            TargetChangeCount++;
        }

        private void OnDisable()
        {
            var motor = GetComponent<FishMotor>();
            if (motor != null) motor.ClearSteering();
        }

        private void OnDrawGizmosSelected()
        {
            if (swimBounds == null) return;
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(transform.position, target);
            Gizmos.DrawWireSphere(target, 0.01f);
        }
    }
}

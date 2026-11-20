using Aquarium.Fish;
using Aquarium.Tank;
using UnityEngine;

namespace Aquarium.Water
{
    /// <summary>
    /// 倒飼料的動作：飼料罐從上方降到水面上方 → 傾斜 → 輕輕抖動，薄片從罐口落下（<see cref="FoodFlakes.EmitFalling"/>）→ 回正 → 離開。
    /// 開始時對魚群發出開飯訊號（<see cref="FishSchool.CallToFood"/>），還沒吃飽的魚會游到落點下方等飼料落水。
    /// 罐子的原點就是罐口：傾斜時罐身繞罐口轉動，飼料一直落在同一點。倒的期間再餵一次會接著倒，不會重疊出兩個罐子。
    /// 高度依水面到燈具底部的空間決定（燈具很低的小缸也不會穿進燈具），從鏡頭這一側水平滑入、滑出。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FishFoodPourer : MonoBehaviour
    {
        private enum Phase { Idle, Appear, Tilt, Pour, Untilt, Leave }

        [SerializeField] private FoodFlakes flakes;
        [SerializeField] private FishSchool school;
        [Tooltip("缸體（取燈具高度）；留空時假設水面上方有 25 cm 空間")]
        [SerializeField] private TankDimensions tank;
        [Tooltip("飼料罐（原點在罐口、罐身沿本地 −Y，本地 +Y 為罐口朝向）")]
        [SerializeField] private Transform can;
        [Header("時間（秒）")]
        [SerializeField] private float appearSeconds = 0.45f;
        [SerializeField] private float tiltSeconds = 0.55f;
        [Tooltip("每片飼料的倒出時間；一份 20 片約 1.4 秒")]
        [SerializeField] private float secondsPerFlake = 0.07f;
        [SerializeField] private float untiltSeconds = 0.4f;
        [SerializeField] private float leaveSeconds = 0.4f;
        [Header("位置")]
        [Tooltip("罐口在水面上方的高度（傾斜倒飼料時）")]
        [SerializeField] private float pourHeight = 0.085f;
        [Tooltip("罐口在水面上方的高度（直立時）；會再受燈具高度限制")]
        [SerializeField] private float holdHeight = 0.16f;
        [Tooltip("出場與離場時從鏡頭這一側滑入的距離（公尺）")]
        [SerializeField] private float slideDistance = 0.25f;
        [Tooltip("傾斜角度（度）：繞畫面深度方向轉，從正面看得到罐口朝下")]
        [SerializeField] private float tiltDegrees = 125f;
        [Tooltip("開飯訊號在倒完後持續的秒數")]
        [SerializeField] private float callAfterSeconds = 6f;

        private Phase phase = Phase.Idle;
        private float phaseTime;
        private Vector3 point;
        private int remaining;
        private int queued;
        private float emitCarry;
        private float pourSeconds;
        private float hold;
        private float pour;

        public bool IsPouring => phase != Phase.Idle;
        /// <summary>正在倒出飼料（傾斜抖動中）。</summary>
        public bool IsEmitting => phase == Phase.Pour;
        public Transform Can => can;

        public void Configure(FoodFlakes foodFlakes, FishSchool fishSchool, Transform canTransform, TankDimensions tankDimensions = null)
        {
            flakes = foodFlakes;
            school = fishSchool;
            can = canTransform;
            tank = tankDimensions;
        }

        /// <summary>依水面到燈具底部的空間決定直立與傾斜時罐口的高度（罐身長約 8.5 cm）。</summary>
        private void FitHeights()
        {
            var clearance = 0.25f;
            if (tank != null && tank.Fixture != null && tank.Fixture.TryGetComponent<Renderer>(out var lamp))
                clearance = Mathf.Max(0.12f, lamp.bounds.min.y - point.y);
            hold = Mathf.Min(holdHeight, clearance - 0.02f);
            pour = Mathf.Min(pourHeight, hold - 0.03f);
        }

        private void Awake()
        {
            if (can != null) can.gameObject.SetActive(false);
        }

        /// <summary>在水面上的 surfacePoint 倒 count 片飼料（正在倒時接著倒）。</summary>
        public void Pour(Vector3 surfacePoint, int count)
        {
            if (count <= 0) return;
            if (flakes == null || can == null)
            {
                flakes?.Emit(surfacePoint, count); // 沒有罐子時退回直接撒在水面
                return;
            }
            if (phase == Phase.Idle)
            {
                point = surfacePoint;
                FitHeights();
                remaining = count;
                Begin(Phase.Appear);
                can.gameObject.SetActive(true);
                Place(0f);
            }
            else if (phase == Phase.Untilt || phase == Phase.Leave) queued += count;
            else remaining += count;
            pourSeconds = Mathf.Max(0.6f, remaining * secondsPerFlake);
            if (school != null) school.CallToFood(point, Remaining() + callAfterSeconds);
        }

        /// <summary>這一輪還要多久結束（秒），開飯訊號據此延長。</summary>
        private float Remaining()
        {
            var total = appearSeconds + tiltSeconds + pourSeconds + untiltSeconds + leaveSeconds;
            var elapsed = phase switch
            {
                Phase.Appear => phaseTime,
                Phase.Tilt => appearSeconds + phaseTime,
                Phase.Pour => appearSeconds + tiltSeconds + phaseTime,
                Phase.Untilt => appearSeconds + tiltSeconds + pourSeconds + phaseTime,
                Phase.Leave => total - leaveSeconds + phaseTime,
                _ => 0f,
            };
            return Mathf.Max(0f, total - elapsed);
        }

        private void Begin(Phase next)
        {
            phase = next;
            phaseTime = 0f;
        }

        private void Update() => Step(Time.deltaTime);

        /// <summary>推進動作 dt 秒（驗證以固定步長直接呼叫）。</summary>
        public void Step(float dt)
        {
            if (phase == Phase.Idle || can == null) return;
            phaseTime += dt;
            switch (phase)
            {
                case Phase.Appear:
                    Place(Ease(phaseTime / appearSeconds));
                    if (phaseTime >= appearSeconds) Begin(Phase.Tilt);
                    break;
                case Phase.Tilt:
                    Tilt(Ease(phaseTime / tiltSeconds), 0f);
                    if (phaseTime >= tiltSeconds) Begin(Phase.Pour);
                    break;
                case Phase.Pour:
                    Tilt(1f, Mathf.Sin(phaseTime * Mathf.PI * 2f * 7f) * 6f); // 抖動讓飼料一點一點掉出來
                    EmitFlakes(dt);
                    if (phaseTime >= pourSeconds || remaining <= 0)
                    {
                        if (remaining > 0) EmitBurst(remaining);
                        Begin(Phase.Untilt);
                    }
                    break;
                case Phase.Untilt:
                    Tilt(1f - Ease(phaseTime / untiltSeconds), 0f);
                    if (phaseTime >= untiltSeconds)
                    {
                        if (queued > 0)
                        {
                            remaining = queued;
                            queued = 0;
                            pourSeconds = Mathf.Max(0.6f, remaining * secondsPerFlake);
                            Begin(Phase.Tilt);
                        }
                        else Begin(Phase.Leave);
                    }
                    break;
                case Phase.Leave:
                    Place(1f - Ease(phaseTime / leaveSeconds));
                    if (phaseTime >= leaveSeconds)
                    {
                        Begin(Phase.Idle);
                        can.gameObject.SetActive(false);
                    }
                    break;
            }
        }

        private void EmitFlakes(float dt)
        {
            emitCarry += remaining / Mathf.Max(0.01f, pourSeconds - phaseTime + dt) * dt;
            var n = Mathf.Min(remaining, Mathf.FloorToInt(emitCarry));
            if (n <= 0) return;
            emitCarry -= n;
            EmitBurst(n);
        }

        private void EmitBurst(int n)
        {
            // 罐口朝向（本地 +Y）帶一點初速，主要靠重力落下。
            var mouth = can.position;
            var velocity = can.up * 0.12f + Vector3.down * 0.05f;
            remaining -= flakes.EmitFalling(mouth, velocity, n, 0.05f);
        }

        /// <summary>直立狀態：t = 0 在鏡頭這一側（前方）縮小、1 到達落點上方的直立高度。</summary>
        private void Place(float t)
        {
            can.SetPositionAndRotation(point + Vector3.up * hold + Vector3.back * (slideDistance * (1f - t)), Quaternion.identity);
            can.localScale = Vector3.one * Mathf.Lerp(0.3f, 1f, t);
        }

        /// <summary>傾斜：t = 0 直立、1 傾斜在倒飼料的高度；wobble 為抖動角度。</summary>
        private void Tilt(float t, float wobble)
        {
            can.localScale = Vector3.one;
            can.SetPositionAndRotation(point + Vector3.up * Mathf.Lerp(hold, pour, t),
                Quaternion.AngleAxis(-tiltDegrees * t + wobble, Vector3.forward));
        }

        private static float Ease(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}

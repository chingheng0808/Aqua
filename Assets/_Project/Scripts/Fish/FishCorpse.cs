using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 死魚（AQ-122）：從魚群移除、停止擺動，慢慢翻肚並沉到底砂（或底下的造景物）上，
    /// 由水質模型累計留在缸中的遊戲時間（腐敗增加養分），到時移除。
    /// 死亡事件以 <see cref="Died"/> 通知遊戲狀態（庫存、提示、存檔）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FishCorpse : MonoBehaviour
    {
        private static readonly List<FishCorpse> all = new List<FishCorpse>();

        [Tooltip("下沉速度（公尺／秒）")]
        [Min(0.001f)] [SerializeField] private float sinkSpeed = 0.02f;
        [Tooltip("翻肚所需的秒數")]
        [Min(0.1f)] [SerializeField] private float rollSeconds = 3f;
        [Tooltip("翻肚後的側傾角度：180 為完全肚子朝上")]
        [Range(90f, 180f)] [SerializeField] private float rollDegrees = 155f;

        private Quaternion from;
        private Quaternion to;
        private float restY;
        private float elapsed;

        /// <summary>缸中還沒移除的死魚。</summary>
        public static IReadOnlyList<FishCorpse> All => all;

        /// <summary>一條魚死亡時觸發（參數：死魚）；遊戲狀態據此同步庫存、提示玩家並記進存檔。</summary>
        public static event Action<FishCorpse> Died;

        /// <summary>這條魚的物種。</summary>
        public FishProfile Profile { get; private set; }
        /// <summary>死亡前所屬的魚群（水質模型只計自己缸中的死魚）。</summary>
        public FishSchool School { get; private set; }
        /// <summary>死亡後留在缸中的遊戲小時數，由水質模型累計。</summary>
        public float HoursInTank { get; set; }
        /// <summary>死亡後經過的實際秒數。</summary>
        public float RealAge { get; private set; }
        /// <summary>已經停在底砂上。</summary>
        public bool Settled => Mathf.Abs(transform.position.y - restY) < 1e-4f && elapsed >= rollSeconds;

        /// <summary>死亡時的累計遊戲小時（由水質模型傳入）。</summary>
        public double DiedAtHours { get; private set; }

        /// <summary>讓一條魚死亡：移出魚群、停止擺動、開始翻肚下沉。已經死亡時回傳既有的死魚。</summary>
        public static FishCorpse Kill(FishHealth health, double atHours = 0.0)
        {
            if (health == null) return null;
            if (health.TryGetComponent<FishCorpse>(out var existing)) return existing;
            // 編輯模式直接銷毀的物件不會呼叫 OnDestroy（例如驗證用的暫時魚缸），死亡很少發生，這裡順便清掉。
            all.RemoveAll(c => c == null);
            health.Dead = true;
            var go = health.gameObject;
            var school = go.TryGetComponent<FishAgent>(out var agent) ? agent.School : null;
            var motor = go.GetComponent<FishMotor>();
            // 擺動幅度歸零、健康 0（體色褪成灰白），之後不再更新逐魚參數。
            if (motor != null) motor.PushToShader(0f, 0f, 0f, 0f);
            // 從魚群註銷（停用 FishAgent 在 Play 中也會註銷，重複呼叫無妨；編輯模式的驗證不會觸發 OnDisable）；
            // FishMotor 沒有魚群時會自己游，一併停用。
            if (agent != null)
            {
                if (school != null) school.Unregister(agent);
                agent.enabled = false;
            }
            if (motor != null) motor.enabled = false;

            var corpse = go.AddComponent<FishCorpse>();
            corpse.DiedAtHours = atHours;
            corpse.Begin(motor != null ? motor.Profile : null, school);
            all.Add(corpse);
            Died?.Invoke(corpse);
            return corpse;
        }

        private void Begin(FishProfile profile, FishSchool school)
        {
            Profile = profile;
            School = school;
            var forward = transform.forward;
            var flat = new Vector3(forward.x, 0f, forward.z);
            if (flat.sqrMagnitude < 1e-6f) flat = Vector3.forward;
            flat.Normalize();
            from = transform.rotation;
            to = Quaternion.AngleAxis(rollDegrees, flat) * Quaternion.LookRotation(flat, Vector3.up);

            // 停在底砂（坡地以高度場為準）或底下造景物的表面上，魚體半高在上。
            var halfHeight = profile != null ? FishNavigationSettings.Default.BodyHalfHeightBodyLengths * profile.BodyLength : 0.005f;
            var position = transform.position;
            var floor = float.NegativeInfinity;
            if (school != null && school.SwimBounds != null) floor = school.SwimBounds.WorldBounds.min.y;
            if (school != null && school.Substrate != null) floor = Mathf.Max(floor, school.Substrate.SampleSurfaceY(position));
            if (float.IsNegativeInfinity(floor)) floor = position.y - halfHeight;
            if (Physics.Raycast(position, Vector3.down, out var hit, Mathf.Max(0f, position.y - floor), ~0, QueryTriggerInteraction.Ignore))
                floor = Mathf.Max(floor, hit.point.y);
            restY = Mathf.Min(position.y, floor + halfHeight);
        }

        private void OnDestroy() => all.Remove(this);

        private void Update()
        {
            if (Application.isPlaying) Step(Time.deltaTime);
        }

        /// <summary>前進 dt 秒的實際時間（驗證以固定步長直接呼叫）：翻肚，翻到一半後開始下沉。</summary>
        public void Step(float dt)
        {
            if (dt <= 0f) return;
            elapsed += dt;
            RealAge += dt;
            var roll = Mathf.Clamp01(elapsed / rollSeconds);
            transform.rotation = Quaternion.Slerp(from, to, roll * roll * (3f - 2f * roll));
            if (elapsed < rollSeconds * 0.5f) return;
            var position = transform.position;
            position.y = Mathf.MoveTowards(position.y, restY, sinkSpeed * dt);
            transform.position = position;
        }

        /// <summary>移除死魚（水質模型在留置時間到了之後呼叫）。</summary>
        public void Remove()
        {
            all.Remove(this);
            if (Application.isPlaying) Destroy(gameObject);
            else DestroyImmediate(gameObject);
        }
    }
}

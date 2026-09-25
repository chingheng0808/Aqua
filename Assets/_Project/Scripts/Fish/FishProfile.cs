using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 一種魚的游動參數。以 ScriptableObject 存放，方便在 Inspector 調整並在多條魚之間共用。
    /// </summary>
    [CreateAssetMenu(fileName = "FishProfile", menuName = "Aquarium/Fish Profile")]
    public sealed class FishProfile : ScriptableObject
    {
        [Header("體型")]
        [Tooltip("體長（公尺），用於 stride 換算擺尾頻率")]
        [SerializeField] private float bodyLength = 0.05f;

        [Tooltip("每擺一次尾前進的體長數。真實小型魚多落在 0.5～0.8")]
        [SerializeField] private float strideLength = 0.7f;

        [Header("速度（公尺／秒）")]
        [Tooltip("滑行低於此速度便提前衝刺；設為 0 可讓魚持續減速直到下次衝刺")]
        [SerializeField] private float minSpeed = 0.02f;

        [Tooltip("啟動時的巡航速度，約 1 體長／秒；之後由衝刺與阻力決定速度")]
        [SerializeField] private float cruiseSpeed = 0.05f;

        [Tooltip("衝刺速度")]
        [SerializeField] private float burstSpeed = 0.16f;

        [Tooltip("衝刺時的加速度")]
        [SerializeField] private float burstAcceleration = 0.6f;

        [Header("衝刺後滑行的節奏（秒）")]
        [SerializeField] private float burstDuration = 0.35f;
        [SerializeField] private float burstIntervalMin = 0.8f;
        [SerializeField] private float burstIntervalMax = 2.5f;

        [Tooltip("滑行速度依 exp(-係數 × 秒數) 衰減")]
        [SerializeField] private float dragCoefficient = 1.2f;

        [Header("轉向")]
        [Tooltip("最大角速度（度／秒）")]
        [SerializeField] private float maxTurnRate = 90f;

        [Tooltip("角速度換算成 _TurnBend 的倍率")]
        [SerializeField] private float turnBendGain = 0.00004f;

        [Tooltip("_TurnBend 的上限，避免急轉時身體折斷")]
        [SerializeField] private float maxTurnBend = 0.004f;

        [Tooltip("_TurnBend 的阻尼強度。直接吃角速度會讓身體顫動，必須平滑")]
        [SerializeField] private float turnBendDamping = 6f;

        [Header("擺動")]
        [Tooltip("傳給 shader 的擺動振幅（公尺）")]
        [SerializeField] private float waveAmplitude = 0.005f;

        [Header("無導航時的佔位漂移")]
        [Tooltip("AQ-10 接上導航後應關閉。僅用於讓 FishMotor 可單獨測試")]
        [SerializeField] private float wanderYawRange = 70f;
        [SerializeField] private float wanderPitchRange = 12f;
        [SerializeField] private float wanderFrequency = 0.15f;

        public float BodyLength => Mathf.Max(bodyLength, 0.001f);
        public float StrideLength => Mathf.Max(strideLength, 0.01f);

        public float MinSpeed => Mathf.Clamp(minSpeed, 0f, CruiseSpeed);
        public float CruiseSpeed => Mathf.Clamp(cruiseSpeed, 0f, BurstSpeed);
        public float BurstSpeed => Mathf.Max(0f, burstSpeed);
        public float BurstAcceleration => Mathf.Max(0f, burstAcceleration);

        public float BurstDuration => Mathf.Max(0.01f, burstDuration);
        public float BurstIntervalMin => Mathf.Max(0.01f, burstIntervalMin);
        public float BurstIntervalMax => Mathf.Max(BurstIntervalMin, burstIntervalMax);
        public float DragCoefficient => Mathf.Max(0f, dragCoefficient);

        public float MaxTurnRate => Mathf.Max(0f, maxTurnRate);
        public float TurnBendGain => Mathf.Max(0f, turnBendGain);
        public float MaxTurnBend => Mathf.Max(0f, maxTurnBend);
        public float TurnBendDamping => Mathf.Max(0f, turnBendDamping);

        public float WaveAmplitude => Mathf.Max(0f, waveAmplitude);

        public float WanderYawRange => Mathf.Clamp(wanderYawRange, 0f, 180f);
        public float WanderPitchRange => Mathf.Clamp(wanderPitchRange, 0f, 80f);
        public float WanderFrequency => Mathf.Max(0f, wanderFrequency);

        private void OnValidate()
        {
            bodyLength = BodyLength;
            strideLength = StrideLength;
            burstSpeed = BurstSpeed;
            cruiseSpeed = CruiseSpeed;
            minSpeed = MinSpeed;
            burstAcceleration = BurstAcceleration;
            burstDuration = BurstDuration;
            burstIntervalMin = BurstIntervalMin;
            burstIntervalMax = BurstIntervalMax;
            dragCoefficient = DragCoefficient;
            maxTurnRate = MaxTurnRate;
            turnBendGain = TurnBendGain;
            maxTurnBend = MaxTurnBend;
            turnBendDamping = TurnBendDamping;
            waveAmplitude = WaveAmplitude;
            wanderYawRange = WanderYawRange;
            wanderPitchRange = WanderPitchRange;
            wanderFrequency = WanderFrequency;
        }

        /// <summary>擺一次尾前進的距離（公尺）。</summary>
        public float StrideDistance => Mathf.Max(StrideLength * BodyLength, 1e-4f);
    }
}

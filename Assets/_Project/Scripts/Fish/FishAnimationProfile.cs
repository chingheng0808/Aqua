using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>每魚種的視覺動作設定；不決定導航方向或實際前進速度。</summary>
    [CreateAssetMenu(fileName = "FishAnimationProfile", menuName = "Aquarium/Fish Animation Profile")]
    public sealed class FishAnimationProfile : ScriptableObject
    {
        [Header("反應速度")]
        [Min(0.1f)] public float response = 4f;
        [Tooltip("速度濾波率（1/秒），亦用於估計加減速")]
        [Min(0.1f)] public float speedResponse = 6f;
        [Tooltip("到達完整煞車展鰭的減速度（體長／秒²）")]
        [Min(0.1f)] public float brakingDeceleration = 2f;
        [Tooltip("完整舵角的偏航速度（度／秒）")]
        [Min(1f)] public float steeringRate = 90f;

        [Header("魚身")]
        public Vector3 bodyEnvelope = new Vector3(0.015f, -0.07f, 0.16f);
        [Min(0.1f)] public float wavelength = 1f;
        [Tooltip("懸停、巡航與衝刺的尾頻率（Hz）")]
        public Vector3 tailFrequency = new Vector3(0.35f, 2.4f, 5.2f);
        [Tooltip("懸停、巡航與衝刺的擺幅倍率，乘上 FishProfile.WaveAmplitude")]
        public Vector3 bodyAmplitude = new Vector3(0.12f, 0.8f, 1.4f);
        [Tooltip("無出力滑行時保留的巡航擺幅比例")]
        [Range(0f, 1f)] public float coastingAmplitude = 0.12f;

        [Header("胸鰭：x 巡航、y 懸停")]
        public Vector2 pectoralRest = new Vector2(0.08f, 0.3f);
        public Vector2 pectoralStroke = new Vector2(0.12f, 0.4f);
        public Vector2 pectoralFrequency = new Vector2(1.2f, 2.8f);
        [Tooltip("煞車時胸鰭額外張開角度（rad）")]
        [Range(0f, 0.8f)] public float brakingSpread = 0.25f;

        [Header("背／臀／腹鰭")]
        [Tooltip("x 巡航收折角、y 懸停收折角（rad）")]
        public Vector2 medianFold = new Vector2(0.15f, 0.03f);
        [Range(0f, 0.4f)] public float medianSway = 0.065f;
        [Range(0f, 0.5f)] public float finSteering = 0.14f;
        [Range(0f, 0.2f)] public float asymmetry = 0.06f;

        [Header("鰭緣與眼球")]
        [Range(0f, 0.05f)] public float fineFlutter = 0.02f;
        [Range(0f, 0.08f)] public float flagFlutter = 0.012f;
        [Range(0f, 2f)] public float eyeMotion = 1f;

        [Header("鰭的跟隨")]
        [Tooltip("背、臀、腹、尾鰭跟隨魚身擺動的延遲與放大：越靠鰭緣越晚、擺得越開，尾鰭上下葉再晚一點而微微凹成杯形。0 = 鰭與魚身同步（舊行為）")]
        [Range(0f, 2f)] public float finTrail = 1f;

        /// <summary>傳給 Fish Swim 的 _FishKitEnvelope：xyz 為魚身擺幅包絡，w 為鰭的跟隨強度。</summary>
        public Vector4 ShaderEnvelope => new Vector4(bodyEnvelope.x, bodyEnvelope.y, bodyEnvelope.z, Mathf.Max(0f, finTrail));
    }
}

using UnityEngine;
using UnityEngine.Audio;

namespace Aquarium.Audio
{
    /// <summary>
    /// 水族箱聲景的素材與基準音量（AQ-135）。音檔只以 AudioClip 引用，換成正式素材時直接替換欄位；
    /// Build Audio 產生的是程序合成的佔位音。
    /// </summary>
    [CreateAssetMenu(menuName = "Aquarium/Audio Profile", fileName = "AquariumAudio")]
    public sealed class AquariumAudioProfile : ScriptableObject
    {
        [Header("混音器")]
        public AudioMixer mixer;
        public AudioMixerGroup ambienceGroup;
        public AudioMixerGroup equipmentGroup;
        public AudioMixerGroup uiGroup;

        [Header("環境（循環）")]
        public AudioClip roomTone;
        [Range(0f, 1f)] public float roomToneVolume = 0.35f;
        public AudioClip waterFlow;
        [Range(0f, 1f)] public float waterFlowVolume = 0.4f;
        [Tooltip("沒有過濾器時水流聲的比例（水面仍有微弱的流動）")]
        [Range(0f, 1f)] public float stillWaterFactor = 0.3f;

        [Header("設備（循環，3D）")]
        public AudioClip filterHum;
        [Tooltip("過濾器聲音的基準音量，索引 = 等級 − 1（外掛較吵、圓桶較安靜）")]
        public float[] filterVolume = { 0.55f, 0.35f };
        public AudioClip bubbles;
        [Range(0f, 1f)] public float bubblesVolume = 0.5f;
        [Tooltip("設備聲 3D 衰減的距離（公尺）：最小距離內為全音量，最大距離外為最小音量")]
        public Vector2 distanceRange = new Vector2(0.6f, 4f);
        [Tooltip("設備聲 3D 的比例（0 = 平面、1 = 完全依位置）")]
        [Range(0f, 1f)] public float spatialBlend = 0.6f;

        [Header("一次性音效")]
        public AudioClip feed;
        public AudioClip waterChange;
        public AudioClip glassScrub;
        [Tooltip("活性碳、除藻劑等加藥的音效")]
        public AudioClip dose;
        [Range(0f, 1f)] public float maintenanceVolume = 0.7f;
        public AudioClip uiClick;
        [Range(0f, 1f)] public float uiClickVolume = 0.5f;

        [Header("切換")]
        [Tooltip("設備安裝或移除時聲音淡入淡出的秒數")]
        [Min(0.01f)] public float fadeSeconds = 1.5f;
    }
}

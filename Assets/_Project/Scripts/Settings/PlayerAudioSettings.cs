using System;
using UnityEngine;
using UnityEngine.Audio;

namespace Aquarium.Settings
{
    /// <summary>音量分組（AQ-135），對應 AudioMixer 的群組。</summary>
    public enum AudioChannel
    {
        Master,
        Ambience,
        Equipment,
        UI,
    }

    /// <summary>
    /// 玩家的音量設定（AQ-135）：主音量、環境、設備、介面四組音量與靜音，存在 PlayerPrefs，
    /// 套用到 AudioMixer 公開的參數（MasterVolume、AmbienceVolume、EquipmentVolume、UIVolume，單位 dB）。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-50)]
    public sealed class PlayerAudioSettings : MonoBehaviour
    {
        public const float MinDecibels = -80f;
        public static readonly string[] ChannelNames = { "主音量", "環境", "設備", "介面" };
        private const string MutedKey = "Muted";

        [SerializeField] private AudioMixer mixer;
        [Tooltip("PlayerPrefs 的鍵名前綴；驗證用不同的前綴，不影響玩家的設定")]
        [SerializeField] private string prefsPrefix = "Aquarium.Audio.";

        private readonly float[] volumes = { 1f, 1f, 1f, 1f };
        private bool loaded;

        public bool Muted { get; private set; }
        public AudioMixer Mixer => mixer;
        public event Action Changed;

        public void Configure(AudioMixer audioMixer, string prefix = null)
        {
            mixer = audioMixer;
            if (!string.IsNullOrEmpty(prefix)) prefsPrefix = prefix;
            loaded = false;
        }

        private void OnEnable() => Load();

        /// <summary>mixer 只在 Start 之後才能可靠地 SetFloat，因此再套用一次。</summary>
        private void Start() => Apply();

        public float Volume(AudioChannel channel)
        {
            if (!loaded) Load();
            return volumes[(int)channel];
        }

        public void SetVolume(AudioChannel channel, float value)
        {
            if (!loaded) Load();
            volumes[(int)channel] = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat(prefsPrefix + channel, volumes[(int)channel]);
            PlayerPrefs.Save();
            Apply();
            Changed?.Invoke();
        }

        public void SetMuted(bool muted)
        {
            if (!loaded) Load();
            Muted = muted;
            PlayerPrefs.SetInt(prefsPrefix + MutedKey, muted ? 1 : 0);
            PlayerPrefs.Save();
            Apply();
            Changed?.Invoke();
        }

        /// <summary>從 PlayerPrefs 讀回設定（沒有存過時為全音量、不靜音）並套用。</summary>
        public void Load()
        {
            for (var i = 0; i < volumes.Length; i++)
                volumes[i] = Mathf.Clamp01(PlayerPrefs.GetFloat(prefsPrefix + (AudioChannel)i, 1f));
            Muted = PlayerPrefs.GetInt(prefsPrefix + MutedKey, 0) != 0;
            loaded = true;
            Apply();
        }

        /// <summary>刪除這個前綴存的所有設定（驗證清理用）。</summary>
        public void DeleteSaved()
        {
            for (var i = 0; i < volumes.Length; i++) PlayerPrefs.DeleteKey(prefsPrefix + (AudioChannel)i);
            PlayerPrefs.DeleteKey(prefsPrefix + MutedKey);
        }

        public void Apply()
        {
            if (mixer == null) return;
            for (var i = 0; i < volumes.Length; i++)
            {
                var value = volumes[i];
                if (i == (int)AudioChannel.Master && Muted) value = 0f;
                mixer.SetFloat(ParameterName((AudioChannel)i), ToDecibels(value));
            }
        }

        public static string ParameterName(AudioChannel channel) => channel + "Volume";

        /// <summary>0～1 的音量轉成 dB（0 為 −80 dB）。</summary>
        public static float ToDecibels(float volume) => volume <= 0.0001f ? MinDecibels : Mathf.Max(MinDecibels, 20f * Mathf.Log10(volume));
    }
}

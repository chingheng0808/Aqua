using System.Collections.Generic;
using Aquarium.Shop;
using Aquarium.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Aquarium.Audio
{
    /// <summary>
    /// 水族箱聲景（AQ-135）：啟用時建立固定的幾個 AudioSource（房間底噪、水流、過濾器、打氣石、一次性音效、介面），之後不再建立。
    /// 循環聲依目前安裝的設備決定目標音量並平滑淡入淡出，音量為 0 時停止播放；過濾器與打氣石的聲音放在出水口與打氣石的位置，
    /// 以 3D 衰減隨鏡頭距離變化。維護動作（WaterQuality.ActionApplied）播放一次性音效，UI 的按鈕播放點擊音。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AquariumSoundscape : MonoBehaviour
    {
        private enum Loop
        {
            Room,
            Water,
            Filter,
            Bubbles,
        }

        [SerializeField] private AquariumAudioProfile profile;
        [SerializeField] private EquipmentController equipment;
        [SerializeField] private WaterQuality quality;
        [SerializeField] private Transform filterAnchor;
        [SerializeField] private Transform airStoneAnchor;
        [SerializeField] private UIDocument document;

        private readonly AudioSource[] loops = new AudioSource[4];
        private readonly float[] current = new float[4];
        private readonly float[] target = new float[4];
        private AudioSource oneShot, ui;
        private WaterQuality subscribedQuality;
        private VisualElement clickRoot;
        private bool hasOverride;
        private int overrideFilterTier;
        private bool overrideAirStone;
        private bool ambientMuted;

        /// <summary>最近一次播放的一次性音效（驗證用）。</summary>
        public AudioClip LastOneShot { get; private set; }
        public int SourceCount => GetComponentsInChildren<AudioSource>(true).Length;

        public void Configure(AquariumAudioProfile audioProfile, EquipmentController equipmentController, WaterQuality waterQuality,
            Transform filter, Transform airStone, UIDocument uiDocument)
        {
            profile = audioProfile;
            equipment = equipmentController;
            quality = waterQuality;
            filterAnchor = filter;
            airStoneAnchor = airStone;
            document = uiDocument;
        }

        /// <summary>不經過 EquipmentController 指定設備狀態（驗證用）。</summary>
        public void OverrideEquipment(int filterTier, bool airStone)
        {
            hasOverride = true;
            overrideFilterTier = filterTier;
            overrideAirStone = airStone;
        }

        private void OnEnable()
        {
            Bind();
            SetAmbientMuted(Wallpaper.WallpaperController.MuteMainAmbient);
            if (Application.isPlaying && FindAnyObjectByType<AudioListener>() == null && Camera.main != null)
                Camera.main.gameObject.AddComponent<AudioListener>();
        }

        private void OnDisable()
        {
            if (subscribedQuality != null) subscribedQuality.ActionApplied -= OnActionApplied;
            subscribedQuality = null;
            clickRoot?.UnregisterCallback<ClickEvent>(OnClick, TrickleDown.TrickleDown);
            clickRoot = null;
        }

        /// <summary>建立音源並訂閱事件（編輯模式的驗證也直接呼叫）；重複呼叫不會多建音源。</summary>
        public void Bind()
        {
            if (profile == null) return;
            EnsureSources();
            if (quality != null && subscribedQuality != quality)
            {
                if (subscribedQuality != null) subscribedQuality.ActionApplied -= OnActionApplied;
                quality.ActionApplied += OnActionApplied;
                subscribedQuality = quality;
            }
            if (document != null && document.rootVisualElement != null && clickRoot == null)
            {
                clickRoot = document.rootVisualElement;
                clickRoot.RegisterCallback<ClickEvent>(OnClick, TrickleDown.TrickleDown);
            }
        }

        private void EnsureSources()
        {
            if (loops[0] != null) return;
            loops[(int)Loop.Room] = CreateSource("RoomTone", profile.roomTone, profile.ambienceGroup, loop: true, spatial: false);
            loops[(int)Loop.Water] = CreateSource("WaterFlow", profile.waterFlow, profile.ambienceGroup, loop: true, spatial: false);
            loops[(int)Loop.Filter] = CreateSource("Filter", profile.filterHum, profile.equipmentGroup, loop: true, spatial: true);
            loops[(int)Loop.Bubbles] = CreateSource("Bubbles", profile.bubbles, profile.equipmentGroup, loop: true, spatial: true);
            oneShot = CreateSource("Maintenance", null, profile.ambienceGroup, loop: false, spatial: false);
            ui = CreateSource("UI", null, profile.uiGroup, loop: false, spatial: false);
            for (var i = 0; i < current.Length; i++) current[i] = 0f;
        }

        private AudioSource CreateSource(string sourceName, AudioClip clip, UnityEngine.Audio.AudioMixerGroup group, bool loop, bool spatial)
        {
            var child = transform.Find(sourceName);
            if (child == null)
            {
                child = new GameObject(sourceName).transform;
                child.SetParent(transform, false);
            }
            var source = child.GetComponent<AudioSource>();
            if (source == null) source = child.gameObject.AddComponent<AudioSource>();
            source.clip = clip;
            source.outputAudioMixerGroup = group;
            source.loop = loop;
            source.playOnAwake = false;
            source.volume = 0f;
            source.spatialBlend = spatial ? profile.spatialBlend : 0f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = profile.distanceRange.x;
            source.maxDistance = profile.distanceRange.y;
            source.dopplerLevel = 0f;
            return source;
        }

        private void Update() => Tick(Time.unscaledDeltaTime);

        /// <summary>桌面播放權交接只影響環境循環，主視窗的 UI／維護音效保持獨立。</summary>
        public void SetAmbientMuted(bool muted)
        {
            ambientMuted = muted;
            if (!muted) return;
            for (var i = 0; i < loops.Length; i++)
            {
                current[i] = 0;
                if (loops[i] != null) { loops[i].volume = 0; loops[i].Stop(); }
            }
        }

        /// <summary>目前設備對應的目標音量（Room、Water、Filter、Bubbles）。</summary>
        public static void Targets(AquariumAudioProfile audio, int filterTier, bool airStone, float[] result)
        {
            result[(int)Loop.Room] = audio.roomToneVolume;
            result[(int)Loop.Water] = audio.waterFlowVolume * (filterTier > 0 ? 1f : audio.stillWaterFactor);
            var tiers = audio.filterVolume;
            result[(int)Loop.Filter] = filterTier > 0 && tiers != null && tiers.Length > 0 ? tiers[Mathf.Clamp(filterTier - 1, 0, tiers.Length - 1)] : 0f;
            result[(int)Loop.Bubbles] = airStone ? audio.bubblesVolume : 0f;
        }

        /// <summary>推進淡入淡出；驗證以固定步長直接呼叫。</summary>
        public void Tick(float deltaTime)
        {
            if (profile == null || loops[0] == null || ambientMuted) return;
            var filterTier = hasOverride ? overrideFilterTier : equipment != null ? equipment.FilterTier : 0;
            var airStone = hasOverride ? overrideAirStone : equipment != null && equipment.HasAirStone;
            Targets(profile, filterTier, airStone, target);
            if (filterAnchor != null) loops[(int)Loop.Filter].transform.position = filterAnchor.position;
            if (airStoneAnchor != null) loops[(int)Loop.Bubbles].transform.position = airStoneAnchor.position;
            var step = deltaTime / profile.fadeSeconds;
            for (var i = 0; i < loops.Length; i++)
            {
                current[i] = Mathf.MoveTowards(current[i], target[i], step);
                var source = loops[i];
                source.volume = current[i];
                if (!Application.isPlaying || source.clip == null) continue;
                if (current[i] > 0f && !source.isPlaying) source.Play();
                else if (current[i] <= 0f && source.isPlaying) source.Stop();
            }
        }

        /// <summary>循環聲目前的音量（Room、Water、Filter、Bubbles 的順序）。</summary>
        public float LoopVolume(int index) => current[index];

        private void OnActionApplied(string action)
        {
            if (profile == null) return;
            var clip = action switch
            {
                "feed" => profile.feed,
                "water" => profile.waterChange,
                "glass" => profile.glassScrub,
                _ => profile.dose,
            };
            PlayOneShot(clip, profile.maintenanceVolume);
        }

        public void PlayOneShot(AudioClip clip, float volume)
        {
            if (clip == null || oneShot == null) return;
            LastOneShot = clip;
            if (Application.isPlaying) oneShot.PlayOneShot(clip, volume);
        }

        private void OnClick(ClickEvent evt)
        {
            if (evt.target is Button && profile != null) PlayClick();
        }

        public void PlayClick()
        {
            if (profile == null || ui == null || profile.uiClick == null) return;
            LastOneShot = profile.uiClick;
            if (Application.isPlaying) ui.PlayOneShot(profile.uiClick, profile.uiClickVolume);
        }
    }
}

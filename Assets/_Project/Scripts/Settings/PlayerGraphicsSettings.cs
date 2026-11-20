using System;
using System.Collections.Generic;
using Aquarium.Water;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aquarium.Settings
{
    /// <summary>畫質等級（AQ-123）。</summary>
    public enum GraphicsQuality
    {
        Low,
        Medium,
        High,
    }

    /// <summary>一個畫質等級對應的參數（AQ-123）。純資料，驗證直接比較。</summary>
    public readonly struct GraphicsPreset
    {
        public readonly float RenderScale;
        public readonly int Msaa;
        public readonly bool Ssao;
        public readonly LightShadows LampShadows;
        /// <summary>水中體積光的強度倍率（0 = 關閉）。</summary>
        public readonly float Volumetric;
        public readonly int VolumetricSteps;
        public readonly bool LightShafts;

        public GraphicsPreset(float renderScale, int msaa, bool ssao, LightShadows lampShadows, float volumetric, int volumetricSteps, bool lightShafts)
        {
            RenderScale = renderScale;
            Msaa = msaa;
            Ssao = ssao;
            LampShadows = lampShadows;
            Volumetric = volumetric;
            VolumetricSteps = volumetricSteps;
            LightShafts = lightShafts;
        }

        /// <summary>
        /// 各等級的參數。高 = 原本的畫面；中：解析度 85%、硬邊陰影、體積光取樣減少；
        /// 低：解析度 75%、關 SSAO、體積光與光柱。水草的像素著色是主要成本，解析度影響最大。
        /// MSAA 2× 在 Apple GPU（tile-based）上很便宜，關掉後細長的苦草葉會明顯鋸齒，所以每個等級都保留；
        /// 也不用 FSR：沒有反鋸齒時銳化會把細葉放大成方塊。低畫質保留硬邊陰影，否則水草沒有陰影會過亮。
        /// </summary>
        public static GraphicsPreset For(GraphicsQuality quality) => quality switch
        {
            GraphicsQuality.Low => new GraphicsPreset(0.75f, 2, false, LightShadows.Hard, 0f, 4, false),
            GraphicsQuality.Medium => new GraphicsPreset(0.85f, 2, true, LightShadows.Hard, 1f, 6, true),
            _ => new GraphicsPreset(1f, 2, true, LightShadows.Soft, 1f, 8, true),
        };
    }

    /// <summary>
    /// 玩家自訂的畫質與幀率（AQ-123）：幀率上限（30／60／無限制）與畫質等級（低／中／高），存在 PlayerPrefs。
    ///
    /// 畫質會在執行期修改目前生效的 URP 資產（render scale、MSAA）與其 Renderer 的 SSAO，
    /// 停用、停止 Play 或結束遊戲時還原成原本的值，不寫進專案設定；燈具陰影、體積光與光柱只改場景中的物件。
    /// Editor 的 Aquarium/Dev/Frame Limit 在這個元件啟用時被遊戲內的設定取代。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-400)]
    public sealed class PlayerGraphicsSettings : MonoBehaviour
    {
        public const string QualityKey = "Aquarium.Graphics.Quality";
        public const string FrameRateKey = "Aquarium.Graphics.FrameRate";
        /// <summary>可選的幀率上限；-1 = 無限制。</summary>
        public static readonly int[] FrameRates = { 30, 60, -1 };

        [Tooltip("水族燈（陰影依畫質調整）")]
        [SerializeField] private Light[] lamps = Array.Empty<Light>();
        [Tooltip("光柱（低畫質關閉）")]
        [SerializeField] private GameObject lightShafts;
        [Tooltip("PlayerPrefs 的鍵名前綴；驗證用不同的前綴，不影響玩家的設定")]
        [SerializeField] private string prefsPrefix = "";
        [SerializeField] private GraphicsQuality defaultQuality = GraphicsQuality.High;
        [SerializeField] private int defaultFrameRate = 30;
        [Tooltip("失焦時的幀率上限，降低背景運算與發熱；不會提高玩家較低的上限")]
        [Min(1)] [SerializeField] private int backgroundFrameRate = 10;
        private bool focused = true;
        private FrameRateOverride activeOverride;

        private UniversalRenderPipelineAsset pipeline;
        private bool captured;
        private float originalScale;
        private int originalMsaa;
        private readonly List<(ScriptableRendererFeature feature, bool active)> originalFeatures = new List<(ScriptableRendererFeature, bool)>();
        private LightShadows[] originalShadows = Array.Empty<LightShadows>();
        private bool originalShafts;
        private VolumeProfile runtimeProfile;
        private UnderwaterVolume water;
        private Volume volume;
        private float smoothedDelta = 1f / 60f;
        private int originalFrameRate = -1;
        private bool frameRateOwned;

        public GraphicsQuality Quality { get; private set; }
        public int FrameRate { get; private set; }
        /// <summary>平滑後的目前 FPS（設定面板顯示用）。</summary>
        public float CurrentFps => 1f / Mathf.Max(1e-4f, smoothedDelta);

        /// <summary>設定變更後觸發（面板更新用）。</summary>
        public event Action Changed;

        /// <summary>場景中啟用的設定；沒有時為 null。</summary>
        public static PlayerGraphicsSettings Active { get; private set; }

        /// <summary>短期量測借用幀率控制，不寫入玩家設定；支援巢狀與提前釋放。</summary>
        public sealed class FrameRateOverride : IDisposable
        {
            private readonly PlayerGraphicsSettings owner;
            internal readonly FrameRateOverride Previous;
            internal int Rate;
            internal bool Disposed;
            internal FrameRateOverride(PlayerGraphicsSettings settings, int rate, FrameRateOverride previous)
            { owner = settings; Rate = rate <= 0 ? -1 : rate; Previous = previous; }
            public void SetFrameRate(int rate)
            {
                if (Disposed) throw new ObjectDisposedException(nameof(FrameRateOverride));
                Rate = rate <= 0 ? -1 : rate;
                if (owner != null) owner.ApplyFrameRate();
            }
            public void Dispose()
            {
                if (Disposed) return;
                Disposed = true;
                if (owner != null) owner.ApplyFrameRate();
            }
        }

        public FrameRateOverride OverrideFrameRate(int rate)
        {
            activeOverride = new FrameRateOverride(this, rate, activeOverride);
            ApplyFrameRate();
            return activeOverride;
        }

        private void ApplyFrameRate()
        {
            while (activeOverride != null && activeOverride.Disposed) activeOverride = activeOverride.Previous;
            if (!frameRateOwned) return;
            var target = activeOverride != null ? activeOverride.Rate : focused ? FrameRate :
                FrameRate > 0 ? Mathf.Min(FrameRate, Mathf.Max(1, backgroundFrameRate)) : Mathf.Max(1, backgroundFrameRate);
            if (Application.targetFrameRate != target) Application.targetFrameRate = target;
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            focused = hasFocus;
            ApplyFrameRate();
        }

        public void Configure(Light[] lampLights, GameObject shafts)
        {
            lamps = lampLights ?? Array.Empty<Light>();
            lightShafts = shafts;
        }

        /// <summary>指定要調整的 URP 資產（驗證用暫時的複本）；不指定時用目前生效的資產。</summary>
        internal void UsePipeline(UniversalRenderPipelineAsset asset) => pipeline = asset;

        internal void UsePrefsPrefix(string prefix) => prefsPrefix = prefix;

        private void OnEnable()
        {
            Active = this;
            focused = Application.isFocused;
            Application.quitting -= Restore;
            Application.quitting += Restore;
            if (!frameRateOwned) originalFrameRate = Application.targetFrameRate;
            frameRateOwned = true;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
#endif
            Load();
            Apply();
        }

        private void OnDisable()
        {
            Application.quitting -= Restore;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
#endif
            Restore();
            // 交還幀率上限：還原啟用前的值（Editor 停止 Play 時已在 ExitingPlayMode 交還，這裡不動）。
            if (frameRateOwned) Application.targetFrameRate = originalFrameRate;
            frameRateOwned = false;
            activeOverride = null;
            if (Active == this) Active = null;
        }

        private void LateUpdate()
        {
            smoothedDelta = Mathf.Lerp(smoothedDelta, Time.unscaledDeltaTime, 0.05f);
            // Editor 的 Frame Limit 選單在進入 Play 時會設定 targetFrameRate；遊戲內的設定優先。
            ApplyFrameRate();
        }

#if UNITY_EDITOR
        /// <summary>Editor 停止 Play：ExitingPlayMode 時 EditorFrameLimit 已改回不限制，之後的 OnDisable 不再改動幀率上限。</summary>
        private void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode) frameRateOwned = false;
        }
#endif

        public void SetQuality(GraphicsQuality quality)
        {
            Quality = quality;
            PlayerPrefs.SetInt(prefsPrefix + QualityKey, (int)quality);
            PlayerPrefs.Save();
            Apply();
        }

        /// <summary>設定幀率上限；-1 = 無限制。</summary>
        public void SetFrameRate(int frameRate)
        {
            FrameRate = frameRate <= 0 ? -1 : frameRate;
            PlayerPrefs.SetInt(prefsPrefix + FrameRateKey, FrameRate);
            PlayerPrefs.Save();
            Apply();
        }

        private void Load()
        {
            Quality = (GraphicsQuality)Mathf.Clamp(PlayerPrefs.GetInt(prefsPrefix + QualityKey, (int)defaultQuality), 0, 2);
            var rate = PlayerPrefs.GetInt(prefsPrefix + FrameRateKey, defaultFrameRate);
            FrameRate = rate <= 0 ? -1 : rate;
        }

        /// <summary>套用目前的畫質與幀率。</summary>
        public void Apply()
        {
            var preset = GraphicsPreset.For(Quality);
            ApplyFrameRate();
            Capture();
            if (pipeline != null)
            {
                pipeline.renderScale = preset.RenderScale;
                pipeline.msaaSampleCount = preset.Msaa;
            }
            foreach (var (feature, active) in originalFeatures)
                feature.SetActive(active && preset.Ssao);
            foreach (var lamp in lamps)
                if (lamp != null) lamp.shadows = preset.LampShadows;
            if (lightShafts != null) lightShafts.SetActive(preset.LightShafts);
            ApplyVolumetric(preset);
            Changed?.Invoke();
        }

        /// <summary>第一次套用前記下 URP 資產與 SSAO 的原值，還原時用。</summary>
        private void Capture()
        {
            if (captured) return;
            if (pipeline == null) pipeline = (QualitySettings.renderPipeline ?? UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;
            if (pipeline != null)
            {
                originalScale = pipeline.renderScale;
                originalMsaa = pipeline.msaaSampleCount;
            }
            // SSAO：目前 URP 資產的所有 Renderer 中的 ScreenSpaceAmbientOcclusion（類別是 internal，以名稱判斷）。
            originalFeatures.Clear();
            if (pipeline != null)
                foreach (var data in pipeline.rendererDataList)
                {
                    if (data == null) continue;
                    foreach (var feature in data.rendererFeatures)
                        if (feature != null && feature.GetType().Name == "ScreenSpaceAmbientOcclusion")
                            originalFeatures.Add((feature, feature.isActive));
                }
            originalShadows = new LightShadows[lamps.Length];
            for (var i = 0; i < lamps.Length; i++) originalShadows[i] = lamps[i] != null ? lamps[i].shadows : LightShadows.None;
            originalShafts = lightShafts != null && lightShafts.activeSelf;
            captured = true;
        }

        /// <summary>還原 URP 資產、SSAO、燈具陰影與光柱（停用、停止 Play、結束遊戲時）；不寫進專案設定。</summary>
        public void Restore()
        {
            if (!captured) return;
            if (pipeline != null)
            {
                pipeline.renderScale = originalScale;
                pipeline.msaaSampleCount = originalMsaa;
            }
            foreach (var (feature, active) in originalFeatures)
                if (feature != null) feature.SetActive(active);
            for (var i = 0; i < lamps.Length && i < originalShadows.Length; i++)
                if (lamps[i] != null) lamps[i].shadows = originalShadows[i];
            if (lightShafts != null) lightShafts.SetActive(originalShafts);
            captured = false;
            if (runtimeProfile != null)
            {
                if (volume != null && volume.profile == runtimeProfile) volume.profile = null;
                if (Application.isPlaying) Destroy(runtimeProfile); else DestroyImmediate(runtimeProfile);
                runtimeProfile = null;
                water = null;
            }
        }

        /// <summary>水中體積光：以本物件的執行期 Volume 覆寫取樣數與強度（只在需要降低時）。</summary>
        private void ApplyVolumetric(in GraphicsPreset preset)
        {
            var reduce = preset.Volumetric < 0.999f || preset.VolumetricSteps < 8;
            if (!reduce)
            {
                if (volume != null) volume.enabled = false;
                return;
            }
            if (runtimeProfile == null)
            {
                runtimeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                runtimeProfile.hideFlags = HideFlags.DontSave;
                water = runtimeProfile.Add<UnderwaterVolume>();
                water.volumetricSteps.overrideState = true;
            }
            if (volume == null)
            {
                volume = GetComponent<Volume>();
                if (volume == null) volume = gameObject.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 20f;
            }
            volume.profile = runtimeProfile;
            volume.enabled = true;
            water.volumetricSteps.value = preset.VolumetricSteps;
            // 關閉時直接覆寫成 0；只減少取樣時保留場景（含日夜週期）的強度。
            water.volumetricIntensity.overrideState = preset.Volumetric <= 0f;
            water.volumetricIntensity.value = 0f;
        }
    }
}

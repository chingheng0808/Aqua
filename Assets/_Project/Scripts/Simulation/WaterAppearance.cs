using Aquarium.Lighting;
using Aquarium.Water;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aquarium.Simulation
{
    /// <summary>
    /// 把水質接到水體的畫面（AQ-111），以及玻璃內側的藻斑（AQ-112）：
    /// - 藻類：吸收紅光與藍光、散射偏綠，能見度下降（綠水）
    /// - 單寧：強烈吸收藍光，整缸變成琥珀茶色，能見度大致維持（黑水）
    /// - 濁度：濃度與散射上升，遠處霧化成灰白；懸浮微粒變多、變明顯
    ///
    /// 吸收與濃度由這裡的執行期 Volume 覆寫（不修改 Volume Profile 資產）；散射色的明暗仍由日夜週期決定，
    /// 這裡只給它一個色調（<see cref="AquariumDayCycle.WaterTint"/>）。水質乾淨時結果與原本的場景完全相同。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Volume))]
    [DefaultExecutionOrder(60)]
    public sealed class WaterAppearance : MonoBehaviour
    {
        [SerializeField] private WaterQuality quality;
        [SerializeField] private AquariumDayCycle dayCycle;
        [SerializeField] private SuspendedParticles particles;

        [Header("乾淨的水（取自場景的 UnderwaterVolume）")]
        [SerializeField] private Vector3 baseAbsorption = new Vector3(0.75f, 0.36f, 0.55f);
        [Min(0f)] [SerializeField] private float baseDensity = 1f;

        [Header("藻類為 1 時")]
        [Tooltip("增加的 RGB 吸收（1/公尺）：紅藍被吃掉，只剩綠")]
        [SerializeField] private Vector3 algaeAbsorption = new Vector3(3.2f, 0.7f, 3.8f);
        [Tooltip("增加的濃度：綠水的能見度下降")]
        [Min(0f)] [SerializeField] private float algaeDensity = 0.8f;
        [Tooltip("散射色的倍率：綠色、較亮")]
        [SerializeField] private Color algaeScatter = new Color(0.7f, 2.6f, 0.8f);

        [Header("單寧為 1 時")]
        [SerializeField] private Vector3 tanninAbsorption = new Vector3(0.6f, 2f, 6.5f);
        [Min(0f)] [SerializeField] private float tanninDensity = 0.1f;
        [Tooltip("散射色的倍率：場景的散射色偏青（紅色很少），要大幅放大紅色才會變成琥珀色")]
        [SerializeField] private Color tanninScatter = new Color(6f, 1.1f, 0.2f);

        [Header("濁度為 1 時")]
        [SerializeField] private Vector3 turbidityAbsorption = new Vector3(0.5f, 0.5f, 0.6f);
        [Min(0f)] [SerializeField] private float turbidityDensity = 2.5f;
        [Tooltip("散射色的倍率：灰白、明顯變亮（場景的散射色偏青，紅色放大較多才會接近中性的乳白）")]
        [SerializeField] private Color turbidityScatter = new Color(9f, 3.2f, 2.6f);

        [Header("玻璃藻斑（AQ-112）")]
        [Tooltip("照在玻璃內側藻斑上的燈光倍率（乘上日夜週期的燈光顏色與強度）")]
        [Min(0f)] [SerializeField] private float glassLight = 1.2f;

        private static readonly int GlassDirtId = Shader.PropertyToID("_AquaGlassDirt");
        private static readonly int GlassLightId = Shader.PropertyToID("_AquaGlassLight");
        [Header("過渡")]
        [Tooltip("畫面追上水質的時間常數（秒，不受時間加速影響）：換水、刷玻璃後水色與藻斑在幾秒內漸漸改變")]
        [Min(0f)] [SerializeField] private float smoothing = 0.8f;

        private WaterQualityState shown;
        private bool hasShown;
        private VolumeProfile runtimeProfile;
        private UnderwaterVolume water;

        public void Configure(WaterQuality waterQuality, AquariumDayCycle cycle, SuspendedParticles suspended,
            Vector3 cleanAbsorption, float cleanDensity)
        {
            quality = waterQuality;
            dayCycle = cycle;
            particles = suspended;
            baseAbsorption = cleanAbsorption;
            baseDensity = cleanDensity;
        }

        private void OnEnable()
        {
            // 執行期的 Profile：只覆寫吸收與濃度，其餘參數由場景的 Volume 決定。
            runtimeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            runtimeProfile.hideFlags = HideFlags.DontSave;
            water = runtimeProfile.Add<UnderwaterVolume>();
            water.absorption.overrideState = true;
            water.density.overrideState = true;
            var volume = GetComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 13f;
            volume.profile = runtimeProfile;
            Apply();
        }

        private void OnDisable()
        {
            if (dayCycle != null) dayCycle.WaterTint = Color.white;
            if (particles != null) particles.Turbidity = 0f;
            // 其他場景的玻璃不受影響：全域髒污歸零。
            Shader.SetGlobalFloat(GlassDirtId, 0f);
            var volume = GetComponent<Volume>();
            if (volume != null && volume.profile == runtimeProfile) volume.profile = null;
            if (runtimeProfile != null) DestroyImmediate(runtimeProfile);
            runtimeProfile = null;
            water = null;
        }

        private void LateUpdate()
        {
            Ease(Time.unscaledDeltaTime);
            Apply();
        }

        /// <summary>畫面立即跳到目前的水質（Dev 預設、讀檔用）。</summary>
        public void Snap()
        {
            shown = quality != null ? quality.State : default;
            hasShown = true;
            Apply();
        }

        /// <summary>顯示的水質以指數方式追上實際的水質。</summary>
        private void Ease(float deltaTime)
        {
            var target = quality != null ? quality.State : default;
            if (!hasShown || smoothing <= 0f)
            {
                shown = target;
                hasShown = true;
                return;
            }
            var k = 1f - Mathf.Exp(-deltaTime / smoothing);
            shown.turbidity = Mathf.Lerp(shown.turbidity, target.turbidity, k);
            shown.algae = Mathf.Lerp(shown.algae, target.algae, k);
            shown.tannin = Mathf.Lerp(shown.tannin, target.tannin, k);
            shown.glassDirt = Mathf.Lerp(shown.glassDirt, target.glassDirt, k);
        }

        /// <summary>依顯示中的水質更新 Volume、日夜週期的散射色調、懸浮微粒與玻璃藻斑。</summary>
        public void Apply()
        {
            if (!hasShown) Snap();
            var state = shown;
            Evaluate(state, out var absorption, out var density, out var tint);
            if (water != null)
            {
                water.absorption.value = absorption;
                water.density.value = density;
            }
            if (dayCycle != null && dayCycle.WaterTint != tint) dayCycle.WaterTint = tint;
            if (particles != null) particles.Turbidity = state.turbidity;
            // 玻璃藻斑（AQ-112）：髒污與照在玻璃內側的燈光（跟著日夜週期明暗與色溫）。
            Shader.SetGlobalFloat(GlassDirtId, Mathf.Clamp01(state.glassDirt));
            var light = dayCycle != null ? dayCycle.State.LightColor.linear * (dayCycle.State.Intensity * Mathf.Max(dayCycle.LampScale, 0.15f)) : Color.white;
            Shader.SetGlobalVector(GlassLightId, new Vector4(light.r, light.g, light.b, 0f) * glassLight);
        }

        /// <summary>水質對應的吸收（1/公尺）、濃度與散射色調。純運算，驗證直接呼叫。</summary>
        public void Evaluate(in WaterQualityState state, out Vector3 absorption, out float density, out Color scatterTint)
        {
            var a = Mathf.Clamp01(state.algae);
            var t = Mathf.Clamp01(state.tannin);
            var m = Mathf.Clamp01(state.turbidity);
            absorption = baseAbsorption + algaeAbsorption * a + tanninAbsorption * t + turbidityAbsorption * m;
            // 濃度同時放大吸收與散射；以乾淨時的濃度為基準疊加。
            density = baseDensity * (1f + algaeDensity * a + tanninDensity * t + turbidityDensity * m);
            // 散射色調：從白色（不改變）朝各自的顏色內插，三者相乘。
            scatterTint = Color.Lerp(Color.white, algaeScatter, a) * Color.Lerp(Color.white, tanninScatter, t) *
                          Color.Lerp(Color.white, turbidityScatter, m);
            scatterTint.a = 1f;
        }
    }
}

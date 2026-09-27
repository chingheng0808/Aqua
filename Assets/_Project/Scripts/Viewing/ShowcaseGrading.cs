using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aquarium.Viewing
{
    /// <summary>
    /// 觀賞畫面的動態後製（AQ-78）：依燈具色溫調整白平衡，並提供景深給微距模式（AQ-79）。
    ///
    /// 固定的後製（Tonemapping、Bloom、底片顆粒、暗角）放在 Showcase_VolumeProfile 資產；會隨時間變動的
    /// White Balance 與 Depth of Field 放在這個元件執行期建立的 VolumeProfile（不存檔），
    /// 透過 <see cref="Volume.profile"/> 交給同物件的 Volume，逐幀改參數不會弄髒資產或場景檔。
    ///
    /// 色溫換算：燈具色溫（K）→ 黑體軌跡上的色度 x → URP White Balance 的 temperature
    /// （URP 以 temperature 決定「要校正掉的光源白點」，見 ColorUtils.ColorBalanceToLMSCoeffs）。
    /// 校正強度 1 = 完全中性，小於 1 保留一部分燈光的色調（日出日落的暖色、夜間的藍）。
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Volume))]
    [DisallowMultipleComponent]
    public sealed class ShowcaseGrading : MonoBehaviour
    {
        /// <summary>URP White Balance 的中性白點（D65）的色度 x。</summary>
        private const float NeutralX = 0.31271f;

        [Header("白平衡")]
        [Tooltip("目前燈具的色溫（K）；日夜週期（AQ-81）會逐幀設定")]
        [Range(1500f, 20000f)] [SerializeField] private float lampKelvin = 7000f;
        [Tooltip("校正強度：1 = 把燈光校正成中性白，0 = 不校正")]
        [Range(0f, 1f)] [SerializeField] private float correction = 0.85f;
        [Tooltip("額外的色調偏移（White Balance tint），補償水體吸收造成的偏綠；正值偏洋紅")]
        [Range(-30f, 30f)] [SerializeField] private float waterTint = 2f;

        [Header("景深（微距模式）")]
        [SerializeField] private bool depthOfField;
        [Tooltip("對焦距離（公尺）")]
        [Min(0.05f)] [SerializeField] private float focusDistance = 0.3f;
        [Tooltip("光圈 f 值；越小景深越淺")]
        [Range(1f, 32f)] [SerializeField] private float aperture = 2.8f;
        [Tooltip("焦距（mm）")]
        [Range(10f, 300f)] [SerializeField] private float focalLength = 100f;

        private VolumeProfile runtimeProfile;
        private WhiteBalance whiteBalance;
        private DepthOfField dof;

        public float LampKelvin { get => lampKelvin; set => lampKelvin = Mathf.Clamp(value, 1500f, 20000f); }
        public float Correction { get => correction; set => correction = Mathf.Clamp01(value); }
        /// <summary>目前套用的 White Balance temperature（-100～100）。</summary>
        public float AppliedTemperature => whiteBalance != null ? whiteBalance.temperature.value : 0f;
        public bool DepthOfFieldEnabled => depthOfField;
        public float FocusDistance => focusDistance;

        /// <summary>開關景深並設定對焦（微距模式逐幀呼叫）。</summary>
        public void SetDepthOfField(bool enabled, float distance, float fNumber, float focalLengthMillimeters)
        {
            depthOfField = enabled;
            focusDistance = Mathf.Max(0.05f, distance);
            aperture = Mathf.Clamp(fNumber, 1f, 32f);
            focalLength = Mathf.Clamp(focalLengthMillimeters, 10f, 300f);
            Apply();
        }

        private void OnEnable()
        {
            runtimeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            runtimeProfile.name = "ShowcaseGrading (runtime)";
            runtimeProfile.hideFlags = HideFlags.HideAndDontSave;
            whiteBalance = runtimeProfile.Add<WhiteBalance>(true);
            dof = runtimeProfile.Add<DepthOfField>(true);
            dof.mode.Override(DepthOfFieldMode.Bokeh);
            GetComponent<Volume>().profile = runtimeProfile;
            Apply();
        }

        private void OnDisable()
        {
            var volume = GetComponent<Volume>();
            if (volume != null && volume.profile == runtimeProfile) volume.profile = null;
            if (runtimeProfile != null)
            {
                if (Application.isPlaying) Destroy(runtimeProfile); else DestroyImmediate(runtimeProfile);
            }
            runtimeProfile = null;
            whiteBalance = null;
            dof = null;
        }

        private void OnValidate() => Apply();

        private void LateUpdate() => Apply();

        private void Apply()
        {
            if (whiteBalance == null || dof == null) return;
            whiteBalance.temperature.Override(TemperatureFor(lampKelvin) * correction);
            whiteBalance.tint.Override(waterTint);
            dof.active = depthOfField;
            dof.focusDistance.Override(focusDistance);
            dof.aperture.Override(aperture);
            dof.focalLength.Override(focalLength);
        }

        /// <summary>燈具色溫 → 完全中性化所需的 URP White Balance temperature（-100～100）。</summary>
        public static float TemperatureFor(float kelvin)
        {
            var x = PlanckianX(kelvin);
            // URP：t1 = temperature / 60，白點 x = 0.31271 - t1 × (t1 < 0 ? 0.1 : 0.05)。
            var t1 = x > NeutralX ? (NeutralX - x) / 0.1f : (NeutralX - x) / 0.05f;
            return Mathf.Clamp(t1 * 60f, -100f, 100f);
        }

        /// <summary>黑體軌跡的色度 x（Kim et al. 的三次近似，1667～25000 K）。</summary>
        public static float PlanckianX(float kelvin)
        {
            var t = Mathf.Clamp(kelvin, 1667f, 25000f);
            var t2 = t * t;
            var t3 = t2 * t;
            return t <= 4000f
                ? -0.2661239e9f / t3 - 0.2343589e6f / t2 + 0.8776956e3f / t + 0.179910f
                : -3.0258469e9f / t3 + 2.1070379e6f / t2 + 0.2226347e3f / t + 0.240390f;
        }
    }
}

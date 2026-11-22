using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aquarium.Water
{
    /// <summary>
    /// 水中光學參數（AQ-27），由 <see cref="Aquarium.Rendering.UnderwaterAbsorptionFeature"/> 讀取。
    ///
    /// 視線在水中走 d 公尺後，每個通道剩下 T = exp(−σ·density·d)，其餘由散射色補上：
    /// color = lerp(散射色, 原色, T)。σ 紅 > 綠、藍，所以遠處先失去紅色、偏向藍綠。
    ///
    /// 數值刻意比真實清水大一個量級：真實清水的紅光吸收約 0.45/m，在 45 公分深的缸裡幾乎看不出來，
    /// 觀賞缸的「水感」其實來自微粒散射與色素，這裡用較大的係數代表它們的綜合效果。
    /// </summary>
    [Serializable, VolumeComponentMenu("Aquarium/Underwater")]
    [SupportedOnRenderPipeline(typeof(UniversalRenderPipelineAsset))]
    public sealed class UnderwaterVolume : VolumeComponent
    {
        [Tooltip("開啟水中吸收與散射")]
        public BoolParameter enable = new BoolParameter(false);

        [Tooltip("RGB 各自的吸收係數（1/公尺）。紅光衰減最快")]
        public Vector3Parameter absorption = new Vector3Parameter(new Vector3(0.75f, 0.36f, 0.55f));

        [Tooltip("整體濃度倍率，同時放大吸收與散射。0 = 完全清澈")]
        public MinFloatParameter density = new MinFloatParameter(1f, 0f);

        [Tooltip("水體本身的散射色（線性、HDR）。視線越長越趨近這個顏色")]
        public ColorParameter scatterColor = new ColorParameter(new Color(0.03f, 0.042f, 0.03f), hdr: true, showAlpha: false, showEyeDropper: true);

        [Header("焦散（AQ-28）")]
        [Tooltip("焦散強度。0 = 關閉；只影響使用 Aquarium/UnderwaterLit 等水下 shader 的物件")]
        public ClampedFloatParameter causticsIntensity = new ClampedFloatParameter(1f, 0f, 2f);

        [Tooltip("焦散細胞大小（公尺）。數值越大紋路越粗")]
        public MinFloatParameter causticsScale = new MinFloatParameter(0.05f, 0.005f);

        [Tooltip("紋路流動與變形的速度")]
        public MinFloatParameter causticsSpeed = new MinFloatParameter(0.6f, 0f);

        [Tooltip("RGB 錯開的距離（公尺），做出亮紋邊緣的色散")]
        public ClampedFloatParameter causticsDispersion = new ClampedFloatParameter(0f, 0f, 0.01f);

        [Tooltip("隨水深衰減（1/公尺）。越深焦散越淡")]
        public MinFloatParameter causticsDepthFade = new MinFloatParameter(1.5f, 0f);

        [Tooltip("亮紋寬度（相對細胞大小）")]
        public ClampedFloatParameter causticsWidth = new ClampedFloatParameter(0.35f, 0.02f, 1f);

        [Tooltip("亮紋銳利度，越大線條越細、越集中")]
        public ClampedFloatParameter causticsSharpness = new ClampedFloatParameter(2.5f, 0.5f, 10f);

        [Header("體積光（AQ-34）")]
        [Tooltip("水中丁達爾光束強度。0 = 關閉")]
        public ClampedFloatParameter volumetricIntensity = new ClampedFloatParameter(0.015f, 0f, 3f);

        [Tooltip("沿視線的取樣次數；低解析度渲染以節省效能")]
        public ClampedIntParameter volumetricSteps = new ClampedIntParameter(8, 4, 16);

        [Tooltip("光束的水深消散係數（1/公尺）")]
        public MinFloatParameter volumetricDepthFade = new MinFloatParameter(1.2f, 0f);

        [Tooltip("雙邊上採樣時深度差的抑制強度")]
        public MinFloatParameter volumetricDepthWeight = new MinFloatParameter(12f, 0f);

        [Tooltip("水面漣漪在光束中形成明暗條紋的對比。0 = 均勻光束")]
        public ClampedFloatParameter volumetricRippleContrast = new ClampedFloatParameter(0.7f, 0f, 1f);

        [Tooltip("使用獨立預烘光紋，減少raymarch內的程序計算；關閉可對照原算法")]
        public BoolParameter volumetricBakedPattern = new BoolParameter(true);

        [Tooltip("光束條紋相對焦散細胞的放大倍數") ]
        public ClampedFloatParameter volumetricRippleScale = new ClampedFloatParameter(3f, 1f, 10f);

        [Header("水中反彈光（AQ-100）")]
        [Tooltip("底砂、水草與水體把燈光反彈回來的綜合反射率（線性）。只照亮魚（Aquarium/Fish Swim），房間不受影響")]
        public ColorParameter bounceColor = new ColorParameter(new Color(0.16f, 0.2f, 0.14f), hdr: false, showAlpha: false, showEyeDropper: false);

        [Tooltip("下方反彈光強度。0 = 關閉；魚的腹部與體側拿到最多，背部拿不到")]
        public ClampedFloatParameter bounceIntensity = new ClampedFloatParameter(0.3f, 0f, 4f);

        [Tooltip("燈具是大面積光源：光線包覆到體側的程度。0 = 點光源（體側的 N·L 接近 0 就全暗）")]
        public ClampedFloatParameter bounceWrap = new ClampedFloatParameter(0.15f, 0f, 1f);

        /// <summary>rgb 反彈色 × 強度, w 面積光包覆。Volume 關閉時全為 0。</summary>
        public Vector4 BounceParams
        {
            get
            {
                if (!enable.value) return Vector4.zero;
                var c = bounceColor.value * bounceIntensity.value;
                return new Vector4(c.r, c.g, c.b, bounceWrap.value);
            }
        }

        public Vector4 VolumetricParams => new Vector4(
            enable.value ? volumetricIntensity.value : 0f,
            volumetricSteps.value, volumetricDepthFade.value, volumetricDepthWeight.value);

        /// <summary>x 漣漪條紋對比, y 條紋尺度倍數。</summary>
        public Vector4 VolumetricParams1 => new Vector4(volumetricRippleContrast.value, volumetricRippleScale.value, volumetricBakedPattern.value ? 1f : 0f, 0f);

        public bool IsActive() => enable.value && density.value > 0f;

        /// <summary>送進 shader 的焦散參數：x 強度, y 尺度, z 速度, w 色散。Volume 關閉時強度為 0。</summary>
        public Vector4 CausticsParams0 => new Vector4(
            enable.value ? causticsIntensity.value : 0f, causticsScale.value, causticsSpeed.value, causticsDispersion.value);

        /// <summary>x 水深衰減, y 銳利度, z 亮紋寬度。</summary>
        public Vector4 CausticsParams1 => new Vector4(causticsDepthFade.value, causticsSharpness.value, causticsWidth.value, 0f);

        /// <summary>乘上濃度、夾掉負值後的吸收係數（1/公尺）。</summary>
        public Vector3 EffectiveAbsorption => Vector3.Max(Vector3.zero, absorption.value) * density.value;
    }
}

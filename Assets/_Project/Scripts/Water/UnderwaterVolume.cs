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
        public Vector3Parameter absorption = new Vector3Parameter(new Vector3(1.6f, 0.5f, 0.6f));

        [Tooltip("整體濃度倍率，同時放大吸收與散射。0 = 完全清澈")]
        public MinFloatParameter density = new MinFloatParameter(1f, 0f);

        [Tooltip("水體本身的散射色（線性、HDR）。視線越長越趨近這個顏色")]
        public ColorParameter scatterColor = new ColorParameter(new Color(0.02f, 0.07f, 0.075f), hdr: true, showAlpha: false, showEyeDropper: true);

        public bool IsActive() => enable.value && density.value > 0f;

        /// <summary>乘上濃度、夾掉負值後的吸收係數（1/公尺）。</summary>
        public Vector3 EffectiveAbsorption => Vector3.Max(Vector3.zero, absorption.value) * density.value;
    }
}

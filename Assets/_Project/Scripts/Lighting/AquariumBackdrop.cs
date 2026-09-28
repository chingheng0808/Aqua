using UnityEngine;

namespace Aquarium.Lighting
{
    public enum BackdropStyle { BacklitGradient, Black, Off }

    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(MeshRenderer))]
    public sealed class AquariumBackdrop : MonoBehaviour
    {
        [SerializeField] private BackdropStyle style;
        [ColorUsage(false, true)] [SerializeField] private Color bottomColor = new Color(0.8f, 0.9f, 1f);
        [ColorUsage(false, true)] [SerializeField] private Color topColor = new Color(0.22f, 0.42f, 0.6f);
        [Min(0f)] [SerializeField] private float brightness = 0.8f;
        [Range(0f, 1f)] [SerializeField] private float nightBrightness = 0.002f;
        [SerializeField] private AquariumDayCycle dayCycle;
        private MeshRenderer target;
        private MaterialPropertyBlock block;
        private float lightLevel = 1f;

        public BackdropStyle Style { get => style; set { style = value; Apply(); } }
        public void Configure(AquariumDayCycle cycle) { dayCycle = cycle; Apply(); }
        public void SetLightLevel(float level) { lightLevel = Mathf.Max(0f, level); Apply(); }
        private void OnEnable() => Apply();
        private void OnValidate() => Apply();

        private void Apply()
        {
            if (target == null) target = GetComponent<MeshRenderer>();
            if (target == null) return;
            target.enabled = style != BackdropStyle.Off;
            block ??= new MaterialPropertyBlock();
            target.GetPropertyBlock(block);
            var level = dayCycle != null && dayCycle.Profile != null
                ? dayCycle.Profile.Evaluate(dayCycle.Hour).Intensity : lightLevel;
            var intensity = style == BackdropStyle.BacklitGradient ? brightness * Mathf.Max(nightBrightness, level) : 0f;
            // 顏色以線性向量傳入，避免材質與 PropertyBlock 的色彩轉換差異。
            block.SetVector("_BottomColor", (Vector4)bottomColor.linear);
            block.SetVector("_TopColor", (Vector4)topColor.linear);
            block.SetFloat("_Brightness", intensity);
            target.SetPropertyBlock(block);
        }
    }
}

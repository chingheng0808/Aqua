using UnityEngine;

namespace Aquarium.Recognition
{
    /// <summary>
    /// 底床素材（AQ-154）：照片重建以 catalogId 選擇底床，套用時以 MaterialPropertyBlock 覆寫 Substrate shader 的顏色與顆粒參數，
    /// 不修改材質資產。水草泥（substrate.aquasoil.dark）的數值與既有的 TestScene_Substrate 材質相同，套用後外觀不變。
    /// </summary>
    [CreateAssetMenu(menuName = "Aquarium/Substrate Profile", fileName = "SubstrateProfile")]
    public sealed class SubstrateProfile : ScriptableObject
    {
        [SerializeField] private string displayName = "底床";
        [SerializeField] private RecognitionInfo recognition;

        [Header("外觀（Aquarium/Substrate shader）")]
        [SerializeField] private Color baseColor = new Color(0.1f, 0.075f, 0.055f);
        [SerializeField] private Color warmGrains = new Color(0.24f, 0.16f, 0.1f);
        [Range(0f, 1f)] [SerializeField] private float colorVariation = 0.45f;
        [Range(0.0015f, 0.01f)] [SerializeField] private float grainSize = 0.0032f;
        [Range(0f, 0.3f)] [SerializeField] private float brightGrains = 0.06f;
        [Range(0f, 1f)] [SerializeField] private float smoothness = 0.08f;
        [SerializeField] private Color underlayerColor = new Color(0.26f, 0.19f, 0.13f);

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int WarmGrainsId = Shader.PropertyToID("_WarmGrains");
        private static readonly int ColorVariationId = Shader.PropertyToID("_ColorVariation");
        private static readonly int GrainSizeId = Shader.PropertyToID("_GrainSize");
        private static readonly int BrightGrainsId = Shader.PropertyToID("_BrightGrains");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int UnderlayerColorId = Shader.PropertyToID("_UnderlayerColor");

        public string DisplayName => displayName;
        public RecognitionInfo Recognition => recognition;
        public string CatalogId => recognition.catalogId;
        public Color BaseColor => baseColor;

        /// <summary>把底床外觀寫進 renderer 的 MaterialPropertyBlock（保留 block 上其他屬性）。</summary>
        public void ApplyTo(Renderer renderer)
        {
            if (renderer == null) return;
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            // Substrate shader 的顏色屬性在 Linear 色彩空間由材質系統轉換；MaterialPropertyBlock.SetColor 同樣會轉換。
            block.SetColor(BaseColorId, baseColor);
            block.SetColor(WarmGrainsId, warmGrains);
            block.SetFloat(ColorVariationId, colorVariation);
            block.SetFloat(GrainSizeId, grainSize);
            block.SetFloat(BrightGrainsId, brightGrains);
            block.SetFloat(SmoothnessId, smoothness);
            block.SetColor(UnderlayerColorId, underlayerColor);
            renderer.SetPropertyBlock(block);
        }
    }
}

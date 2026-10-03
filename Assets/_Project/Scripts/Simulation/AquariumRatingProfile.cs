using UnityEngine;

namespace Aquarium.Simulation
{
    /// <summary>
    /// 水族箱評分的參數（AQ-129）。各分項 0～100，總分為加權平均；門檻都是「開始扣分」與「扣到零」兩個值。
    /// </summary>
    [CreateAssetMenu(fileName = "AquariumRatingProfile", menuName = "Aquarium/Aquarium Rating Profile")]
    public sealed class AquariumRatingProfile : ScriptableObject
    {
        [Header("總分權重")]
        [Min(0f)] public float healthWeight = 0.3f;
        [Min(0f)] public float waterWeight = 0.3f;
        [Min(0f)] public float stockingWeight = 0.15f;
        [Min(0f)] public float plantWeight = 0.15f;
        [Min(0f)] public float layoutWeight = 0.1f;

        [Header("魚隻健康")]
        [Tooltip("平均健康與最低健康的比重：最低那條也很重要，一條快死的魚不該被平均掉")]
        [Range(0f, 1f)] public float minimumHealthShare = 0.3f;

        [Header("水質清澈（x = 開始扣分、y = 扣到零）")]
        public Vector2 turbidity = new Vector2(0.1f, 0.6f);
        public Vector2 algae = new Vector2(0.2f, 0.7f);
        public Vector2 glassDirt = new Vector2(0.15f, 0.7f);
        [Tooltip("單寧是黑水缸的風格，較寬鬆")]
        public Vector2 tannin = new Vector2(0.4f, 0.95f);
        public Vector2 nutrients = new Vector2(0.3f, 0.8f);
        [Tooltip("濁度、藻類、玻璃、單寧、養分的比重")]
        public Vector4 waterShares = new Vector4(0.3f, 0.3f, 0.2f, 0.1f);
        [Range(0f, 1f)] public float nutrientShare = 0.1f;
        [Tooltip("單一項目最嚴重時最多扣掉的比例（濁度、藻類、玻璃、單寧）：一項很糟就不會被其他乾淨的項目平均掉")]
        public Vector4 waterSeverity = new Vector4(0.8f, 0.8f, 0.6f, 0.4f);
        [Range(0f, 1f)] public float nutrientSeverity = 0.4f;

        [Header("飼養負載（WaterQualityInputs.FishLoad）")]
        [Tooltip("理想負載區間：區間內滿分")]
        public Vector2 idealLoad = new Vector2(0.15f, 0.75f);
        [Tooltip("負載達到這個值時分數為零")]
        [Min(0.1f)] public float overload = 1.3f;

        [Header("水草覆蓋")]
        [Tooltip("覆蓋（株數／承載株數）達到這個值時覆蓋分滿分")]
        [Range(0.05f, 1f)] public float idealCover = 0.6f;
        [Tooltip("水草種類數達到這個值時種類分滿分")]
        [Min(1)] public int idealPlantSpecies = 3;
        [Range(0f, 1f)] public float plantSpeciesShare = 0.25f;

        [Header("造景多樣性")]
        [Tooltip("造景物件數達到這個值時滿分")]
        [Min(1)] public int idealHardscapeCount = 4;
        [Tooltip("石頭與沉木兩種材質都有時滿分")]
        [Min(1)] public int idealHardscapeKinds = 2;
        [Tooltip("物件數、材質種類、水草種類的比重")]
        public Vector3 layoutShares = new Vector3(0.4f, 0.3f, 0.3f);
    }
}

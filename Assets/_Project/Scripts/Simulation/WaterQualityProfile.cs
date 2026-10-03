using UnityEngine;

namespace Aquarium.Simulation
{
    /// <summary>
    /// 簡化水質模型的參數（AQ-110）。速率都以「每遊戲小時」計；目的在驅動畫面，不追求化學上的精確。
    /// 平衡目標（AQ-117）：有過濾器、每週換水與刷玻璃的缸一直保持清澈；
    /// 不維護（沒有過濾器、不換水）的缸即使水草茂密，三天左右開始偏綠、一週明顯變綠，兩週玻璃長滿藻斑；
    /// 關鍵是養分：過濾器與換水把養分壓在藻類的門檻之下，不換水時養分慢慢累積。
    /// </summary>
    [CreateAssetMenu(fileName = "WaterQualityProfile", menuName = "Aquarium/Water Quality Profile")]
    public sealed class WaterQualityProfile : ScriptableObject
    {
        [Header("積分")]
        [Tooltip("固定步長（遊戲小時）；加速時同一幀內細分成多步，結果與幀率無關")]
        [Range(0.05f, 1f)] public float stepHours = 0.25f;

        [Header("生物負荷")]
        [Tooltip("一條「標準魚」的體長（公尺）；魚的負荷以體長相對於它計算")]
        [Min(0.01f)] public float referenceBodyLength = 0.04f;
        [Tooltip("缸的承載量：多少條標準魚時負荷為 1")]
        [Min(1f)] public float capacity = 40f;
        [Tooltip("水草株數達到這個值時覆蓋為 1（吸收養分、與藻類競爭）")]
        [Min(1f)] public float plantCapacity = 1000f;

        [Header("養分（隱藏的中間量）")]
        [Tooltip("負荷為 1 時每小時產生的養分")]
        public float wasteRate = 0.006f;
        [Tooltip("水草覆蓋為 1 時每小時吸收的養分比例")]
        public float plantUptake = 0.004f;
        [Tooltip("藻類為 1 時每小時吸收的養分比例")]
        public float algaeUptake = 0.02f;
        [Tooltip("過濾為 1 時每小時移除的養分比例")]
        public float filterExport = 0.015f;
        [Tooltip("自然分解（每小時比例）")]
        public float nutrientDecay = 0.0005f;

        [Header("藻類")]
        [Tooltip("光照與養分都為 1 時每小時的成長率")]
        public float algaeGrowth = 0.1f;
        [Tooltip("養分低於這個值時藻類不長（有過濾、定期換水的缸保持在這之下）")]
        [Range(0f, 0.9f)] public float algaeNutrientThreshold = 0.14f;
        [Tooltip("自然死亡（每小時比例）")]
        public float algaeDecay = 0.004f;
        [Tooltip("水草覆蓋為 1 時對藻類的抑制（每小時比例）")]
        public float plantCompetition = 0.003f;

        [Header("濁度")]
        [Tooltip("負荷為 1 時每小時揚起的懸浮物")]
        public float dustRate = 0.002f;
        [Tooltip("自然沉降（每小時比例）")]
        public float settleRate = 0.01f;
        [Tooltip("過濾為 1 時每小時濾除的比例")]
        public float filterClearing = 0.06f;

        [Header("單寧")]
        [Tooltip("每件沉木每小時釋出的單寧")]
        public float tanninLeach = 0.0008f;
        [Tooltip("自然分解（每小時比例）")]
        public float tanninDecay = 0.001f;
        [Tooltip("過濾為 1 時每小時移除的比例")]
        public float tanninFilter = 0.001f;
        [Tooltip("活性碳作用中每小時吸附的比例（AQ-115）")]
        public float carbonAdsorption = 0.03f;

        [Header("玻璃髒污")]
        [Tooltip("光照為 1 時玻璃每小時長出的薄膜（即使水很乾淨也會慢慢變髒）")]
        public float glassFilm = 0.00025f;
        [Tooltip("藻類超過門檻的部分附著到玻璃：門檻（乾淨的缸本來就有少量藻類）與藻類為 1 時每小時的量")]
        public Vector2 glassAlgae = new Vector2(0.1f, 0.009f);

        [Header("餵食")]
        [Tooltip("一份飼料剛好餵飽一天；超過食量的部分腐敗成濁度與養分")]
        public float leftoverTurbidity = 0.25f;
        public float leftoverNutrients = 0.15f;
        [Tooltip("吃下的飼料最後變成的養分（每份）")]
        public float eatenNutrients = 0.01f;
        [Tooltip("多久沒吃開始影響健康（小時）")]
        [Min(0f)] public float hungerGrace = 36f;
        [Tooltip("從開始挨餓到飢餓壓力最大的時間（小時）")]
        [Min(1f)] public float hungerRamp = 72f;

        [Header("魚的健康")]
        [Tooltip("濁度超過這個值開始造成壓力，以及每超過 1 的壓力")]
        public Vector2 turbidityStress = new Vector2(0.25f, 1.2f);
        [Tooltip("藻類超過這個值開始造成壓力（夜間缺氧），以及每超過 1 的壓力")]
        public Vector2 algaeStress = new Vector2(0.4f, 1f);
        [Tooltip("養分超過這個值開始造成壓力（氨、亞硝酸），以及每超過 1 的壓力")]
        public Vector2 nutrientStress = new Vector2(0.5f, 1.2f);
        [Tooltip("飢餓壓力的上限")]
        [Range(0f, 1f)] public float hungerStress = 0.8f;
        [Tooltip("打氣讓健康的目標值提高多少")]
        [Range(0f, 0.3f)] public float aerationBonus = 0.1f;
        [Tooltip("個體差異：健康目標值 ± 這個值的一半")]
        [Range(0f, 0.3f)] public float hardinessSpread = 0.1f;
        [Tooltip("健康往目標值下降的速率（每小時比例）")]
        public float healthDecline = 0.02f;
        [Tooltip("健康往目標值恢復的速率（每小時比例）")]
        public float healthRecovery = 0.01f;

        [Header("死亡（AQ-122）")]
        [Tooltip("健康低於這個值就開始累計瀕死時間；回到門檻以上時歸零")]
        [Range(0f, 0.5f)] public float deathHealth = 0.05f;
        [Tooltip("健康持續低於門檻多少遊戲小時後死亡")]
        [Min(0.25f)] public float deathHours = 24f;
        [Tooltip("死魚留在缸中多少遊戲小時後移除")]
        [Min(0f)] public float corpseHours = 6f;
        [Tooltip("死魚至少在畫面上停留的實際秒數（時間加速時也看得到翻肚、沉底）")]
        [Min(0f)] public float minCorpseSeconds = 20f;
        [Tooltip("每條死魚每小時增加的養分（腐敗）")]
        [Min(0f)] public float corpseNutrients = 0.01f;
    }
}

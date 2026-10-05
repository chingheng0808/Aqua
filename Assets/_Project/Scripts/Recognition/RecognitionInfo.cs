using System;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Aquarium.Recognition
{
    /// <summary>
    /// 照片重建（階段 9）推定位置時使用的預設圖層（AQ-154）。
    /// z 範圍（0 = 前，1 = 後）由草稿轉換器決定：前 0.05–0.30、中 0.30–0.65、中後 0.40–0.80、後 0.65–0.95，附生跟隨宿主。
    /// </summary>
    public enum RecognitionLayer
    {
        Mid,
        Front,
        MidBack,
        Back,
        Host,
    }

    /// <summary>辨識目錄的項目種類，也是 catalogId 的第一段。</summary>
    public enum RecognitionKind
    {
        Fish,
        Plant,
        Hardscape,
        Substrate,
    }

    /// <summary>
    /// 物種與素材的辨識資料（AQ-154），由 Build Content 依規格表寫入 FishProfile／PlantProfile／HardscapeProfile。
    /// catalogId 是 Unity 與辨識服務共用、發布後不變的識別碼（與商品 id 相同）；同一種造景材料的所有變體共用一個 catalogId。
    /// </summary>
    [Serializable]
    public struct RecognitionInfo
    {
        [Tooltip("發布後不可更改的識別碼，例如 fish.neon_tetra；與商品 id 相同")]
        public string catalogId;
        [Tooltip("類群，例如 fish.tetra.small；辨識不到確切物種時以同類群的通用項目替代")]
        public string taxonGroup;
        [Tooltip("給辨識模型看的簡短英文外觀描述（顏色、體型、葉形）")]
        [TextArea(2, 4)] public string description;
        [Tooltip("照片重建推定位置時的預設圖層")]
        public RecognitionLayer layer;

        public bool IsSet => !string.IsNullOrEmpty(catalogId);

        // 小寫英數與底線組成的段落，以「.」分隔，第一段是種類。
        private static readonly Regex IdPattern = new Regex(@"^(fish|plant|hardscape|substrate)(\.[a-z0-9_]+)+$", RegexOptions.CultureInvariant);

        /// <summary>catalogId 的格式：種類.名稱[.名稱…]，只有小寫英數與底線。</summary>
        public static bool IsValidId(string id) => !string.IsNullOrEmpty(id) && IdPattern.IsMatch(id);

        /// <summary>依 catalogId 的第一段判斷種類。</summary>
        public static bool TryGetKind(string id, out RecognitionKind kind)
        {
            kind = RecognitionKind.Fish;
            if (string.IsNullOrEmpty(id)) return false;
            var dot = id.IndexOf('.');
            switch (dot < 0 ? id : id.Substring(0, dot))
            {
                case "fish": kind = RecognitionKind.Fish; return true;
                case "plant": kind = RecognitionKind.Plant; return true;
                case "hardscape": kind = RecognitionKind.Hardscape; return true;
                case "substrate": kind = RecognitionKind.Substrate; return true;
                default: return false;
            }
        }

        /// <summary>匯出與服務端使用的圖層字串。</summary>
        public static string LayerName(RecognitionLayer layer) => layer switch
        {
            RecognitionLayer.Front => "front",
            RecognitionLayer.MidBack => "midBack",
            RecognitionLayer.Back => "back",
            RecognitionLayer.Host => "host",
            _ => "mid",
        };
    }
}

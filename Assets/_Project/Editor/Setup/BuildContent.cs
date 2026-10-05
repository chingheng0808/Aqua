using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 內容擴充管線（AQ-137）：依序執行所有內容產生器，最後做目錄完整性驗證。
    ///
    /// 新增一種水草：在 <see cref="BuildPlantSpecies.Catalog"/> 加一列（Profile 作者值、網格族、調色盤順序與商品）；
    /// 新增一種魚：在 <see cref="BuildFishSpecies.Catalog"/> 加一列（游泳、外觀、飼養建議與商品；外部模型放到 Art/Models/Fish/ 並執行 Import Fish Models）。
    /// 之後執行這個選單，商店目錄、造景調色盤與圖鑑都會帶到新內容，不需要手改其他地方。
    /// 每個產生器都覆寫既有資產並保留 GUID，重跑結果一致。
    /// </summary>
    public static class BuildContent
    {
        [MenuItem("Aquarium/Setup/Build Content")]
        public static void Run()
        {
            BuildPlantSpecies.Run();
            BuildFishSpecies.Run();
            BuildAquascapeAssets.Run();
            BuildShopCatalog.Run();
            // 照片重建的辨識目錄（AQ-154）：讀上面各規格表寫進 Profile 的 catalogId，並匯出給辨識服務。
            Recognition.BuildRecognitionCatalog.Run();
            AssetDatabase.SaveAssets();
            Debug.Log("[AQ-137] 內容產生完成：水草、魚種、造景調色盤、商店目錄、辨識目錄；接著執行目錄完整性驗證。");
            ValidateContentCatalog.Run();
            Recognition.ValidateRecognitionCatalog.Run();
        }
    }
}

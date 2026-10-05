using Aquarium.Editor.Recognition;
using Aquarium.Reconstruction;
using Aquarium.Recognition;
using Aquarium.Shop;
using Aquarium.Simulation;
using UnityEditor;

namespace Aquarium.Editor.Reconstruction
{
    /// <summary>Editor 驗證與匯入用的驗證脈絡：辨識目錄、商店目錄與預設水質參數。</summary>
    internal static class SceneDescriptionContext
    {
        internal const string ExamplesFolder = "Assets/_Project/Data/SceneDescriptions/Examples";

        public static SceneValidationContext Load() => new SceneValidationContext
        {
            Catalog = AssetDatabase.LoadAssetAtPath<RecognitionCatalog>(BuildRecognitionCatalog.CatalogPath),
            Shop = AssetDatabase.LoadAssetAtPath<ShopCatalog>("Assets/_Project/Data/Shop/ShopCatalog.asset"),
            Water = AssetDatabase.LoadAssetAtPath<WaterQualityProfile>("Assets/_Project/Data/Simulation/WaterQuality_Default.asset"),
        };
    }
}

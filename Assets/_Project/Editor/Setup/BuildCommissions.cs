using System.Collections.Generic;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 首批委託（AQ-128）：產生／覆寫 Data/Commissions/ 下的 CommissionDefinition 與 CommissionCatalog。
    /// 委託 id 是存檔的對應鍵，發布後不要改；覆寫既有資產並保留 GUID，重跑結果一致。
    /// </summary>
    public static class BuildCommissions
    {
        internal const string DataFolder = "Assets/_Project/Data/Commissions";
        internal const string CatalogPath = DataFolder + "/CommissionCatalog.asset";

        [MenuItem("Aquarium/Setup/Build Commissions")]
        public static void Run()
        {
            System.IO.Directory.CreateDirectory(DataFolder);
            AssetDatabase.Refresh();
            var neon = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_NeonTetra.asset");
            var rotala = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.RotalaPath);
            if (neon == null || rotala == null)
            {
                Debug.LogError("[AQ-128] 請先執行 Build Fish Species 與 Build Plant Species。");
                return;
            }
            var items = new List<CommissionDefinition>
            {
                Save("FirstWaterChange", c => c.Configure("commission.first_water_change", "第一次換水",
                    "定期換水能帶走累積的養分與濁度。從維護面板換一次水。", CommissionKind.Maintenance, 100,
                    amount: 1, maintenanceAction: "water")),
                Save("ClearWater", c => c.Configure("commission.clear_water", "清澈的水",
                    "讓水質分數維持在 85 分以上一整天（24 遊戲小時）。", CommissionKind.KeepWaterScore, 300,
                    scoreThreshold: 85f, hours: 24f)),
                Save("HealthyFish", c => c.Configure("commission.healthy_fish", "健康的魚",
                    "讓魚的健康分數維持在 90 分以上兩天（48 遊戲小時）。", CommissionKind.KeepHealthScore, 400,
                    scoreThreshold: 90f, hours: 48f)),
                Save("NeonSchool", c => c.Configure("commission.neon_school", "壯觀的燈科魚群",
                    "七天內讓缸中的燈科魚達到 20 條。", CommissionKind.SchoolSize, 450,
                    amount: 20, fishProfile: neon, deadline: 168f)),
                Save("RotalaPatch", c => c.Configure("commission.rotala_patch", "紅蝴蝶草叢",
                    "在中景種出一片紅蝴蝶：缸中達到 120 株。", CommissionKind.PlantCount, 250,
                    amount: 120, plantProfile: rotala)),
                Save("ShowcaseTank", c => c.Configure("commission.showcase_tank", "展示級水族箱",
                    "讓水族箱總分維持在 90 分以上三天（72 遊戲小時）。", CommissionKind.KeepTotalScore, 800,
                    scoreThreshold: 90f, hours: 72f)),
            };
            var catalog = AssetDatabase.LoadAssetAtPath<CommissionCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<CommissionCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            catalog.SetCommissions(items);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            Debug.Log($"[AQ-128] Build Commissions：{items.Count} 個委託，目錄 {CatalogPath}");
        }

        private static CommissionDefinition Save(string name, System.Action<CommissionDefinition> configure)
        {
            var path = $"{DataFolder}/Commission_{name}.asset";
            var commission = AssetDatabase.LoadAssetAtPath<CommissionDefinition>(path);
            if (commission == null)
            {
                commission = ScriptableObject.CreateInstance<CommissionDefinition>();
                configure(commission);
                AssetDatabase.CreateAsset(commission, path);
            }
            else configure(commission);
            EditorUtility.SetDirty(commission);
            return commission;
        }
    }
}

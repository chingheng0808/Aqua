using System;
using System.Collections.Generic;
using System.IO;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Recognition;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Recognition
{
    /// <summary>
    /// 辨識目錄的驗證（AQ-154），不更動資產：
    /// catalogId 唯一且格式正確、商品的素材都有 catalogId、有 catalogId 的 Profile 都列在目錄中、通用項目的替代素材存在且種類相同、
    /// 商品 id 與素材的 catalogId 一致、匯出的 JSON 與 SUPPORTED.md 和資產一致。
    /// </summary>
    public static class ValidateRecognitionCatalog
    {
        [MenuItem("Aquarium/Validation/Validate Recognition Catalog")]
        public static void Run()
        {
            var errors = new List<string>();
            var catalog = AssetDatabase.LoadAssetAtPath<RecognitionCatalog>(BuildRecognitionCatalog.CatalogPath);
            if (catalog == null)
            {
                Debug.LogError($"[AQ-154] 找不到 {BuildRecognitionCatalog.CatalogPath}，請先執行 Aquarium/Setup/Build Content");
                return;
            }
            if (!System.Text.RegularExpressions.Regex.IsMatch(catalog.CatalogVersion ?? "", @"^\d{4}\.\d{2}\.\d+$"))
                errors.Add($"目錄版本格式錯誤：{catalog.CatalogVersion}");

            var ids = new HashSet<string>(StringComparer.Ordinal);
            int concrete = 0, generic = 0;
            foreach (var e in catalog.Entries)
            {
                if (!RecognitionInfo.IsValidId(e.catalogId)) { errors.Add($"catalogId 格式錯誤：「{e.catalogId}」"); continue; }
                if (!ids.Add(e.catalogId)) errors.Add($"catalogId 重複：{e.catalogId}");
                if (!RecognitionInfo.TryGetKind(e.catalogId, out var kind) || kind != e.kind) errors.Add($"{e.catalogId}：種類 {e.kind} 與 id 前綴不符");
                if (string.IsNullOrWhiteSpace(e.displayName)) errors.Add($"{e.catalogId}：沒有顯示名稱");
                if (string.IsNullOrWhiteSpace(e.taxonGroup) || !e.catalogId.StartsWith(e.kind.ToString().ToLowerInvariant() + ".") ||
                    !e.taxonGroup.StartsWith(e.kind.ToString().ToLowerInvariant() + "."))
                    errors.Add($"{e.catalogId}：類群「{e.taxonGroup}」缺少或與種類不符");
                if (string.IsNullOrWhiteSpace(e.description) || e.description.Length < 20) errors.Add($"{e.catalogId}：外觀描述太短");
                else foreach (var c in e.description) if (c > 127) { errors.Add($"{e.catalogId}：外觀描述必須是英文（ASCII）"); break; }

                if (e.generic)
                {
                    generic++;
                    if (!e.catalogId.EndsWith(".generic")) errors.Add($"{e.catalogId}：通用項目的 id 應以 .generic 結尾");
                    if (e.profiles.Length != 0) errors.Add($"{e.catalogId}：通用項目不應有自己的素材");
                    if (string.IsNullOrWhiteSpace(e.standInReason)) errors.Add($"{e.catalogId}：通用項目缺少替代理由");
                    if (!catalog.TryGet(e.standInId, out var standIn)) errors.Add($"{e.catalogId}：替代素材 {e.standInId} 不在目錄中");
                    else if (standIn.generic || standIn.kind != e.kind) errors.Add($"{e.catalogId}：替代素材 {e.standInId} 必須是同種類的具體項目");
                    else if (!catalog.TryResolve(e.catalogId, out var resolved, out var substituted) || !substituted || resolved != standIn)
                        errors.Add($"{e.catalogId}：TryResolve 沒有解析到替代素材");
                }
                else
                {
                    concrete++;
                    if (e.catalogId.EndsWith(".generic")) errors.Add($"{e.catalogId}：具體項目不應以 .generic 結尾");
                    if (e.profiles.Length == 0) errors.Add($"{e.catalogId}：沒有素材");
                    foreach (var profile in e.profiles)
                    {
                        var info = RecognitionOf(profile, out var profileKind);
                        if (profile == null || info == null) errors.Add($"{e.catalogId}：素材遺失或種類錯誤");
                        else if (info.Value.catalogId != e.catalogId || profileKind != e.kind) errors.Add($"{e.catalogId}：素材 {profile.name} 的 catalogId 是「{info.Value.catalogId}」");
                    }
                    if (!catalog.TryResolve(e.catalogId, out var self, out var sub) || sub || self != e) errors.Add($"{e.catalogId}：TryResolve 應解析為自己");
                }
            }

            // 專案中的所有 Profile 都要有 catalogId 並列在目錄中（Packages/ 下的資產除外）。
            var profileCount = 0;
            var unlisted = new List<string>();
            foreach (var type in new[] { typeof(FishProfile), typeof(PlantProfile), typeof(HardscapeProfile), typeof(SubstrateProfile) })
                foreach (var guid in AssetDatabase.FindAssets("t:" + type.Name))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!path.StartsWith("Assets/_Project/Data/")) continue;
                    var profile = AssetDatabase.LoadAssetAtPath(path, type);
                    profileCount++;
                    var info = RecognitionOf(profile, out _);
                    // 沒有 catalogId 的是開發與測試用素材（FishProfile_Default、Test_*）；商品的素材另由下方的商品檢查要求 catalogId。
                    if (info == null || !info.Value.IsSet) { unlisted.Add(Path.GetFileNameWithoutExtension(path)); continue; }
                    if (!catalog.TryGet(info.Value.catalogId, out var entry) || Array.IndexOf(entry.profiles, profile) < 0)
                        errors.Add($"{path}：catalogId {info.Value.catalogId} 沒有在目錄中列出這個素材");
                }

            // 商品 id 是存檔的對應鍵，catalogId 必須與之相同，讓匯入的內容可以計入庫存。
            var shop = AssetDatabase.LoadAssetAtPath<ShopCatalog>("Assets/_Project/Data/Shop/ShopCatalog.asset");
            var products = 0;
            if (shop == null) errors.Add("找不到商店目錄 Data/Shop/ShopCatalog.asset");
            else
                foreach (var product in shop.Products)
                {
                    var linked = new List<Object>();
                    if (product.Fish != null) linked.Add(product.Fish);
                    if (product.Plant != null) linked.Add(product.Plant);
                    linked.AddRange(product.HardscapeVariants);
                    foreach (var profile in linked)
                    {
                        products++;
                        var info = RecognitionOf(profile, out _);
                        if (info == null || info.Value.catalogId != product.Id) errors.Add($"商品 {product.Id} 的素材 {profile.name} 的 catalogId 是「{info?.catalogId}」");
                    }
                }

            // 匯出檔要與資產一致（內容由同一個函式產生）。
            var jsonPath = Path.Combine(BuildRecognitionCatalog.ExportFolder, $"catalog-{catalog.CatalogVersion}.json");
            if (!File.Exists(jsonPath) || File.ReadAllText(jsonPath) != BuildRecognitionCatalog.ExportJson(catalog))
                errors.Add($"匯出的 JSON 與目錄不一致或不存在，請執行 Aquarium/Recognition/Export Recognition Catalog：{jsonPath}");
            if (!File.Exists(BuildRecognitionCatalog.SupportedPath) || File.ReadAllText(BuildRecognitionCatalog.SupportedPath) != BuildRecognitionCatalog.SupportedMarkdown(catalog))
                errors.Add($"SUPPORTED.md 與目錄不一致或不存在：{BuildRecognitionCatalog.SupportedPath}");
            else
            {
                var markdown = File.ReadAllText(BuildRecognitionCatalog.SupportedPath);
                foreach (var e in catalog.Entries)
                    if (!markdown.Contains("`" + e.catalogId + "`")) errors.Add($"SUPPORTED.md 沒有列出 {e.catalogId}");
            }

            // 匯出 JSON 可以讀回，項目數相同。
            if (File.Exists(jsonPath))
            {
                var text = File.ReadAllText(jsonPath);
                var count = 0;
                for (var i = text.IndexOf("\"catalogId\"", StringComparison.Ordinal); i >= 0; i = text.IndexOf("\"catalogId\"", i + 1, StringComparison.Ordinal)) count++;
                if (count != catalog.Entries.Count) errors.Add($"匯出 JSON 的項目數 {count} 與目錄 {catalog.Entries.Count} 不同");
            }

            if (errors.Count > 0)
            {
                Debug.LogError($"[AQ-154] 辨識目錄驗證失敗（{errors.Count} 項）：\n" + string.Join("\n", errors));
                return;
            }
            Debug.Log($"[AQ-154] 辨識目錄驗證通過：版本 {catalog.CatalogVersion}，具體項目 {concrete}、類群通用項目 {generic}；" +
                      $"專案中 {profileCount - unlisted.Count} 個有 catalogId 的 Profile 都列在目錄中（未列入的測試素材：{(unlisted.Count == 0 ? "無" : string.Join("、", unlisted))}）；{products} 個商品素材的 catalogId 與商品 id 一致；匯出的 JSON 與 SUPPORTED.md 與資產一致");
        }

        private static RecognitionInfo? RecognitionOf(Object profile, out RecognitionKind kind)
        {
            kind = RecognitionKind.Fish;
            switch (profile)
            {
                case FishProfile fish: kind = RecognitionKind.Fish; return fish.Recognition;
                case PlantProfile plant: kind = RecognitionKind.Plant; return plant.Recognition;
                case HardscapeProfile hardscape: kind = RecognitionKind.Hardscape; return hardscape.Recognition;
                case SubstrateProfile substrate: kind = RecognitionKind.Substrate; return substrate.Recognition;
                default: return null;
            }
        }
    }
}

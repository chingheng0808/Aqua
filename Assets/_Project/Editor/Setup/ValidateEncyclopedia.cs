using System;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Shop;
using Aquarium.Simulation;
using Aquarium.Tank;
using Aquarium.Viewing;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 生物圖鑑（AQ-136）的驗證：在暫時的缸中檢查項目由商店目錄產生（3 種魚、4 種水草與設備）；新缸全部未發現；
    /// 買魚放入、種草、安裝設備、拍到魚時各自解鎖；飼養時數依遊戲時間累計，滿 24 小時或拍過一次解鎖詳細資料；
    /// 存檔讀回後狀態一致；舊版存檔依缸中內容重新發現（不提示）。不動到場景、資產與玩家的存檔。
    /// </summary>
    public static class ValidateEncyclopedia
    {
        [MenuItem("Aquarium/Validation/Validate Encyclopedia")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行圖鑑驗證。");
                return;
            }
            GameObject root = null;
            WaterQualityProfile qualityProfile = null;
            try
            {
                var catalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
                var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath);
                var rotala = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.RotalaPath);
                Require(catalog != null && economy != null && rotala != null, "請先執行 Build Shop Catalog 與 Build Plant Species");

                root = new GameObject("__AQ136Validation") { hideFlags = HideFlags.HideAndDontSave };
                root.transform.position = new Vector3(1300f, 50f, 1300f);
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                var school = root.AddComponent<FishSchool>();
                school.Configure(bounds);
                var spawner = root.AddComponent<FishSpawner>();
                spawner.Configure(school, AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath),
                    AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath));
                var game = root.AddComponent<AquariumGame>();
                game.Configure(catalog, economy, spawner);
                game.Inventory.Clear();
                game.Wallet.Set(10000);
                var plants = new GameObject("Plants").AddComponent<PlantField>();
                plants.transform.SetParent(root.transform, false);
                qualityProfile = ScriptableObject.CreateInstance<WaterQualityProfile>();
                var quality = root.AddComponent<WaterQuality>();
                quality.Configure(qualityProfile, null, null, school, plants, null);
                game.SetQuality(quality);
                var album = root.AddComponent<PhotoAlbum>();
                album.Configure(null, game, quality, null, null, null);
                var book = root.AddComponent<Encyclopedia>();
                book.Configure(game, quality, school, plants, album);
                book.Bind();
                var notices = new System.Collections.Generic.List<string>();
                game.Notice += notices.Add;

                // 1. 項目由目錄產生。
                int fishEntries = 0, plantEntries = 0, equipmentEntries = 0;
                foreach (var product in book.Entries)
                {
                    if (product.Category == ProductCategory.Livestock) fishEntries++;
                    else if (product.Category == ProductCategory.Plant) plantEntries++;
                    else equipmentEntries++;
                }
                int fishProducts = 0, plantProducts = 0;
                foreach (var product in catalog.Products)
                {
                    if (product.Category == ProductCategory.Livestock) fishProducts++;
                    else if (product.Category == ProductCategory.Plant) plantProducts++;
                }
                Require(fishEntries == fishProducts && plantEntries == plantProducts && fishEntries >= 3 && plantEntries >= 4 && equipmentEntries > 0,
                    $"圖鑑項目數量不正確（魚 {fishEntries}、水草 {plantEntries}、設備 {equipmentEntries}）");

                // 2. 新缸：全部未發現。
                book.Refresh();
                Require(book.DiscoveredCount == 0, "空缸的圖鑑應全部未發現");
                catalog.TryGet("fish.neon_tetra", out var neon);
                catalog.TryGet("fish.guppy", out var guppy);
                catalog.TryGet("fish.corydoras", out var cory);
                catalog.TryGet("plant.rotala", out var rotalaProduct);
                ProductDefinition filter = null;
                foreach (var product in book.Entries) if (product.Category == ProductCategory.Equipment && product.Id.Contains("filter") && filter == null) filter = product;
                Require(EncyclopediaUI.UnlockHint(neon).Contains("尚未發現"), "未發現項目應顯示解鎖提示");

                // 3. 放入、種植、安裝時解鎖。
                Require(game.Purchase(neon).Succeeded, "買燈科魚失敗");
                plants.Add(rotala, 0, root.transform.position, 0f, 1f, 0.5f);
                Require(game.Purchase(filter).Succeeded, "買過濾器失敗");
                book.Refresh();
                Require(book.IsDiscovered(neon) && book.IsDiscovered(rotalaProduct) && book.IsDiscovered(filter) && !book.IsDiscovered(guppy) && !book.IsDiscovered(cory),
                    "放入、種植、安裝的項目應解鎖，其他維持未發現");
                Require(notices.Exists(n => n.Contains("燈科魚")), "新發現時應提示");
                Require(book.IsStudied(filter) && !book.IsStudied(neon), "設備發現即解鎖詳細資料，魚需要飼養一段時間");

                // 4. 飼養時數與詳細資料。
                for (var i = 0; i < 48; i++)
                {
                    quality.AdvanceHours(0.25f);
                    book.Refresh();
                }
                Require(Math.Abs(book.StateOf(neon).keptHours - 12.0) < 1e-6 && !book.IsStudied(neon), $"飼養 12 小時（實際 {book.StateOf(neon).keptHours:F2}）不應解鎖詳細資料");
                for (var i = 0; i < 48; i++)
                {
                    quality.AdvanceHours(0.25f);
                    book.Refresh();
                }
                Require(book.IsStudied(neon) && book.IsStudied(rotalaProduct) && notices.Exists(n => n.Contains("詳細資料")), "飼養滿 24 小時應解鎖詳細資料並提示");
                Require(EncyclopediaUI.Detail(neon).Contains("建議 8 條") && EncyclopediaUI.Detail(rotalaProduct).Contains("插枝"), "詳細資料應取自 FishProfile／PlantProfile");
                Require(book.StateOf(guppy).keptHours == 0.0, "不在缸中的項目不應累計時數");

                // 5. 拍到鼠魚：發現並解鎖詳細資料。
                album.Register("unused.png", string.Empty, new PhotoContext { mode = ViewMode.Macro, targetSpecies = cory.Fish.name, hour = 12f });
                Require(book.IsDiscovered(cory) && book.StateOf(cory).photos == 1 && book.IsStudied(cory), "拍到的魚應解鎖並記錄拍攝次數");

                // 6. 存檔讀回。
                var save = root.AddComponent<GameSave>();
                save.Configure(game, quality, null, null, null, null);
                save.SetEncyclopedia(book);
                var json = JsonUtility.ToJson(save.Capture());
                var data = JsonUtility.FromJson<GameSaveData>(json);
                Require(data.version == GameSaveData.CurrentVersion && data.encyclopedia.Count == 4, $"存檔應包含 4 個已發現項目（實際 {data.encyclopedia.Count}）");
                book.Restore(null);
                Require(book.DiscoveredCount == 0, "清除後應從頭開始");
                book.Restore(data.encyclopedia);
                Require(book.DiscoveredCount == 4 && Math.Abs(book.StateOf(neon).keptHours - 24.0) < 1e-6 && book.StateOf(cory).photos == 1 && book.IsStudied(neon),
                    "讀回的發現狀態與統計不一致");

                // 7. 舊版存檔：依缸中內容重新發現，不提示；只拍過的魚不會出現。
                var legacy = JsonUtility.FromJson<GameSaveData>(json.Replace("\"encyclopedia\"", "\"unusedEncyclopedia\""));
                Require(legacy.encyclopedia.Count == 0, "舊版存檔應讀成空的圖鑑");
                book.Restore(legacy.encyclopedia);
                notices.Clear();
                book.Refresh();
                Require(book.IsDiscovered(neon) && book.IsDiscovered(rotalaProduct) && book.IsDiscovered(filter) && !book.IsDiscovered(cory) && notices.Count == 0,
                    "舊版存檔應依缸中內容重新發現且不提示");

                Debug.Log($"[AQ-136] 圖鑑驗證通過：項目由商店目錄產生（魚 {fishEntries}、水草 {plantEntries}、設備 {equipmentEntries}）；新缸全部未發現；買魚、種草、安裝設備各自解鎖並提示；" +
                          "飼養時數依遊戲時間累計，12 小時未解鎖、24 小時解鎖詳細資料（取自 FishProfile／PlantProfile）；拍到鼠魚即發現並記錄拍攝次數；" +
                          "存檔讀回狀態一致；舊版存檔依缸中內容重新發現且不提示");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                if (root != null)
                {
                    var temporarySchool = root.GetComponent<FishSchool>();
                    if (temporarySchool != null) temporarySchool.ReleaseBuffers();
                    Object.DestroyImmediate(root);
                }
                if (qualityProfile != null) Object.DestroyImmediate(qualityProfile);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-136] " + message);
        }
    }
}

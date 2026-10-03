using System;
using System.Collections.Generic;
using Aquarium.Aquascape;
using Aquarium.Plants;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 水草修剪與繁殖（AQ-133）的驗證：在暫時的缸中以造景操作修剪接近成株的水草，檢查修剪後的高度、
    /// 有莖草的插枝與草皮的分株加進庫存、不繁殖的物種與還沒長成的水草不受影響；復原與重做多次後庫存不會重複增加；
    /// 插枝可以重新種植（受庫存限制）；修剪後的生長進度存進造景資料並讀回一致。不動到場景、資產與玩家的存檔。
    /// </summary>
    public static class ValidatePlantTrimming
    {
        [MenuItem("Aquarium/Validation/Validate Plant Trimming")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行水草修剪驗證。");
                return;
            }
            GameObject root = null;
            try
            {
                var rotala = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.RotalaPath);
                var carpet = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.EleocharisPath);
                var vallisneria = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.VallisneriaPath);
                var moss = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.JavaMossPath);
                var shopCatalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
                var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath);
                var catalog = AssetDatabase.LoadAssetAtPath<AquascapeCatalog>(BuildAquascapeAssets.CatalogPath);
                Require(rotala != null && carpet != null && vallisneria != null && moss != null && shopCatalog != null && economy != null && catalog != null,
                    "請先執行 Build Plant Species、Build Shop Catalog 與 Build Aquascape Assets");
                Require(rotala.Propagation == PlantPropagation.Cuttings && carpet.Propagation == PlantPropagation.Division &&
                        vallisneria.YieldPerTrim == 0 && moss.YieldPerTrim == 0, "物種的繁殖方式不正確，請重新執行 Build Plant Species");

                // 暫時的缸：水草、造景操作、復原紀錄與商店庫存。
                root = new GameObject("__AQ133Validation") { hideFlags = HideFlags.HideAndDontSave };
                root.transform.position = new Vector3(1200f, 50f, 1200f);
                var field = new GameObject("Plants").AddComponent<PlantField>();
                field.transform.SetParent(root.transform, false);
                var operations = root.AddComponent<AquascapeOperations>();
                operations.Configure(null, root.transform, field);
                var history = root.AddComponent<AquascapeHistory>();
                history.Configure(null, operations);
                history.Bind();
                var game = root.AddComponent<AquariumGame>();
                game.Configure(shopCatalog, economy);
                var stock = root.AddComponent<AquascapeStock>();
                stock.Configure(game, null, operations);
                stock.Bind();
                string Id(PlantProfile profile) => stock.ProductOf(profile).Id;
                game.Inventory.SetCount(Id(rotala), 8);
                game.Inventory.SetCount(Id(carpet), 4);
                game.Inventory.SetCount(Id(vallisneria), 2);

                var origin = root.transform.position;
                field.NewPlantImmaturity = 0f;
                for (var i = 0; i < 5; i++) operations.AddPlant(rotala, 0, origin + new Vector3(i * 0.03f, 0f, 0f), 0f, 1f, 0.5f);
                field.NewPlantImmaturity = 0.6f;
                for (var i = 0; i < 3; i++) operations.AddPlant(rotala, 0, origin + new Vector3(i * 0.03f, 0f, 0.04f), 0f, 1f, 0.5f);
                field.NewPlantImmaturity = 0f;
                for (var i = 0; i < 4; i++) operations.AddPlant(carpet, 0, origin + new Vector3(i * 0.03f, 0f, 0.08f), 0f, 1f, 0.5f);
                for (var i = 0; i < 2; i++) operations.AddPlant(vallisneria, 0, origin + new Vector3(i * 0.03f, 0f, 0.12f), 0f, 1f, 0.5f);
                Require(field.Count == 14 && stock.Available(rotala) == 0, "準備的水草數量不正確");
                history.Clear();

                var all = new List<int>();
                void SelectAll()
                {
                    all.Clear();
                    for (var i = 0; i < field.Count; i++) all.Add(i);
                }
                float ImmaturityOf(PlantProfile profile, int nth)
                {
                    for (var i = 0; i < field.Count; i++)
                        if (field.Species[field[i].species] == profile && nth-- == 0) return field[i].immaturity;
                    return -1f;
                }

                // 1. 修剪一筆：成株變矮，有莖草得到插枝、草皮分株，苦草只剪短；還沒長成的不受影響。
                operations.BeginStroke();
                SelectAll();
                var trimmed = operations.TrimPlants(all, out var yield);
                operations.EndStroke();
                Require(trimmed == 11 && yield == 9, $"應修剪 11 株、得到 9 份（實際 {trimmed} 株、{yield} 份）");
                Require(Mathf.Approximately(ImmaturityOf(rotala, 0), rotala.TrimmedImmaturity) && Mathf.Approximately(ImmaturityOf(rotala, 5), 0.6f) &&
                        Mathf.Approximately(ImmaturityOf(vallisneria, 0), vallisneria.TrimmedImmaturity), "修剪後的生長進度不正確");
                Require(game.Inventory.Count(Id(rotala)) == 13 && game.Inventory.Count(Id(carpet)) == 8 && game.Inventory.Count(Id(vallisneria)) == 2,
                    "插枝與分株沒有正確加進庫存");
                Require(stock.Available(rotala) == 5 && stock.Available(carpet) == 4, "插枝應變成可種植的數量");
                Require(history.UndoCount == 1, "一筆修剪應只有一筆紀錄");
                SelectAll();
                Require(operations.TrimPlants(all, out _) == 0 && history.UndoCount == 1, "剛修剪過的水草不能再修剪");

                // 2. 復原與重做多次：高度與庫存一致，不會重複增加。
                for (var round = 0; round < 3; round++)
                {
                    Require(history.Undo(), "復原失敗");
                    Require(ImmaturityOf(rotala, 0) == 0f && game.Inventory.Count(Id(rotala)) == 8 && game.Inventory.Count(Id(carpet)) == 4,
                        "復原後應長回修剪前的高度並收回插枝");
                    Require(history.Redo(), "重做失敗");
                    Require(Mathf.Approximately(ImmaturityOf(rotala, 0), rotala.TrimmedImmaturity) && game.Inventory.Count(Id(rotala)) == 13,
                        "重做後高度與庫存不正確");
                }

                // 3. 插枝重新種植：受庫存限制；復原種植後再復原修剪，庫存回到原本。
                operations.BeginStroke();
                var planted = 0;
                for (var i = 0; i < 7; i++)
                    if (operations.AddPlant(rotala, 0, origin + new Vector3(i * 0.03f, 0f, 0.2f), 0f, 1f, 0.5f) >= 0) planted++;
                operations.EndStroke();
                Require(planted == 5 && stock.Available(rotala) == 0 && field.Count == 19, $"插枝應能種 5 株（實際 {planted}）");
                Require(history.Undo() && history.Undo() && game.Inventory.Count(Id(rotala)) == 8 && field.Count == 14 && stock.Available(rotala) == 0,
                    "依序復原種植與修剪後應回到修剪前");
                Require(history.Redo() && history.Redo() && game.Inventory.Count(Id(rotala)) == 13 && field.Count == 19, "重做後應回到種植後");

                // 4. 造景資料存讀：修剪後的生長進度一致。
                var json = JsonUtility.ToJson(AquascapeLayout.Capture(null, field));
                var restored = new GameObject("Restored").AddComponent<PlantField>();
                restored.transform.SetParent(root.transform, false);
                JsonUtility.FromJson<AquascapeLayout>(json).Apply(catalog, null, root.transform, restored);
                Require(restored.Count == field.Count, "讀回的水草數量不一致");
                for (var i = 0; i < field.Count; i++)
                    Require(Mathf.Abs(restored[i].immaturity - field[i].immaturity) < 1e-6f, $"第 {i} 株修剪後的生長進度沒有還原");

                Debug.Log($"[AQ-133] 水草修剪驗證通過：一筆修剪 11 株（紅蝴蝶 5、牛毛氈 4、苦草 2），未長成的 3 株不受影響；紅蝴蝶修剪後變矮 {(1f - PlantField.GrowthScale(rotala.TrimmedImmaturity)) * 100f:F0}%、" +
                          "插枝 5 與分株 4 加進庫存、苦草與莫絲不產生；剛修剪過的不能再剪；復原與重做 3 輪庫存不重複增加；插枝可種 5 株（受庫存限制），依序復原後回到修剪前；造景資料存讀一致");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                if (root != null) Object.DestroyImmediate(root);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-133] " + message);
        }
    }
}

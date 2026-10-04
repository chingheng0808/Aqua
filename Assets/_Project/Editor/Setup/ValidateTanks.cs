using System;
using System.IO;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 多魚缸（AQ-139）的驗證，存檔資料夾改到暫存資料夾：
    /// 新魚缸是空的（只有附贈的燈）；兩座魚缸的魚、造景、水草、設備、水質與時間各自獨立，金錢與圖鑑屬於整個存檔；
    /// 連續切換 10 次狀態正確，魚、造景物與水草不殘留也不重複；存檔讀回到另一個缸後兩座魚缸都能恢復；
    /// 刪除與改名；舊版（版本 6）存檔成為單一的「魚缸 1」。
    /// </summary>
    public static class ValidateTanks
    {
        [MenuItem("Aquarium/Validation/Validate Tanks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行多魚缸驗證。");
                return;
            }
            var root = Path.Combine(Application.temporaryCachePath, "aq139");
            ValidateGameSave.Rig rig = null, other = null;
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Directory.CreateDirectory(root);
                SaveSlots.RootOverride = root;
                var catalog = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
                var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath);
                var aquascape = AssetDatabase.LoadAssetAtPath<AquascapeCatalog>(BuildAquascapeAssets.CatalogPath);
                Require(catalog != null && economy != null && aquascape != null, "請先執行 Build Shop Catalog 與 Build Aquascape Assets");
                catalog.TryGet("fish.neon_tetra", out var neon);
                catalog.TryGet("fish.corydoras", out var cory);
                catalog.TryGet("hardscape.seiryu_stone", out var stone);
                catalog.TryGet("plant.rotala", out var rotala);
                catalog.TryGet("equipment.filter_basic", out var filter);
                catalog.TryGet("equipment.light_standard", out var lamp);

                rig = new ValidateGameSave.Rig(catalog, economy, aquascape, new Vector3(1500f, 50f, 1500f));
                rig.Save.CapturePristine();
                rig.Save.UseIndex(SaveSlots.LoadIndex());
                Require(rig.Save.Tanks.Count == 1 && rig.Save.TankId == GameSaveData.DefaultTankId, "一開始應只有「魚缸 1」");

                // 魚缸 1：2 條燈科魚、1 塊青龍石、外掛過濾器、水質偏綠、時間 30 小時。
                rig.Game.Wallet.Set(20000);
                Require(rig.Game.Purchase(neon).Succeeded && rig.Game.Purchase(neon).Succeeded && rig.Game.Purchase(stone).Succeeded && rig.Game.Purchase(filter).Succeeded,
                    "魚缸 1 購買失敗");
                Require(rig.Operations.PlaceHardscape(stone.HardscapeVariants[0], rig.Origin + new Vector3(0.1f, 0f, 0f), true, 0f, Vector2.zero, 1f) != null, "魚缸 1 擺放失敗");
                rig.Quality.State = new Simulation.WaterQualityState { algae = 0.6f, turbidity = 0.1f };
                rig.Quality.RestoreElapsedHours(30.0);

                // 魚缸 2：新魚缸是空的，只有附贈的燈；買 1 條鼠魚、種 3 株紅蝴蝶。
                var second = rig.Save.CreateTank("  水草缸 ");
                Require(second != null && second.name == "水草缸" && rig.Save.TankId == second.id && rig.Save.Tanks.Count == 2, "新增的魚缸應清理名稱並切換過去");
                Require(rig.School.Count == 0 && Hardscape(rig) == 0 && rig.Field.Count == 0, "新魚缸應沒有魚、造景與水草");
                Require(rig.Game.Inventory.Count(lamp.Id) == 1 && rig.Game.Inventory.Count(filter.Id) == 0 && rig.Game.Inventory.Count(neon.Id) == 0,
                    "新魚缸的庫存應只有附贈的標準燈");
                Require(rig.Quality.State.algae < 0.05f && rig.Quality.ElapsedHours < 1.0, "新魚缸應為起始水質與時間");
                Require(rig.Game.Purchase(cory).Succeeded && rig.Game.Purchase(rotala).Succeeded, "魚缸 2 購買失敗");
                for (var i = 0; i < 3; i++) rig.Operations.AddPlant(rotala.Plant, 0, rig.Origin + new Vector3(i * 0.03f, 0f, 0.1f), 0f, 1f, 0.5f);
                var money = rig.Game.Wallet.Money;

                // 連續切換 10 次（魚缸 1 ↔ 魚缸 2）。
                for (var i = 0; i < 10; i++)
                {
                    var toFirst = i % 2 == 0;
                    Require(rig.Save.SwitchTank(toFirst ? GameSaveData.DefaultTankId : second.id), $"第 {i + 1} 次切換失敗");
                    if (toFirst) CheckFirst(rig, neon, cory, filter, i + 1);
                    else CheckSecond(rig, neon, cory, filter, i + 1);
                    Require(rig.Game.Wallet.Money == money, $"第 {i + 1} 次切換後金錢應不變（整個存檔共用）");
                    Require(rig.Root.GetComponentsInChildren<FishAgent>(true).Length == rig.School.Count, $"第 {i + 1} 次切換後有殘留的魚");
                }

                // 存檔讀回到另一個缸：目前是魚缸 2，切到魚缸 1 也要正確。
                var json = File.ReadAllText(GameSave.PathFor(rig.Save.Slot));
                var data = JsonUtility.FromJson<GameSaveData>(json);
                Require(data.version == GameSaveData.CurrentVersion && data.tanks.Count == 2 && data.tankId == second.id, "存檔應包含兩座魚缸並記錄目前的魚缸");
                other = new ValidateGameSave.Rig(catalog, economy, aquascape, new Vector3(1600f, 50f, 1600f));
                other.Save.CapturePristine();
                other.Save.Apply(data);
                CheckSecond(other, neon, cory, filter, 0);
                Require(other.Save.SwitchTank(GameSaveData.DefaultTankId), "讀檔後切換失敗");
                CheckFirst(other, neon, cory, filter, 0);
                Require(other.Game.Wallet.Money == money, "讀檔後金錢不一致");

                // 改名與刪除。
                Require(rig.Save.RenameTank(second.id, "前景草皮缸") && rig.Save.Tanks[1].name == "前景草皮缸", "改名失敗");
                Require(!rig.Save.DeleteTank(rig.Save.TankId), "使用中的魚缸不能刪除");
                Require(rig.Save.SwitchTank(GameSaveData.DefaultTankId) && rig.Save.DeleteTank(second.id) && rig.Save.Tanks.Count == 1, "刪除其他魚缸失敗");

                // 舊版存檔：只有一座「魚缸 1」。
                var legacy = JsonUtility.FromJson<GameSaveData>(json.Replace("\"tanks\"", "\"unusedTanks\"").Replace("\"tankId\"", "\"unusedTankId\"").Replace("\"tankName\"", "\"unusedTankName\""));
                other.Save.Apply(legacy);
                Require(other.Save.Tanks.Count == 1 && other.Save.TankId == GameSaveData.DefaultTankId && other.Save.Tanks[0].name == GameSaveData.DefaultTankName,
                    "舊版存檔應成為單一的「魚缸 1」");

                Debug.Log($"[AQ-139] 多魚缸驗證通過：新魚缸是空的（只有附贈的燈、起始水質與時間）；兩座魚缸的魚（燈科魚 2／鼠魚 1）、造景（1／0）、水草（0／3）、設備、水質與時間各自獨立，" +
                          $"金錢 {money} 共用；連續切換 10 次狀態正確、沒有殘留或重複的魚與造景；存檔讀回到另一個缸後兩座都能恢復；改名、刪除（使用中的不能刪）；舊版存檔成為單一的「魚缸 1」");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message + "\n" + exception.StackTrace);
            }
            finally
            {
                rig?.Dispose();
                other?.Dispose();
                SaveSlots.RootOverride = null;
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        private static void CheckFirst(ValidateGameSave.Rig rig, ProductDefinition neon, ProductDefinition cory, ProductDefinition filter, int step)
        {
            Require(rig.Game.Spawner.CountOf(neon.Fish) == 2 && rig.Game.Spawner.CountOf(cory.Fish) == 0 && Hardscape(rig) == 1 && rig.Field.Count == 0 &&
                    rig.Game.Inventory.Count(filter.Id) == 1 && rig.Quality.State.algae > 0.5f && Math.Abs(rig.Quality.ElapsedHours - 30.0) < 1e-6,
                $"第 {step} 次：魚缸 1 的內容不正確（魚 {rig.School.Count}、造景 {Hardscape(rig)}、水草 {rig.Field.Count}、藻類 {rig.Quality.State.algae:F2}）");
        }

        private static void CheckSecond(ValidateGameSave.Rig rig, ProductDefinition neon, ProductDefinition cory, ProductDefinition filter, int step)
        {
            Require(rig.Game.Spawner.CountOf(cory.Fish) == 1 && rig.Game.Spawner.CountOf(neon.Fish) == 0 && Hardscape(rig) == 0 && rig.Field.Count == 3 &&
                    rig.Game.Inventory.Count(filter.Id) == 0 && rig.Quality.State.algae < 0.05f,
                $"第 {step} 次：魚缸 2 的內容不正確（魚 {rig.School.Count}、造景 {Hardscape(rig)}、水草 {rig.Field.Count}、藻類 {rig.Quality.State.algae:F2}）");
        }

        private static int Hardscape(ValidateGameSave.Rig rig) => rig.HardscapeRoot.GetComponentsInChildren<HardscapeObject>(true).Length;

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-139] " + message);
        }
    }
}

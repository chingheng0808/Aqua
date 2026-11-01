using System;
using System.IO;
using Aquarium.Aquascape;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 多存檔槽（AQ-138）的驗證，存檔資料夾改到暫存資料夾，不動到玩家的存檔：
    /// 舊版 game.json 遷移為預設槽（內容不變、摘要正確）；兩個槽的金錢、魚、造景互不影響，往返切換後完全一致；
    /// 新槽從起始狀態開始；使用中的槽不能刪除、刪除其他槽會移除檔案；名稱清理；
    /// 損壞的存檔備份成 .corrupt 並回到起始狀態、下次存檔恢復正常；損壞的索引由存檔重建。
    /// </summary>
    public static class ValidateSaveSlots
    {
        [MenuItem("Aquarium/Validation/Validate Save Slots")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行存檔槽驗證。");
                return;
            }
            var root = Path.Combine(Application.temporaryCachePath, "aq138");
            ValidateGameSave.Rig rig = null;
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

                // 1. 遷移：舊版 game.json（沒有索引）成為預設槽。
                var legacy = new GameSaveData { money = 4321, elapsedHours = 50.0, savedAt = DateTime.UtcNow.ToString("o") };
                legacy.fish.Add(new GameSaveData.FishEntry { species = "FishProfile_NeonTetra", rotation = Quaternion.identity, seed = 1, health = 1f });
                legacy.fish.Add(new GameSaveData.FishEntry { species = "FishProfile_NeonTetra", rotation = Quaternion.identity, seed = 2, health = 1f });
                GameSave.Write(GameSave.PathFor(GameSave.DefaultSlot), legacy);
                var legacyText = File.ReadAllText(GameSave.PathFor(GameSave.DefaultSlot));
                var index = SaveSlots.LoadIndex();
                var defaultSlot = index.Find(GameSave.DefaultSlot);
                Require(File.Exists(SaveSlots.IndexPath) && index.slots.Count == 1 && index.active == GameSave.DefaultSlot && defaultSlot != null &&
                        defaultSlot.name == "預設存檔" && defaultSlot.money == 4321 && defaultSlot.fish == 2,
                    "舊版 game.json 應遷移為預設槽並帶正確摘要");
                Require(File.ReadAllText(GameSave.PathFor(GameSave.DefaultSlot)) == legacyText, "遷移不應改寫舊存檔的內容");
                Require(SaveSlots.Describe(defaultSlot).Contains("4,321 元") && SaveSlots.Describe(defaultSlot).Contains("魚 2 條"), "摘要文字不正確");

                // 2. 兩個槽互不影響：A = 預設槽，B = 新槽。
                rig = new ValidateGameSave.Rig(catalog, economy, aquascape, new Vector3(1400f, 50f, 1400f));
                rig.Save.CapturePristine();
                var pristineMoney = rig.Game.Wallet.Money;
                rig.Save.UseIndex(index);
                rig.Game.Wallet.Set(9000);
                Require(rig.Game.Purchase(neon).Succeeded && rig.Game.Purchase(neon).Succeeded && rig.Game.Purchase(stone).Succeeded, "槽 A 買東西失敗");
                Require(rig.Operations.PlaceHardscape(stone.HardscapeVariants[0], rig.Origin + new Vector3(0.1f, 0f, 0f), true, 0f, Vector2.zero, 1f) != null, "槽 A 擺放失敗");
                var moneyA = rig.Game.Wallet.Money;
                rig.Save.SaveNow();
                var slotB = rig.Save.CreateSlot("  第二缸\n  ");
                Require(slotB != null && slotB.name == "第二缸" && rig.Save.Slot == slotB.id && index.active == slotB.id, "新增的槽應清理名稱並切換過去");
                Require(rig.Game.Wallet.Money == pristineMoney && rig.School.Count == 0 && HardscapeCount(rig) == 0, "新槽應從起始狀態開始");
                rig.Game.Wallet.Set(7777);
                Require(rig.Game.Purchase(cory).Succeeded, "槽 B 買鼠魚失敗");
                var moneyB = rig.Game.Wallet.Money;
                for (var round = 0; round < 2; round++)
                {
                    Require(rig.Save.SwitchTo(GameSave.DefaultSlot), "切回槽 A 失敗");
                    Require(rig.Game.Wallet.Money == moneyA && rig.Game.Spawner.CountOf(neon.Fish) == 2 && rig.Game.Spawner.CountOf(cory.Fish) == 0 && HardscapeCount(rig) == 1,
                        $"第 {round + 1} 輪切回槽 A 的內容不一致（{rig.Game.Wallet.Money} 元）");
                    Require(rig.Save.SwitchTo(slotB.id), "切到槽 B 失敗");
                    Require(rig.Game.Wallet.Money == moneyB && rig.Game.Spawner.CountOf(cory.Fish) == 1 && rig.Game.Spawner.CountOf(neon.Fish) == 0 && HardscapeCount(rig) == 0,
                        $"第 {round + 1} 輪切到槽 B 的內容不一致（{rig.Game.Wallet.Money} 元）");
                }
                Require(File.Exists(GameSave.PathFor(GameSave.DefaultSlot)) && File.Exists(GameSave.PathFor(slotB.id)), "兩個槽應各有自己的存檔檔案");
                var reloaded = SaveSlots.LoadIndex();
                Require(reloaded.active == slotB.id && reloaded.Find(slotB.id).money == moneyB && reloaded.Find(GameSave.DefaultSlot).money == moneyA, "索引應記錄目前的槽與各槽的摘要");

                // 3. 重新命名與刪除。
                Require(rig.Save.RenameSlot(GameSave.DefaultSlot, "   ") && index.Find(GameSave.DefaultSlot).name == "預設存檔", "空白名稱應保留原名");
                Require(rig.Save.RenameSlot(GameSave.DefaultSlot, new string('魚', 30)) && index.Find(GameSave.DefaultSlot).name.Length == SaveSlots.MaxNameLength, "名稱應截到 20 字");
                Require(!rig.Save.DeleteSlot(slotB.id), "使用中的槽不能刪除");
                Require(rig.Save.SwitchTo(GameSave.DefaultSlot) && rig.Save.DeleteSlot(slotB.id) && !File.Exists(GameSave.PathFor(slotB.id)) && index.Find(slotB.id) == null,
                    "刪除其他槽應移除檔案與索引");

                // 4. 損壞的存檔：備份並回到起始狀態，下次存檔恢復。
                var slotC = rig.Save.CreateSlot("損壞測試");
                rig.Game.Wallet.Set(1234);
                rig.Save.SaveNow();
                Require(rig.Save.SwitchTo(GameSave.DefaultSlot), "切回預設槽失敗");
                File.WriteAllText(GameSave.PathFor(slotC.id), "{ not json");
                Require(rig.Save.SwitchTo(slotC.id), "切到損壞的槽失敗");
                var backups = Directory.GetFiles(root, slotC.id + ".corrupt-*.json");
                Require(backups.Length == 1 && File.ReadAllText(backups[0]) == "{ not json", "損壞的存檔應備份成 .corrupt");
                Require(rig.Game.Wallet.Money == pristineMoney && rig.School.Count == 0, "損壞的槽應從起始狀態開始");
                Require(!index.Find(slotC.id).corrupt && File.Exists(GameSave.PathFor(slotC.id)), "切換後立即存檔，槽應恢復正常");
                var afterCorrupt = SaveSlots.LoadIndex();
                Require(afterCorrupt.Find(slotC.id + ".corrupt") == null && afterCorrupt.slots.TrueForAll(s => !s.id.Contains(".corrupt")), "備份檔不應被當成存檔槽");

                // 5. 損壞的索引：由存檔檔案重建。
                File.WriteAllText(SaveSlots.IndexPath, "garbage");
                var rebuilt = SaveSlots.LoadIndex();
                Require(rebuilt.Find(GameSave.DefaultSlot) != null && rebuilt.Find(slotC.id) != null && rebuilt.slots.Count == 2 && rebuilt.active == GameSave.DefaultSlot,
                    "損壞的索引應由存檔重建");

                // AQ-175：掃描排除還原點；舊索引誤收且正在使用備份時，安全回到正常槽。
                const string restoreId = "restore-20261101-000000";
                var restorePath = GameSave.PathFor(restoreId);
                File.WriteAllText(restorePath, legacyText);
                Require(SaveSlots.LoadIndex().Find(restoreId) == null, "還原備份不應被掃描成一般槽");
                rebuilt.slots.Add(new SaveSlotInfo { id = restoreId, name = "誤收的備份" });
                rebuilt.active = restoreId;
                SaveSlots.WriteIndex(rebuilt);
                var repaired = SaveSlots.LoadIndex();
                Require(repaired.Find(restoreId) == null && repaired.Find(repaired.active) != null && repaired.slots.Count == 2,
                    "誤收備份的索引沒有清理或 active 沒有回到正常槽");
                Require(File.ReadAllText(restorePath) == legacyText, "修復索引不能改變還原備份檔");
                Debug.Log("[AQ-175] 還原備份排除與舊索引修復通過，備份內容保留、active 回到有效槽");
                Debug.Log("[AQ-138] 存檔槽驗證通過：舊版 game.json 遷移為「預設存檔」（內容不變、摘要 4,321 元／魚 2 條）；" +
                          $"兩個槽的金錢（{moneyA}／{moneyB}）、魚與造景往返切換 2 輪完全隔離，新槽從起始狀態開始；名稱清理；使用中的槽不能刪除，刪除其他槽移除檔案；" +
                          "損壞的存檔備份成 .corrupt 並回到起始狀態、切換後即恢復；損壞的索引由存檔重建");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message + "\n" + exception.StackTrace);
            }
            finally
            {
                rig?.Dispose();
                SaveSlots.RootOverride = null;
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        private static int HardscapeCount(ValidateGameSave.Rig rig) => rig.HardscapeRoot.GetComponentsInChildren<HardscapeObject>().Length;

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-138] " + message);
        }
    }
}

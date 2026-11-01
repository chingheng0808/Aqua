using System;
using System.IO;
using Aquarium.Aquascape;
using Aquarium.Editor.Setup;
using Aquarium.Fish;
using Aquarium.Lighting;
using Aquarium.Plants;
using Aquarium.Reconstruction;
using Aquarium.Recognition;
using Aquarium.Shop;
using Aquarium.Simulation;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Reconstruction
{
    /// <summary>
    /// 照片重建匯入的驗證（AQ-159），存檔資料夾改到暫存資料夾，不更動場景與資產：
    /// ① 非法範例在驗證階段被拒絕，目前魚缸的存檔資料完全不變；② 套用中途出錯時自動回復到還原點；
    /// ③ 合法範例完整套用（魚、造景、水草、附生、底床坡度與素材、燈光、水色、設備與庫存），立即存檔、只保留一份還原點；
    /// ④ 重複匯入結果一致；⑤ Restore 後與匯入前的存檔資料完全相同；⑥ 切換魚缸與讀舊存檔時底床跟著恢復。
    /// </summary>
    public static class ValidateSceneImport
    {
        internal sealed class ImportRig : IDisposable
        {
            public readonly ValidateGameSave.Rig Rig;
            public readonly SubstrateHeightfield Substrate;
            public readonly AquariumDayCycle Cycle;
            private readonly GameObject extras;

            public ImportRig(Vector3 origin)
            {
                var shop = AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath);
                var economy = AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath);
                var aquascape = AssetDatabase.LoadAssetAtPath<AquascapeCatalog>(BuildAquascapeAssets.CatalogPath);
                Rig = new ValidateGameSave.Rig(shop, economy, aquascape, origin);
                extras = new GameObject("__AQ159Extras") { hideFlags = HideFlags.HideAndDontSave };
                extras.transform.SetParent(Rig.Root.transform, false);
                // 底床：原點是缸底中心；場景原本的參數（前 3 cm、後 10 cm、指數 1.6、起伏 1 cm）。
                var substrateObject = new GameObject("Substrate");
                substrateObject.transform.SetParent(extras.transform, false);
                substrateObject.transform.position = origin;
                substrateObject.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Materials/TestScene_Substrate.mat");
                Substrate = substrateObject.AddComponent<SubstrateHeightfield>();
                Substrate.Configure(new Vector2(0.884f, 0.434f));
                Substrate.ConfigureSlope(0.03f, 0.10f, 1.6f, 0.01f);
                // 日夜週期：照片重建把時刻設在白天、套用燈光外觀。
                Cycle = extras.AddComponent<AquariumDayCycle>();
                var serialized = new SerializedObject(Cycle);
                serialized.FindProperty("profile").objectReferenceValue = AssetDatabase.LoadAssetAtPath<DayCycleProfile>(BuildShowcaseScene.DayCyclePath);
                serialized.ApplyModifiedPropertiesWithoutUndo();
                // 水質使用遊戲的參數（成熟狀態的計算依此）。
                Rig.Quality.Configure(AssetDatabase.LoadAssetAtPath<WaterQualityProfile>(BuildGameScene.WaterQualityProfilePath), Cycle, null, Rig.School, Rig.Field, Rig.HardscapeRoot);
                var mode = Rig.Root.GetComponent<AquascapeMode>();
                var history = Rig.Root.GetComponent<AquascapeHistory>();
                Rig.Save.Configure(Rig.Game, Rig.Quality, Cycle, mode, Rig.Operations, history);
                Rig.Save.SetSubstrate(Substrate, AssetDatabase.LoadAssetAtPath<RecognitionCatalog>(Recognition.BuildRecognitionCatalog.CatalogPath));
                // 造景庫存：同步缸中的造景與水草（遊戲中由 Build Game Scene 加上）。
                var stock = Rig.Root.AddComponent<AquascapeStock>();
                stock.Configure(Rig.Game, mode, Rig.Operations);
                // 編輯模式不會呼叫 OnEnable：直接接上。
                stock.Bind();
            }

            public void Dispose() => Rig.Dispose();
        }

        [MenuItem("Aquarium/Validation/Validate Scene Import")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行匯入驗證。");
                return;
            }
            var root = Path.Combine(Application.temporaryCachePath, "aq159");
            ImportRig rig = null;
            var ambient = RenderSettings.ambientLight;
            var probe = RenderSettings.ambientProbe;
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Directory.CreateDirectory(root);
                SaveSlots.RootOverride = root;
                rig = new ImportRig(new Vector3(1700f, 50f, 1700f));
                var save = rig.Rig.Save;
                var game = rig.Rig.Game;
                save.CapturePristine();
                save.UseIndex(SaveSlots.LoadIndex());

                // 匯入前的魚缸：2 條燈科魚、1 塊青龍石、外掛過濾器、偏綠的水。
                var shop = game.Catalog;
                shop.TryGet("fish.neon_tetra", out var neon);
                shop.TryGet("fish.corydoras", out var cory);
                shop.TryGet("hardscape.seiryu_stone", out var stone);
                shop.TryGet("equipment.filter_basic", out var basicFilter);
                shop.TryGet("equipment.filter_canister", out var canister);
                game.Wallet.Set(20000);
                Require(game.Purchase(neon).Succeeded && game.Purchase(neon).Succeeded && game.Purchase(stone).Succeeded && game.Purchase(basicFilter).Succeeded, "購買失敗");
                Require(rig.Rig.Operations.PlaceHardscape(stone.HardscapeVariants[0], rig.Rig.Origin + new Vector3(0.1f, 0.03f, 0f), true, 0f, Vector2.zero, 1f) != null, "擺放失敗");
                rig.Rig.Quality.State = new WaterQualityState { algae = 0.6f, turbidity = 0.1f };
                var before = Normalize(save.Capture(), false);

                var rejected = ValidateRejected(save, before);
                var faults = ValidateFaults(save, before);
                var applied = ValidateApply(rig, neon, cory, basicFilter, canister, root, out var firstRestore);
                var afterFirst = Normalize(save.Capture(), true);

                // 重複匯入同一份描述：結果一致（個體 ID 是新發的，比對時略過）。
                Require(Import(save, "example-complete", out _), "第二次匯入失敗");
                var afterSecond = Normalize(save.Capture(), true);
                Require(afterSecond == afterFirst, "重複匯入的結果不同：" + FirstDifference(afterFirst, afterSecond));
                Require(Directory.GetFiles(root, SceneImporter.RestorePrefix + "*.json").Length == 1, "還原點應只保留最近一份");

                // Restore（第一次匯入前的還原點）：與匯入前完全相同。
                SceneImporter.Restore(firstRestore, save);
                var restored = Normalize(save.Capture(), false);
                Require(restored == before, "Restore 後與匯入前的存檔資料不同：" + FirstDifference(before, restored));
                Require(Mathf.Approximately(rig.Substrate.FrontHeight, 0.03f) && Mathf.Approximately(rig.Substrate.BackHeight, 0.10f) && Mathf.Approximately(rig.Substrate.SlopeExponent, 1.6f),
                    "Restore 後底床沒有回到原本的坡度");

                var tanks = ValidateTankSwitch(rig);
                Debug.Log($"[AQ-159] 匯入驗證通過：{rejected}；{faults}；{applied}；重複匯入結果一致、只保留一份還原點；Restore 後與匯入前的存檔資料完全相同；{tanks}");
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
                RenderSettings.ambientLight = ambient;
                RenderSettings.ambientProbe = probe;
            }
        }

        private static string Read(string name) => File.ReadAllText($"{SceneDescriptionContext.ExamplesFolder}/{name}.json");

        private static bool Import(GameSave save, string example, out SceneRestorePoint restore, Action<string> hook = null)
        {
            var report = SceneImporter.Validate(Read(example), SceneImporter.ContextFor(save), out var description);
            var preview = SceneImporter.BuildPreview(description, save, report);
            return SceneImporter.Apply(preview, save, out restore, out _, hook);
        }

        /// <summary>比對用的存檔內容：去掉存檔與造景的擷取時間；ignoreIds 時也去掉個體 ID（重新匯入會發新的 ID）。</summary>
        private static string Normalize(GameSaveData data, bool ignoreIds)
        {
            var copy = JsonUtility.FromJson<GameSaveData>(JsonUtility.ToJson(data));
            copy.savedAt = string.Empty;
            if (copy.layout != null) copy.layout.savedAt = string.Empty;
            if (ignoreIds)
                for (var i = 0; i < copy.fish.Count; i++)
                {
                    var fish = copy.fish[i];
                    fish.individualId = string.Empty;
                    copy.fish[i] = fish;
                }
            return JsonUtility.ToJson(copy);
        }

        private static string ValidateRejected(GameSave save, string before)
        {
            var count = 0;
            foreach (var path in Directory.GetFiles(SceneDescriptionContext.ExamplesFolder, "invalid-*.json"))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                var report = SceneImporter.Validate(File.ReadAllText(path), SceneImporter.ContextFor(save), out var description);
                var preview = SceneImporter.BuildPreview(description, save, report);
                Require(!report.CanApply && !preview.CanApply && !SceneImporter.Apply(preview, save, out _, out _), $"{name} 不應可以套用");
                var now = Normalize(save.Capture(), false);
                Require(now == before, $"{name} 被拒絕後目前的魚缸改變了：{FirstDifference(before, now)}");
                count++;
            }
            return $"{count} 個非法範例在驗證階段被拒絕，目前魚缸的存檔資料不變";
        }

        private static string ValidateFaults(GameSave save, string before)
        {
            foreach (var step in new[] { SceneImporter.StepApply, SceneImporter.StepSave })
            {
                var ok = Import(save, "example-complete", out var restore, s =>
                {
                    if (s == step) throw new InvalidOperationException("模擬的錯誤：" + step);
                });
                Require(!ok && restore != null, $"在「{step}」出錯時應回報失敗");
                var now = Normalize(save.Capture(), false);
                Require(now == before, $"在「{step}」出錯後沒有回復到還原點：{FirstDifference(before, now)}");
            }
            var failedEarly = Import(save, "example-complete", out var none, s =>
            {
                if (s == SceneImporter.StepRestorePoint) throw new InvalidOperationException("模擬的錯誤：還原點");
            });
            Require(!failedEarly && none == null && Normalize(save.Capture(), false) == before, "還原點建立失敗時不應改變目前的魚缸");
            Require(save.TrySaveNow(out _), "I/O 驗證前存檔失敗");
            var diskBefore = File.ReadAllText(save.FilePath);
            var blockedPath = save.FilePath + ".tmp";
            Directory.CreateDirectory(blockedPath);
            try
            {
                Require(!Import(save, "example-complete", out var restore) && restore != null, "真實寫檔失敗不能回報匯入成功");
                Require(Normalize(save.Capture(), false) == before, "寫檔失敗後記憶體魚缸沒有還原");
                Require(File.ReadAllText(save.FilePath) == diskBefore, "寫檔失敗不應覆寫舊存檔");
            }
            finally
            {
                Directory.Delete(blockedPath);
            }
            Require(save.TrySaveNow(out _), "排除 I/O 障礙後應能重新存檔");
            Require(Import(save, "example-complete", out var retryRestore), "排除 I/O 障礙後應能重試成功");
            SceneImporter.Restore(retryRestore, save);
            return "在建立還原點、套用、存檔時模擬錯誤，以及真實 I/O 寫檔失敗，都回到套用前的狀態並可重試（AQ-171）";
        }

        private static string ValidateApply(ImportRig rig, ProductDefinition neon, ProductDefinition cory, ProductDefinition basicFilter, ProductDefinition canister,
            string root, out SceneRestorePoint restore)
        {
            var save = rig.Rig.Save;
            var game = rig.Rig.Game;
            Require(Import(save, "example-complete", out restore), "合法範例套用失敗");
            Require(restore != null && File.Exists(restore.FilePath), "沒有寫出還原點");

            Require(game.Spawner.CountOf(neon.Fish) == 12 && game.Spawner.CountOf(cory.Fish) == 5 && rig.Rig.School.Count == 17, $"魚的數量不正確（{rig.Rig.School.Count}）");
            var layout = AquascapeLayout.Capture(rig.Rig.HardscapeRoot, rig.Rig.Field);
            var hosted = layout.plants.FindAll(p => p.host != 0).Count;
            Require(layout.hardscape.Count == 3 && rig.Rig.Field.Count == 19 && hosted == 3, $"造景或水草不正確（造景 {layout.hardscape.Count}、水草 {rig.Rig.Field.Count}、附生 {hosted}）");
            Require(Mathf.Approximately(rig.Substrate.FrontHeight, 0.03f) && Mathf.Approximately(rig.Substrate.BackHeight, 0.08f) &&
                    Mathf.Approximately(rig.Substrate.SlopeExponent, 1f) && rig.Substrate.Undulation == 0f, "底床坡度不正確");
            var block = new MaterialPropertyBlock();
            rig.Substrate.GetComponent<Renderer>().GetPropertyBlock(block);
            Require(!block.isEmpty, "底床素材沒有套用");
            // 造景物貼在新的底床上。
            foreach (var entry in layout.hardscape)
                Require(Mathf.Abs(entry.pose.Contact.y - rig.Substrate.SampleSurfaceY(entry.pose.Contact)) < 0.002f, "造景物沒有貼在新的底床上");
            Require(Mathf.Approximately(rig.Rig.Quality.State.tannin, 0.1f) && rig.Rig.Quality.State.glassDirt == 0f && rig.Rig.Quality.State.algae < 0.4f, "水質不是成熟狀態");
            Require(Mathf.Approximately(rig.Cycle.LampKelvin, 7000f) && Mathf.Approximately(rig.Cycle.Hour, rig.Cycle.Profile.PeakHour), "燈光或時刻不正確");
            Require(game.Inventory.Count(canister.Id) == 1 && game.Inventory.Count(basicFilter.Id) == 0 && game.Inventory.Count("equipment.light_standard") == 1 &&
                    game.Inventory.Count(neon.Id) == 12 && game.Inventory.Count("hardscape.spider_wood") >= 1 && game.Inventory.Count("plant.vallisneria") >= 6,
                $"庫存不正確（設備、魚、造景與水草應依缸中內容）：圓桶 {game.Inventory.Count(canister.Id)}、外掛 {game.Inventory.Count(basicFilter.Id)}、標準燈 {game.Inventory.Count("equipment.light_standard")}、" +
                $"燈科魚 {game.Inventory.Count(neon.Id)}、杜鵑根 {game.Inventory.Count("hardscape.spider_wood")}、苦草 {game.Inventory.Count("plant.vallisneria")}");

            // 已立即存檔：存檔檔案是版本 9，含底床與燈光。
            var written = JsonUtility.FromJson<GameSaveData>(File.ReadAllText(save.FilePath));
            Require(written.version == GameSaveData.CurrentVersion && written.version >= 9 && Mathf.Approximately(written.substrateFront, 0.03f) && written.substrateId == "substrate.aquasoil.dark" &&
                    Mathf.Approximately(written.lampKelvin, 7000f) && written.fish.Count == 17, "套用後沒有立即存檔或存檔內容不正確");
            Require(Directory.GetFiles(root, SceneImporter.RestorePrefix + "*.json").Length == 1, "還原點應只有一份");
            return "合法範例完整套用（魚 17、造景 3、水草 19、附生 3、底床 3→8 cm 線性坡與水草泥、7000 K、單寧 0.1、圓桶過濾器與標準燈，庫存依缸中內容），並立即存檔";
        }

        private static string ValidateTankSwitch(ImportRig rig)
        {
            var save = rig.Rig.Save;
            Require(Import(save, "example-complete", out _), "匯入失敗");
            var imported = save.TankId;
            var second = save.CreateTank("原本的缸");
            Require(Mathf.Approximately(rig.Substrate.BackHeight, 0.10f) && Mathf.Approximately(rig.Substrate.SlopeExponent, 1.6f), "新魚缸應為場景原本的底床");
            Require(save.SwitchTank(imported) && Mathf.Approximately(rig.Substrate.BackHeight, 0.08f) && Mathf.Approximately(rig.Substrate.SlopeExponent, 1f),
                "切回匯入的魚缸時底床沒有恢復");
            // 舊存檔（版本 8，沒有底床欄位）：使用場景原本的底床。
            var legacy = save.Capture();
            legacy.substrateFront = 0f;
            legacy.substrateId = null;
            save.Apply(legacy);
            Require(Mathf.Approximately(rig.Substrate.BackHeight, 0.10f) && Mathf.Approximately(rig.Substrate.SlopeExponent, 1.6f), "舊存檔應使用場景原本的底床");
            var block = new MaterialPropertyBlock();
            rig.Substrate.GetComponent<Renderer>().GetPropertyBlock(block);
            Require(block.isEmpty, "舊存檔應清掉底床素材的覆寫");
            return "切換魚缸時底床跟著恢復（新魚缸為場景原本的底床），舊存檔使用場景原本的底床";
        }

        private static string FirstDifference(string a, string b)
        {
            var i = 0;
            while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
            var start = Mathf.Max(0, i - 80);
            return $"位置 {i}：…{a.Substring(start, Mathf.Min(160, a.Length - start))}… ≠ …{b.Substring(start, Mathf.Min(160, b.Length - start))}…";
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-159] " + message);
        }
    }
}

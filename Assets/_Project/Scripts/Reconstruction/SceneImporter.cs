using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Aquarium.Fish;
using Aquarium.Shop;
using Aquarium.Tank;
using UnityEngine;

namespace Aquarium.Reconstruction
{
    /// <summary>預覽：通過驗證的場景描述在目前魚缸的位置建構出的結果（純資料，尚未套用）。</summary>
    public sealed class SceneImportPreview
    {
        public AquariumSceneDescription Description;
        public SceneBuildResult Build;
        public SceneValidationReport Report;
        public bool CanApply => Build != null && Report != null && Report.CanApply;

        /// <summary>套用摘要：建立的項目、替代與警告（Editor 對話框與之後的確認畫面使用）。</summary>
        public string Summary()
        {
            var text = new StringBuilder();
            if (Build == null) return Report != null ? Report.ToString() : "沒有建構結果";
            var fish = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var spawn in Build.Fish)
            {
                fish.TryGetValue(spawn.CatalogId, out var count);
                fish[spawn.CatalogId] = count + 1;
            }
            text.Append($"魚 {Build.Fish.Count} 條");
            foreach (var pair in fish) text.Append($"（{pair.Key} ×{pair.Value}）");
            text.Append($"；造景 {Build.Layout.hardscape.Count} 件；水草 {Build.Layout.plants.Count} 株；底床 {Build.Substrate?.DisplayName}");
            text.Append($"；燈光 {SceneLook.LampKelvin(Description):F0} K ×{SceneLook.LampBrightness(Description):0.00}；單寧 {Description.water.tannin01:0.##}、濁度 {Description.water.turbidity01:0.##}");
            text.Append('\n').Append(Report);
            return text.ToString();
        }
    }

    /// <summary>還原點：套用前目前魚缸（整個存檔）的完整資料。</summary>
    public sealed class SceneRestorePoint
    {
        public string Json;
        public string FilePath;
        public DateTime CreatedAt;
    }

    /// <summary>
    /// 照片重建的匯入（AQ-159）：驗證 → 預覽 → 套用，套用是原子操作。
    ///
    /// 驗證與預覽只產生資料，不動目前的魚缸；套用前保留還原點（記憶體一份、存檔資料夾 restore-時間.json 一份，只保留最近一份），
    /// 再以 GameSave 既有的「收起目前魚缸、原地套用」流程取代目前魚缸的內容，成功後立即存檔；任何一步出錯都以還原點回復。
    /// 匯入的內容直接成為擁有的物品（不扣錢），設備為標準燈與圓桶過濾器（成熟的缸需要足夠的過濾，見 SceneLook.MatureFiltration）。
    /// </summary>
    public static class SceneImporter
    {
        public const string RestorePrefix = "restore-";
        /// <summary>匯入的魚缸安裝的設備（MVP 不辨識設備）。</summary>
        public static readonly string[] ImportedEquipment = { "equipment.light_standard", "equipment.filter_canister" };

        // 套用流程的步驟名稱（驗證以 stepHook 在指定步驟模擬錯誤）。
        public const string StepRestorePoint = "restore-point";
        public const string StepApply = "apply";
        public const string StepSave = "save";

        /// <summary>驗證的脈絡：辨識目錄、商店目錄與水質參數都取自遊戲中的系統。</summary>
        public static SceneValidationContext ContextFor(GameSave save) => new SceneValidationContext
        {
            Catalog = save != null ? save.RecognitionCatalog : null,
            Shop = save != null && save.Game != null ? save.Game.Catalog : null,
            Water = save != null && save.Quality != null ? save.Quality.Profile : null,
        };

        /// <summary>① 驗證：讀取 JSON 並檢查內容。</summary>
        public static SceneValidationReport Validate(string json, SceneValidationContext context, out AquariumSceneDescription description) =>
            SceneDescriptionValidator.ValidateJson(json, context, out description);

        /// <summary>
        /// ② 預覽：在目前魚缸的位置以照片的缸體尺寸建構（AQ-160：套用時缸體換成這個尺寸，缸底中心不變）。
        /// 場景沒有 TankDimensions 時，以目前的缸體尺寸建構並在差異超過 5% 時發警告。不修改場景。
        /// </summary>
        public static SceneImportPreview BuildPreview(AquariumSceneDescription description, GameSave save, SceneValidationReport report)
        {
            var preview = new SceneImportPreview { Description = description, Report = report ?? new SceneValidationReport() };
            if (description == null || !preview.Report.CanApply) return preview;
            var context = ContextFor(save);
            var bottom = Vector3.zero;
            if (save != null && save.Dimensions != null)
            {
                // 照片的缸體尺寸（已由驗證確認在支援範圍內）；換算成外部尺寸再取回內部尺寸，與套用後的缸完全一致。
                var dimensions = save.Dimensions;
                var outer = TankDimensions.ClampOuter(dimensions.OuterFromInner(description.tank.innerSizeM));
                var g = dimensions.GlassThickness;
                description.tank.innerSizeM = new Vector3(outer.x - g * 2f, outer.y - g, outer.z - g * 2f);
                bottom = dimensions.BottomCenter;
            }
            else if (save != null && save.Substrate != null)
            {
                bottom = save.Substrate.transform.position;
                var area = save.Substrate.Size;
                var size = description.tank.innerSizeM;
                if (Mathf.Abs(area.x - size.x) > size.x * 0.05f || Mathf.Abs(area.y - size.z) > size.z * 0.05f)
                    preview.Report.Warning("TANK_SIZE", "tank.innerSizeM",
                        $"照片的缸 {size.x * 100f:F0}×{size.z * 100f:F0} cm 與目前的缸 {area.x * 100f:F0}×{area.y * 100f:F0} cm 不同，暫以目前的缸體套用（位置依比例換算）");
                description.tank.innerSizeM = new Vector3(area.x, size.y, area.y);
            }
            preview.Build = SceneBuilder.Build(description, context.Catalog, context.Shop, bottom, preview.Report);
            return preview;
        }

        /// <summary>
        /// ③ 套用：保留還原點後取代目前魚缸的內容並存檔；失敗時以還原點回復並回傳 false（error 為原因）。
        /// stepHook 在每一步之前呼叫（驗證用來模擬錯誤）。
        /// </summary>
        public static bool Apply(SceneImportPreview preview, GameSave save, out SceneRestorePoint restorePoint, out string error, Action<string> stepHook = null, string restoreJson = null)
        {
            restorePoint = null;
            error = null;
            if (preview == null || !preview.CanApply)
            {
                error = "預覽沒有通過驗證，不能套用";
                return false;
            }
            if (save == null)
            {
                error = "場景中沒有 GameSave";
                return false;
            }

            try
            {
                stepHook?.Invoke(StepRestorePoint);
                restorePoint = CreateRestorePoint(save, restoreJson);
            }
            catch (Exception exception)
            {
                // 還原點都沒建立：目前的魚缸還沒有任何變動。
                error = "無法建立還原點：" + exception.Message;
                return false;
            }

            try
            {
                // 新建魚缸時還原點是建缸前的完整存檔，但套用目標仍是目前的新魚缸。
                var data = save.Capture();
                data.InjectTank(TankStateFor(preview, save, data));
                stepHook?.Invoke(StepApply);
                save.ApplySynced(data, false);
                stepHook?.Invoke(StepSave);
                if (!save.TrySaveNow(out var saveError)) throw new IOException(saveError);
                return true;
            }
            catch (Exception exception)
            {
                error = "套用失敗，已回復到套用前：" + exception.Message;
                try
                {
                    Restore(restorePoint, save);
                }
                catch (Exception restoreException)
                {
                    error += $"（回復也失敗：{restoreException.Message}；還原點保存在 {restorePoint.FilePath}）";
                }
                return false;
            }
        }

        /// <summary>④ 以還原點取代目前的狀態並存檔。</summary>
        public static void Restore(SceneRestorePoint restorePoint, GameSave save)
        {
            if (restorePoint == null || save == null) return;
            var data = JsonUtility.FromJson<GameSaveData>(restorePoint.Json);
            save.ApplySynced(data, false);
            if (!save.TrySaveNow(out var error)) throw new IOException("還原資料已套回記憶體，但無法寫入存檔：" + error);
        }

        /// <summary>讀取存檔資料夾中最近的還原點（Editor 的「Restore Before Import」使用）。</summary>
        public static SceneRestorePoint LatestRestorePoint(GameSave save)
        {
            var folder = Path.GetDirectoryName(save.FilePath);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
            var files = Directory.GetFiles(folder, RestorePrefix + "*.json");
            if (files.Length == 0) return null;
            Array.Sort(files, StringComparer.Ordinal);
            var path = files[files.Length - 1];
            return new SceneRestorePoint { Json = File.ReadAllText(path), FilePath = path, CreatedAt = File.GetLastWriteTimeUtc(path) };
        }

        private static SceneRestorePoint CreateRestorePoint(GameSave save, string restoreJson = null)
        {
            var data = save.Capture();
            var point = new SceneRestorePoint { Json = restoreJson ?? JsonUtility.ToJson(data), CreatedAt = DateTime.UtcNow };
            var folder = Path.GetDirectoryName(save.FilePath);
            Directory.CreateDirectory(folder);
            // 只保留最近一份。
            foreach (var old in Directory.GetFiles(folder, RestorePrefix + "*.json")) File.Delete(old);
            point.FilePath = Path.Combine(folder, $"{RestorePrefix}{point.CreatedAt:yyyyMMdd-HHmmss}.json");
            File.WriteAllText(point.FilePath, point.Json);
            return point;
        }

        /// <summary>匯入的魚缸層資料：設備、魚、成熟的水質、燈光、底床與造景；活體與造景的庫存在套用後依缸中內容同步。</summary>
        internal static GameSaveData.TankState TankStateFor(SceneImportPreview preview, GameSave save, GameSaveData current)
        {
            var scene = preview.Description;
            var build = preview.Build;
            var tank = new GameSaveData.TankState
            {
                elapsedHours = current.elapsedHours,
                hour = current.hour,
                timeScale = current.timeScale,
                paused = current.paused,
                lampKelvin = SceneLook.LampKelvin(scene),
                lampBrightness = SceneLook.LampBrightness(scene),
                substrateId = build.Substrate != null ? build.Substrate.CatalogId : scene.substrate.catalogId,
                substrateFront = build.SubstrateFront,
                substrateBack = build.SubstrateBack,
                substrateExponent = SceneBuildResult.SubstrateExponent,
                substrateUndulation = 0f,
                layout = build.Layout,
            };
            var dims = save.Dimensions;
            if (dims != null)
            {
                tank.tankSize = TankDimensions.ClampOuter(dims.OuterFromInner(scene.tank.innerSizeM));
                tank.waterLevel = scene.tank.waterLevel01;
            }
            var cycle = save.DayCycle;
            if (cycle != null && cycle.Profile != null) tank.hour = cycle.Profile.PeakHour;

            var shop = save.Game != null ? save.Game.Catalog : null;
            foreach (var id in ImportedEquipment)
                if (shop == null || shop.TryGet(id, out _)) tank.inventory.Add(new GameSaveData.InventoryEntry { id = id, count = 1 });

            foreach (var spawn in build.Fish)
                tank.fish.Add(new GameSaveData.FishEntry
                {
                    species = spawn.Profile.name,
                    position = spawn.Position,
                    rotation = spawn.Rotation,
                    seed = spawn.Seed,
                    health = 1f,
                    individualId = string.Empty,
                    nickname = string.Empty,
                    // 成熟的缸：魚是開缸時就在的。
                    hasEnteredAt = false,
                });

            var quality = save.Quality;
            if (quality != null && quality.Profile != null)
            {
                var inputs = SceneLook.EstimateInputs(build, quality.Profile, SceneLook.MatureFiltration, 0f, 1f);
                tank.water = SceneLook.MatureState(quality.Profile, inputs, cycle != null ? cycle.Profile : null, scene.water.tannin01, scene.water.turbidity01);
            }
            return tank;
        }
    }
}

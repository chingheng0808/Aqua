using System;
using System.Reflection;
using Aquarium.Aquascape;
using Aquarium.Plants;
using Aquarium.Simulation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 水草生長（AQ-131）的驗證：以固定步長檢查充足條件下逐段長大、在 GrowthHours 長成成株；光照或養分不足時停止並褪色、
    /// 恢復後繼續長且褪色消退；草皮需要強光（標準燈長得比高演色燈慢）；只有生長階段改變才標記重寫 GPU 資料；
    /// 生長進度存進造景資料並讀回一致，舊資料視為成株。不動到場景與資產。
    /// </summary>
    public static class ValidatePlantGrowth
    {
        private const float Step = 0.25f;
        private static readonly FieldInfo GrowthDirty = typeof(PlantField).GetField("growthDirty", BindingFlags.NonPublic | BindingFlags.Instance);

        [MenuItem("Aquarium/Validation/Validate Plant Growth")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行水草生長驗證。");
                return;
            }
            GameObject root = null;
            try
            {
                var rotala = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.RotalaPath);
                var carpet = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.EleocharisPath);
                var catalog = AssetDatabase.LoadAssetAtPath<AquascapeCatalog>(BuildAquascapeAssets.CatalogPath);
                Require(rotala != null && carpet != null && catalog != null, "請先執行 Build Plant Species 與 Build Aquascape Assets");
                Require(rotala.GrowthHours > 0f && carpet.LightRequirement > 1f, "水草沒有生長參數，請重新執行 Build Plant Species");

                root = new GameObject("__AQ131Validation") { hideFlags = HideFlags.HideAndDontSave };
                root.transform.position = new Vector3(1000f, 50f, 1000f);
                var field = new GameObject("Plants").AddComponent<PlantField>();
                field.transform.SetParent(root.transform, false);
                field.NewPlantImmaturity = 1f;
                for (var i = 0; i < 3; i++) field.Add(rotala, 0, root.transform.position + new Vector3(i * 0.03f, 0f, 0f), 0f, 1f, 0.5f);
                for (var i = 0; i < 3; i++) field.Add(carpet, 0, root.transform.position + new Vector3(i * 0.03f, 0f, 0.05f), 0f, 1f, 0.5f);
                field.NewPlantImmaturity = 0f;
                field.Add(rotala, 0, root.transform.position + new Vector3(0.2f, 0f, 0f), 0f, 1f, 0.5f);
                Require(field[0].immaturity == 1f && field[6].immaturity == 0f, "新種下的水草應依 NewPlantImmaturity 開始");
                Require(Mathf.Approximately(PlantField.GrowthScale(1f), PlantField.MinGrowthScale) && Mathf.Approximately(PlantField.GrowthScale(0f), 1f),
                    "生長大小應從 MinGrowthScale 到 1");

                var growth = root.AddComponent<PlantGrowth>();
                growth.Configure(field, null);
                const float premium = 1.35f, standard = 1f, dim = 0.3f, richNutrients = 0.2f;

                // 1. 只有生長階段改變才標記重寫。
                GrowthDirty.SetValue(field, false);
                field.SetImmaturity(0, 1f - 0.2f / PlantField.GrowthStages);
                Require(!(bool)GrowthDirty.GetValue(field), "階段內的小變化不應標記重寫");
                field.SetImmaturity(0, 1f - 1f / PlantField.GrowthStages);
                Require((bool)GrowthDirty.GetValue(field), "跨越生長階段時應標記重寫");
                field.SetImmaturity(0, 1f);

                // 2. 光照不足：不長並褪色。
                for (var t = 0f; t < 48f; t += Step) growth.Advance(Step, dim, richNutrients);
                Require(field[0].immaturity == 1f, "光照不足時有莖草不應生長");
                var rotalaIndex = IndexOf(field, rotala);
                Require(field.PaleOf(rotalaIndex) > 0.4f, $"光照不足 48 小時後應明顯褪色（{field.PaleOf(rotalaIndex):F2}）");

                // 3. 恢復充足條件：逐段長大、在 GrowthHours 左右長成、褪色消退；草皮在標準燈下長得較慢。
                var previous = field[0].immaturity;
                var hours = 0f;
                var halfway = -1f;
                while (field[0].immaturity > 0f && hours < rotala.GrowthHours * 2f)
                {
                    growth.Advance(Step, premium, richNutrients);
                    hours += Step;
                    Require(field[0].immaturity <= previous + 1e-6f, "生長不應倒退");
                    if (halfway < 0f && field[0].immaturity <= 0.5f) halfway = hours;
                    previous = field[0].immaturity;
                }
                Require(Mathf.Abs(hours - rotala.GrowthHours) <= Step + 1e-3f, $"條件充足時應在 {rotala.GrowthHours} 小時長成（實際 {hours} 小時）");
                Require(Mathf.Abs(halfway - rotala.GrowthHours * 0.5f) <= Step + 1e-3f, "生長應是線性逐段，不是跳變");
                Require(field.PaleOf(rotalaIndex) == 0f, "條件恢復後褪色應消退");
                var carpetPremium = field[3].immaturity;

                field.SetImmaturity(3, 1f);
                field.SetImmaturity(4, 1f);
                for (var t = 0f; t < 48f; t += Step) growth.Advance(Step, standard, richNutrients);
                var carpetStandard = field[3].immaturity;
                var expectedStandard = 1f - Mathf.Min(1f, standard / carpet.LightRequirement) * 48f / carpet.GrowthHours;
                Require(Mathf.Abs(carpetStandard - expectedStandard) < 0.01f, $"草皮在標準燈下的生長速度不符（{carpetStandard:F3}，預期 {expectedStandard:F3}）");
                Require(carpetPremium < carpetStandard, "草皮在高演色燈下應長得比標準燈快");

                // 4. 養分不足也停止。
                field.SetImmaturity(1, 0.8f);
                for (var t = 0f; t < 24f; t += Step) growth.Advance(Step, premium, 0.01f);
                Require(field[1].immaturity == 0.8f, "養分不足時不應生長");

                // 5. 造景資料存讀：生長進度一致；舊資料視為成株。
                var layout = AquascapeLayout.Capture(null, field);
                var json = JsonUtility.ToJson(layout);
                var restoredField = new GameObject("Restored").AddComponent<PlantField>();
                restoredField.transform.SetParent(root.transform, false);
                JsonUtility.FromJson<AquascapeLayout>(json).Apply(catalog, null, root.transform, restoredField);
                Require(restoredField.Count == field.Count, "讀回的水草數量不一致");
                for (var i = 0; i < field.Count; i++)
                    Require(Mathf.Abs(restoredField[i].immaturity - field[i].immaturity) < 1e-6f, $"第 {i} 株的生長進度沒有還原");
                var legacyField = new GameObject("Legacy").AddComponent<PlantField>();
                legacyField.transform.SetParent(root.transform, false);
                JsonUtility.FromJson<AquascapeLayout>(json.Replace("\"immaturity\"", "\"unusedGrowth\"")).Apply(catalog, null, root.transform, legacyField);
                for (var i = 0; i < legacyField.Count; i++) Require(legacyField[i].immaturity == 0f, "舊資料的水草應為成株");

                Debug.Log($"[AQ-131] 水草生長驗證通過：光照不足 48 小時不長且褪色 {field.PaleOf(rotalaIndex):F2}→恢復後消退；條件充足時紅蝴蝶 {hours:F1} 小時長成（一半在 {halfway:F1} 小時，逐段不倒退）；" +
                          $"草皮 48 小時在標準燈剩 {carpetStandard:P0}、高演色燈長得更快；養分不足時停止；只有跨越生長階段才重寫 GPU 資料；造景資料存讀一致、舊資料為成株");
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

        private static int IndexOf(PlantField field, PlantProfile profile)
        {
            for (var i = 0; i < field.Species.Count; i++) if (field.Species[i] == profile) return i;
            return -1;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-131] " + message);
        }
    }
}

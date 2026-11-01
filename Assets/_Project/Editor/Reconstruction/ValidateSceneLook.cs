using System;
using System.IO;
using Aquarium.Editor.Setup;
using Aquarium.Lighting;
using Aquarium.Reconstruction;
using Aquarium.Shop;
using Aquarium.Simulation;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Reconstruction
{
    /// <summary>
    /// 場景描述的燈光、水色與成熟狀態驗證（AQ-158），不更動場景與資產：
    /// ① 三組燈光與水色：日夜週期白天的色溫、強度倍率、單寧與濁度正確，沒有設定時與原本的日夜曲線完全相同；
    /// ② 以 mature 匯入範例（標準燈＋圓桶過濾器）後固定步長模擬 7 個遊戲日（每天餵一次）：養分、藻類、濁度都在壓力門檻以下且幾乎不漂移，魚的健康 ≥ 0.9；
    /// ③ 存檔版本 8 的燈光欄位往返，舊存檔為預設燈光。
    /// </summary>
    public static class ValidateSceneLook
    {

        [MenuItem("Aquarium/Validation/Validate Scene Look")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行場景外觀驗證。");
                return;
            }
            try
            {
                var context = SceneDescriptionContext.Load();
                var light = AssetDatabase.LoadAssetAtPath<DayCycleProfile>(BuildShowcaseScene.DayCyclePath);
                Require(light != null, "找不到日夜週期設定 " + BuildShowcaseScene.DayCyclePath);
                var lighting = ValidateLighting(light);
                var mature = ValidateMature(context, light);
                var save = ValidateSave();
                Debug.Log($"[AQ-158] 場景外觀驗證通過：{lighting}；{mature}；{save}");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
        }

        private static AquariumSceneDescription Example()
        {
            var report = new SceneValidationReport();
            var scene = SceneDescriptionJson.Read(File.ReadAllText($"{SceneDescriptionContext.ExamplesFolder}/example-complete.json"), report);
            Require(scene != null, "讀不到 example-complete");
            return scene;
        }

        private static string ValidateLighting(DayCycleProfile light)
        {
            // 預設參數與原本的曲線逐位元相同。
            for (var h = 0f; h < 24f; h += 0.5f)
            {
                var a = light.Evaluate(h);
                var b = light.Evaluate(h, 0f, 1f);
                Require(a.Kelvin == b.Kelvin && a.Intensity == b.Intensity && a.LightColor == b.LightColor, "沒有照片燈光時日夜曲線改變了");
            }

            var cases = new[] { (5000f, 0.5f, 0.6f, 0.3f), (7000f, 0.75f, 0.1f, 0.05f), (12000f, 1f, 0f, 0f) };
            var peak = light.PeakHour;
            var peakIntensity = light.Evaluate(peak).Intensity;
            var cycleObject = new GameObject("__AQ158DayCycle") { hideFlags = HideFlags.HideAndDontSave };
            // AquariumDayCycle.Apply 會改 RenderSettings 的環境光：驗證後還原，不弄髒開啟中的場景。
            var ambient = RenderSettings.ambientLight;
            var probe = RenderSettings.ambientProbe;
            try
            {
                var cycle = cycleObject.AddComponent<AquariumDayCycle>();
                var serialized = new SerializedObject(cycle);
                serialized.FindProperty("profile").objectReferenceValue = light;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                foreach (var (kelvin, intensity, tannin, turbidity) in cases)
                {
                    var scene = Example();
                    scene.lighting.colorTempK = kelvin;
                    scene.lighting.intensity01 = intensity;
                    scene.water.tannin01 = tannin;
                    scene.water.turbidity01 = turbidity;
                    SceneLook.ApplyLighting(scene, cycle);
                    var expectedKelvin = Mathf.Clamp(kelvin, SceneDescriptionValidator.MinColorTempK, SceneDescriptionValidator.MaxColorTempK);
                    Require(Mathf.Abs(cycle.Hour - peak) < 1e-4f, "匯入後應設在燈具最亮的時刻");
                    Require(Mathf.Abs(cycle.State.Kelvin - expectedKelvin) < 1f, $"白天色溫應為 {expectedKelvin} K，實際 {cycle.State.Kelvin:F1} K");
                    Require(Mathf.Abs(cycle.State.Intensity - peakIntensity * SceneLook.LampBrightness(scene)) < 1e-4f, "燈光強度倍率不正確");
                    // 日出（曲線上比白天暖的時刻）仍然比白天暖。
                    var morning = light.Evaluate(peak - 4f, cycle.LampKelvin, cycle.LampBrightness);
                    Require(light.Evaluate(peak - 4f).Kelvin >= light.PeakKelvin || morning.Kelvin < cycle.State.Kelvin, "日出相對變暖的程度沒有保留");

                    var state = SceneLook.MatureState(AssetDatabase.LoadAssetAtPath<WaterQualityProfile>("Assets/_Project/Data/Simulation/WaterQuality_Default.asset"),
                        new WaterQualityInputs { Filtration = SceneLook.MatureFiltration, LightScale = 1f }, light, scene.water.tannin01, scene.water.turbidity01);
                    Require(Mathf.Approximately(state.tannin, tannin) && Mathf.Approximately(state.turbidity, turbidity), "單寧或濁度沒有採用照片的值");
                }
                Require(Mathf.Approximately(SceneLook.LampBrightness(new AquariumSceneDescription { lighting = { intensity01 = SceneLook.NeutralIntensity } }), 1f),
                    "照片的典型亮度應對應原本的燈光");
            }
            finally
            {
                Object.DestroyImmediate(cycleObject);
                RenderSettings.ambientLight = ambient;
                RenderSettings.ambientProbe = probe;
            }
            return $"三組燈光與水色正確（白天 {light.PeakHour:F1} 時的色溫、強度倍率、單寧、濁度；12000 K 夾在 10000 K），沒有照片燈光時日夜曲線不變";
        }

        private static string ValidateMature(SceneValidationContext context, DayCycleProfile light)
        {
            var profile = context.Water;
            var scene = Example();
            var build = SceneBuilder.Build(scene, context.Catalog, context.Shop, Vector3.zero);
            var inputs = SceneLook.EstimateInputs(build, profile, SceneLook.MatureFiltration, 0f, 1f);
            Require(inputs.Wood > 0f && inputs.FishLoad > 0f && inputs.PlantCover > 0f, "外部條件沒有估計出魚、水草與沉木");
            var state = SceneLook.MatureState(profile, inputs, light, scene.water.tannin01, scene.water.turbidity01);
            Require(state.glassDirt == 0f && state.hoursSinceFed == 0f && state.tannin == scene.water.tannin01, "成熟狀態的玻璃應乾淨、剛餵過、單寧為照片的值");

            // 匯入後照常模擬 7 天：單寧與濁度不再固定，每天餵一次。
            var start = state;
            var health = new float[build.Fish.Count];
            for (var i = 0; i < health.Length; i++) health[i] = 1f;
            var step = profile.stepHours;
            var clock = SceneLook.FeedingHour;
            var worst = start;
            var minHealth = 1f;
            for (var i = 0; i < Mathf.CeilToInt(7 * 24f / step); i++)
            {
                // 成熟狀態是剛餵過：第一次餵食在隔天。
                if (i > 0 && clock >= SceneLook.FeedingHour - step * 0.5f && clock < SceneLook.FeedingHour + step * 0.5f) WaterQualityModel.Feed(ref state, profile, 1f);
                WaterQualityModel.Step(ref state, inputs, profile, Mathf.Clamp01(light.Evaluate(clock + step * 0.5f).Intensity), step);
                var target = WaterQualityModel.HealthTarget(state, inputs, profile);
                for (var f = 0; f < health.Length; f++)
                {
                    health[f] = WaterQualityModel.StepHealth(health[f], target, 0.5f, profile, step);
                    minHealth = Mathf.Min(minHealth, health[f]);
                }
                worst.nutrients = Mathf.Max(worst.nutrients, state.nutrients);
                worst.algae = Mathf.Max(worst.algae, state.algae);
                worst.turbidity = Mathf.Max(worst.turbidity, state.turbidity);
                clock = Mathf.Repeat(clock + step, 24f);
            }
            Require(worst.nutrients < profile.nutrientStress.x && worst.algae < profile.algaeStress.x && worst.turbidity < profile.turbidityStress.x,
                $"7 天內水質超過壓力門檻：養分 {worst.nutrients:F3}、藻類 {worst.algae:F3}、濁度 {worst.turbidity:F3}");
            Require(Mathf.Abs(state.nutrients - start.nutrients) < 0.02f && Mathf.Abs(state.algae - start.algae) < 0.02f,
                $"成熟狀態不穩定：7 天後養分 {start.nutrients:F3}→{state.nutrients:F3}、藻類 {start.algae:F3}→{state.algae:F3}");
            Require(minHealth >= 0.9f, $"魚的健康低於 0.9（{minHealth:F3}）");
            return $"mature 匯入（魚 {build.Fish.Count} 條、水草 {build.Layout.plants.Count} 株、沉木 {inputs.Wood:F1}、圓桶過濾器）7 天：養分 {start.nutrients:F3}→{state.nutrients:F3}、" +
                   $"藻類 {start.algae:F3}→{state.algae:F3}、最高濁度 {worst.turbidity:F3}、單寧 {start.tannin:F2}→{state.tannin:F2}，都在門檻以下；魚的最低健康 {minHealth:F3}";
        }

        private static string ValidateSave()
        {
            var data = new GameSaveData { lampKelvin = 6000f, lampBrightness = 0.8f };
            var tank = data.ExtractTank();
            Require(Mathf.Approximately(tank.lampKelvin, 6000f) && Mathf.Approximately(tank.lampBrightness, 0.8f), "取出魚缸時燈光欄位遺失");
            var other = new GameSaveData();
            other.InjectTank(tank);
            Require(Mathf.Approximately(other.lampKelvin, 6000f) && Mathf.Approximately(other.lampBrightness, 0.8f), "放回魚缸時燈光欄位遺失");
            var round = JsonUtility.FromJson<GameSaveData>(JsonUtility.ToJson(other));
            Require(Mathf.Approximately(round.lampKelvin, 6000f) && round.version == GameSaveData.CurrentVersion && GameSaveData.CurrentVersion >= 8, "存檔往返後燈光欄位遺失");
            // 版本 7 的存檔沒有燈光欄位：預設燈光。
            var old = JsonUtility.FromJson<GameSaveData>("{\"version\":7,\"money\":10,\"hour\":12}");
            Require(old.lampKelvin == 0f && Mathf.Approximately(old.lampBrightness, 1f), "舊存檔應為預設燈光");
            var oldTank = JsonUtility.FromJson<GameSaveData.TankState>("{\"hour\":12}");
            Require(Mathf.Approximately(oldTank.lampBrightness, 1f), "舊的魚缸資料應為預設燈光");
            var zero = new GameSaveData { lampBrightness = 0f };
            other.InjectTank(zero.ExtractTank());
            Require(JsonUtility.FromJson<GameSaveData>(JsonUtility.ToJson(other)).lampBrightness == 0f, "AQ-174：零亮度在魚缸層與 JSON 往返後應保留");
            var ambient = RenderSettings.ambientLight;
            var probe = RenderSettings.ambientProbe;
            var previousRoot = SaveSlots.RootOverride;
            var root = Path.Combine(Path.GetTempPath(), "aq174-" + Guid.NewGuid().ToString("N"));
            ValidateSceneImport.ImportRig rig = null;
            try
            {
                SaveSlots.RootOverride = root;
                rig = new ValidateSceneImport.ImportRig(new Vector3(2300f, 50f, 2300f));
                rig.Rig.Save.CapturePristine();
                zero = rig.Rig.Save.Capture();
                zero.lampBrightness = 0f;
                rig.Rig.Save.Apply(JsonUtility.FromJson<GameSaveData>(JsonUtility.ToJson(zero)));
                Require(rig.Cycle.LampBrightness == 0f, "AQ-174：套用存檔後零亮度被改變");
                var originalTank = rig.Rig.Save.TankId;
                rig.Rig.Save.CreateTank("其他缸");
                Require(rig.Rig.Save.SwitchTank(originalTank) && rig.Cycle.LampBrightness == 0f, "AQ-174：切缸後零亮度被改變");
                zero.version = 7;
                rig.Rig.Save.Apply(zero);
                Require(rig.Cycle.LampBrightness == 1f, "AQ-174：版本 7 的舊存檔應使用預設亮度");
                Debug.Log("[AQ-174] 零亮度的 JSON、魚缸層、實際套用與切缸保留，舊版預設亮度驗證通過");
            }
            finally
            {
                rig?.Dispose();
                SaveSlots.RootOverride = previousRoot;
                if (Directory.Exists(root)) Directory.Delete(root, true);
                RenderSettings.ambientLight = ambient;
                RenderSettings.ambientProbe = probe;
            }
            return "存檔（版本 8 起）的燈光欄位在取出、放回、JSON 往返後都正確，舊存檔為預設燈光";
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-158] " + message);
        }
    }
}

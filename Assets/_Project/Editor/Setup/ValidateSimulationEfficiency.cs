using System;
using System.Collections.Generic;
using System.Reflection;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Simulation;
using Aquarium.Tank;
using Unity.Profiling;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>低頻水質收集與魚推水草的配置回歸；只建立暫時物件，不修改場景與資產。</summary>
    public static class ValidateSimulationEfficiency
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

        [MenuItem("Aquarium/Validation/Validate Simulation Efficiency")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行模擬效率驗證。");
                return;
            }
            var reports = new List<string>();
            var errors = new List<string>();
            Check("配置量測正控制", ValidateAllocationRecorder, reports, errors);
            Check("水質配置", ValidateWaterAllocations, reports, errors);
            Check("水質 API 與死亡", ValidateWaterSemantics, reports, errors);
            Check("魚推水草配置與解析度", ValidatePushAllocations, reports, errors);
            if (errors.Count > 0) Debug.LogError("[SimulationEfficiency] 驗證失敗：\n" + string.Join("\n", errors));
            else Debug.Log("[SimulationEfficiency] 驗證通過：\n" + string.Join("\n", reports));
        }

        private static void Check(string name, Func<string> validate, List<string> reports, List<string> errors)
        {
            try { reports.Add(name + "：" + validate()); }
            catch (Exception exception) { errors.Add(name + "：" + exception.Message); }
        }

        private static string ValidateWaterAllocations()
        {
            var root = new GameObject("__SimulationEfficiencyWater") { hideFlags = HideFlags.HideAndDontSave };
            var profile = ScriptableObject.CreateInstance<WaterQualityProfile>();
            var hardscape = root.AddComponent<HardscapeObject>();
            // 編輯模式不會呼叫一般 MonoBehaviour.OnEnable，明確加入正式使用的登記表。
            typeof(HardscapeObject).GetMethod("OnEnable", Flags).Invoke(hardscape, null);
            try
            {
                profile.stepHours = 1f;
                var quality = root.AddComponent<WaterQuality>();
                quality.Configure(profile, null, null, null, null, root.transform);
                var idle = AllocationEvents(() => quality.AdvanceHours(0.0001f));
                var inputs = AllocationEvents(() => quality.GatherInputs());
                var rating = AllocationEvents(() => quality.GatherRatingInputs());
                Require(quality.ElapsedHours == 0.0, "未達積分步長卻推進了水質");
                Require(idle == 0 && inputs == 0 && rating == 0,
                    $"暖機後 32 次呼叫仍有 GC.Alloc：未達步長 {idle} 次、GatherInputs {inputs} 次、GatherRatingInputs {rating} 次");
                return "未達積分步長與即時輸入 API 暖機後各 32 次均為 0 次 GC.Alloc";
            }
            finally
            {
                typeof(HardscapeObject).GetMethod("OnDisable", Flags).Invoke(hardscape, null);
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(profile);
            }
        }

        private static string ValidateWaterSemantics()
        {
            var root = new GameObject("__SimulationEfficiencyFish") { hideFlags = HideFlags.HideAndDontSave };
            root.transform.position = new Vector3(800f, 50f, 800f);
            var profile = ScriptableObject.CreateInstance<WaterQualityProfile>();
            var species = ScriptableObject.CreateInstance<FishProfile>();
            var randomState = UnityEngine.Random.state;
            var school = root.AddComponent<FishSchool>();
            try
            {
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, 0.05f, 0.03f);
                school.Configure(bounds);
                var quality = root.AddComponent<WaterQuality>();
                quality.Configure(profile, null, null, school, null, root.transform);
                var first = AddFish(root.transform, school, species, 1);
                quality.AdvanceHours(profile.stepHours);
                Require(first.TryGetComponent<FishHealth>(out var firstHealth), "積分前沒有替示範魚補建 FishHealth");
                firstHealth.Value = 0.4f;
                var second = AddFish(root.transform, school, species, 2);
                var secondHealth = second.gameObject.AddComponent<FishHealth>();
                secondHealth.Value = 0.8f;
                quality.AdvanceHours(0.001f);
                Require(Mathf.Abs(quality.AverageHealth - 0.6f) < 1e-5f, "未達步長時，新加入魚的平均健康不正確");
                school.Unregister(first);
                quality.AdvanceHours(0.001f);
                Require(Mathf.Abs(quality.AverageHealth - 0.8f) < 1e-5f, "未達步長時，平均健康仍包含移出的魚");
                var before = quality.State;
                var gathered = quality.GatherRatingInputs();
                Require(gathered.FishCount == 1 && Mathf.Abs(gathered.AverageHealth - 0.8f) < 1e-5f &&
                        quality.GatherInputs().FishLoad > 0f && quality.State.nutrients == before.nutrients,
                    "即時輸入／評分 API 沒有反映目前魚群，或改變水質");

                profile.deathHours = profile.stepHours;
                secondHealth.Value = 0.01f;
                quality.OverrideInputs(new WaterQualityInputs { LightScale = 1f });
                quality.State = new WaterQualityState { turbidity = 1f, algae = 1f, nutrients = 1f, hoursSinceFed = 500f };
                quality.AdvanceHours(profile.stepHours);
                Require(second.TryGetComponent<FishCorpse>(out var corpse) && school.Count == 0,
                    "到達積分步長後沒有處理死亡／魚群註銷");
                corpse.HoursInTank = profile.corpseHours;
                corpse.Step(profile.minCorpseSeconds);
                quality.AdvanceHours(0.001f);
                Require(corpse == null, "未達下一積分步長時，已滿遊戲留置時間與實際秒數的死魚未移除");
                Require(Mathf.Approximately(quality.AverageHealth, 1f), "沒有魚時平均健康應為 1");
                return "積分補建健康、增減魚即時統計、評分只讀、死亡及未積分時的死魚清理均正確";
            }
            finally
            {
                var corpses = FishCorpse.All;
                for (var i = corpses.Count - 1; i >= 0; i--)
                    if (corpses[i] != null && corpses[i].School == school) corpses[i].Remove();
                school.ReleaseBuffers();
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(profile);
                Object.DestroyImmediate(species);
                UnityEngine.Random.state = randomState;
            }
        }

        private static FishAgent AddFish(Transform root, FishSchool school, FishProfile profile, int seed)
        {
            var go = new GameObject("Fish" + seed) { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(root, false);
            go.AddComponent<MeshRenderer>();
            var motor = go.AddComponent<FishMotor>();
            motor.Configure(profile, seed, false);
            var agent = go.AddComponent<FishAgent>();
            agent.Configure(school, seed);
            school.Register(agent);
            return agent;
        }

        private static string ValidatePushAllocations()
        {
            var root = new GameObject("__SimulationEfficiencyPush") { hideFlags = HideFlags.HideAndDontSave };
            var driver = root.AddComponent<PlantFishPush>();
            var oldTexture = Shader.GetGlobalTexture("_AquaFishPush");
            var oldMin = Shader.GetGlobalVector("_AquaFishPushMin");
            var oldSize = Shader.GetGlobalVector("_AquaFishPushSize");
            try
            {
                var compute = AssetDatabase.LoadAssetAtPath<ComputeShader>(BuildAquascapeScene.FishPushShaderPath);
                Require(compute != null, "找不到 FishPush.compute");
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.6f, 0.3f, 0.3f), 0.008f, 0f, 0.03f);
                driver.Configure(compute, null, bounds);
                typeof(PlantFishPush).GetField("resolution", Flags).SetValue(driver, new Vector3Int(4, 4, 4));
                var allocated = AllocationEvents(() => driver.Step(1f / 30f, 0));

                // 改解析度後，舊尺寸以外的格子也必須得到更新，避免快取了過期的 shader GridSize。
                typeof(PlantFishPush).GetField("resolution", Flags).SetValue(driver, new Vector3Int(8, 4, 4));
                driver.Step(0f, 0);
                var area = driver.Area;
                var cell = area.min + Vector3.Scale(area.size, new Vector3(7.5f / 8f, 0.5f / 4f, 0.5f / 4f));
                driver.SetBodies(new[] { new Vector4(cell.x, cell.y, cell.z, 0.04f) }, new[] { new Vector4(1f, 0f, 0f, 0.08f) });
                driver.Step(1f / 30f, 1);
                var readback = AsyncGPUReadback.Request(driver.Latest, 0, TextureFormat.RGBAHalf);
                readback.WaitForCompletion();
                Require(!readback.hasError && driver.Latest.width == 8, "解析度改變後擾動貼圖未正確重建／讀回");
                Require(Mathf.HalfToFloat(readback.GetData<ushort>(0)[7 * 4 + 1]) > 0.5f,
                    "解析度改變後，舊尺寸外的格子沒有更新");
                Require(allocated == 0, $"暖機後 32 次擾動更新仍有 {allocated} 次 GC.Alloc");
                return "暖機後 32 次更新為 0 次 GC.Alloc，解析度由 4×4×4 改為 8×4×4 後新格子有推力";
            }
            finally
            {
                driver.ReleaseResources();
                Object.DestroyImmediate(root);
                Shader.SetGlobalTexture("_AquaFishPush", oldTexture);
                Shader.SetGlobalVector("_AquaFishPushMin", oldMin);
                Shader.SetGlobalVector("_AquaFishPushSize", oldSize);
            }
        }

        private static string ValidateAllocationRecorder()
        {
            var emptyEvents = AllocationEvents(() => { });
            Require(emptyEvents == 0, $"GC.Alloc 空操作負控制出現 {emptyEvents} 次事件，量測受到干擾");
            var events = AllocationEvents(() => GC.KeepAlive(new byte[1024]));
            Require(events >= 32, $"GC.Alloc 正控制未捕捉到 32 個陣列配置（只有 {events} 次），不可用此環境宣稱零配置");
            return $"空操作 0 次、32 個陣列配置捕捉到 {events} 次 GC.Alloc";
        }

        private static int AllocationEvents(Action action)
        {
            for (var i = 0; i < 8; i++) action();
            // 此 Unity／Mono 的 GC.GetAllocatedBytesForCurrentThread 正控制仍回傳 0；
            // 不合併幀內樣本，直接計算目前執行緒的 GC.Alloc 事件。
            using var recorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC.Alloc", 4096,
                ProfilerRecorderOptions.StartImmediately | ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
            for (var i = 0; i < 32; i++) action();
            recorder.Stop();
            Require(recorder.Valid, "GC.Alloc recorder 無效");
            return recorder.Count;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}

using System.Collections.Generic;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Tank;
using Unity.Profiling;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 造景滿載效能量測（AQ-73）：Play 中執行，先把場景補到階段 5 的滿載配置
    /// （4 顆石頭、2 根沉木、300 株有莖草、100 株苦草、3,000 叢草皮、100 條魚；只改執行期，不動場景檔與存檔），
    /// 暖機 120 幀後分兩段量測：
    /// 1. 不限幀率 600 幀：看餘裕。驗收以這段幀間隔的 p95 為準（AQ-105）：p95 ≤ 16.7 ms 即有 60 fps 的餘裕。
    ///    不受限幀器影響；在 60 Hz 螢幕上偶爾會出現剛好 16.7／33 ms 的等待畫面緩衝，只影響 p99 與最差值，不代表掉幀。
    ///    （FrameTiming 的主執行緒時間扣掉等待 Present、或 PlayerLoop marker 在 Editor 中都混著等待，不能當工作時間。）
    /// 2. 鎖 60 fps 600 幀（Application.targetFrameRate，Editor 的軟體限幀器）：超過 20 ms 的幀計為掉幀，只做參考 ——
    ///    限幀器會和螢幕刷新互相干擾，同樣的負載連量三次可以從 1 跳到 67（AQ-105），不能拿來判斷效能回退。
    /// 超過 1 秒的異常長幀（多半是 Editor 暫停、失焦或編譯）不列入統計，輸出中標出並提示重量。
    /// 連續滿載量測會讓主機升溫降頻（AQ-105 連量三次 p95 8.4 → 14.6 → 27.6 ms），輸出比較同一段前後半的 p50 提示；
    /// 判斷效能回退時請冷機後量一次，與冷機時的基準比較，不要連續重跑。
    ///
    /// 輸出：兩段的幀間隔（平均／p95／最差、掉幀數）、FrameTimingManager 的 CPU 主執行緒／Render 執行緒／GPU 時間、
    /// 各系統 marker（FishSchool、水草提交、流場烘焙與上傳）的主執行緒時間，以及水草與魚群自己的 GC 配置和 Editor 全幀 GC。
    /// Editor 須在前景，並關閉 Frame Debugger 視窗（開著會讓每幀多出十幾毫秒）；結果隨機器、溫度與負載而異。
    /// Metal 上 GPU recorder 與 FrameTiming 的 GPU 時間在 Editor 裡都不可靠，要比較兩種設定請在同一次 Play 中交替切換量測。
    /// </summary>
    [InitializeOnLoad]
    public static class ProfileAquascape
    {
        public const int TargetStem = 300, TargetRibbon = 100, TargetCarpet = 3000, TargetFish = 100;
        private const int WarmupFrames = 120, MeasureFrames = 600, LockedWarmupFrames = 60, LockedFrameRate = 60;
        /// <summary>鎖 60 fps 時，幀間隔超過這個值（一次以上的螢幕更新）才算掉幀。</summary>
        private const float DroppedFrameMs = 20f;
        /// <summary>60 fps 的幀預算。</summary>
        private const float BudgetMs = 1000f / 60f;
        /// <summary>超過這個值的幀視為 Editor 暫停或失焦，不列入統計（AQ-105）。</summary>
        private const float StallMs = 1000f;
        private const string Tag = "[AQ-73]";

        private static readonly string[] Markers =
        {
            "Aquarium.FishSchool.Update", "Aquarium.FishSchool.LateUpdate",
            "Aquarium.PlantField.Submit", "Aquarium.WaterFlow.Rebuild", "Aquarium.WaterFlow.Upload",
        };

        private static ProfilerRecorder[] markerRecorders;
        private static ProfilerRecorder mainRecorder, gcRecorder;
        private static readonly FrameTiming[] timings = new FrameTiming[1];
        private static Aquarium.Settings.PlayerGraphicsSettings.FrameRateOverride frameRateOverride;
        private static FishSchool school;
        private static PlantField plants;
        private static int frames, lastFrame, previousTargetFrameRate;
        private static double[] markerTotals;
        private static double mainTotal, cpuMainTotal, cpuRenderTotal, gpuTotal;
        private static int gpuSamples;
        private static readonly List<float> intervals = new List<float>();
        private static readonly List<float> lockedIntervals = new List<float>();
        private static int stalls;
        private static bool locked;
        private static long ownGc, globalGc;
        private static bool ownGcValid;
        public static bool Running { get; private set; }
        public static string LastReport { get; private set; }
        /// <summary>最近一次量測中鎖 60 fps 時的掉幀數（參考，受 Editor 限幀器抖動影響）。</summary>
        public static int LastDroppedFrames { get; private set; }
        /// <summary>最近一次量測中不限幀率段幀間隔的 p95（ms），驗收指標。</summary>
        public static float LastLoadP95 { get; private set; }

        static ProfileAquascape()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.playModeStateChanged += state => { if (state == PlayModeStateChange.ExitingPlayMode) Stop(); };
        }

        [MenuItem("Aquarium/Validation/Profile Aquascape (Play Mode)")]
        public static void Begin() => Begin(true);

        /// <summary>fullLoad 為 false 時不補滿載配置，量測目前場景（調校實驗用）。</summary>
        public static void Begin(bool fullLoad)
        {
            if (!EditorApplication.isPlaying) { Debug.LogWarning($"{Tag} 請先開啟 AquariumAquascape 並進入 Play。"); return; }
            Stop();
            school = Object.FindAnyObjectByType<FishSchool>();
            plants = Object.FindAnyObjectByType<PlantField>();
            if (school == null || plants == null) { Debug.LogWarning($"{Tag} 場景中沒有 FishSchool 或 PlantField，請先 Build Aquascape Scene。"); return; }
            var added = fullLoad ? ApplyFullLoad(school, plants) : "不補滿載配置";

            markerRecorders = new ProfilerRecorder[Markers.Length];
            for (var i = 0; i < Markers.Length; i++) markerRecorders[i] = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, Markers[i], 1);
            mainRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1);
            gcRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
            markerTotals = new double[Markers.Length];
            mainTotal = cpuMainTotal = cpuRenderTotal = gpuTotal = 0;
            gpuSamples = 0;
            ownGc = globalGc = 0;
            ownGcValid = true;
            intervals.Clear();
            lockedIntervals.Clear();
            stalls = 0;
            locked = false;
            frames = -WarmupFrames;
            lastFrame = -1;
            // 量測期間不限制幀率（等同 Aquarium/Dev/Frame Limit/不限制），結束後還原。
            previousTargetFrameRate = Application.targetFrameRate;
            var graphics = Aquarium.Settings.PlayerGraphicsSettings.Active;
            frameRateOverride = graphics != null ? graphics.OverrideFrameRate(-1) : null;
            if (frameRateOverride == null) Application.targetFrameRate = -1;
            Running = true;
            EditorApplication.update += Sample;
            Debug.Log($"{Tag} 開始量測：{added}；暖機 {WarmupFrames} 幀後量測不限幀率與鎖 {LockedFrameRate} fps 各 {MeasureFrames} 幀（約 20 秒），請讓 Editor 保持在前景。");
        }

        /// <summary>把場景補到滿載配置（固定種子）；回傳補上的數量說明。</summary>
        public static string ApplyFullLoad(FishSchool fishSchool, PlantField field)
        {
            var substrate = SubstrateHeightfield.Find(field.transform.position) ?? Object.FindAnyObjectByType<SubstrateHeightfield>();
            var catalog = AquascapeMode.Current != null ? AquascapeMode.Current.Catalog : null;
            PlantProfile stem = null, ribbon = null, carpet = null;
            var sources = new List<PlantProfile>(field.Species);
            if (catalog != null) sources.AddRange(catalog.Plants);
            foreach (var profile in sources)
            {
                if (profile == null) continue;
                if (profile.Kind == PlantKind.Stem && stem == null) stem = profile;
                if (profile.Kind == PlantKind.Ribbon && ribbon == null) ribbon = profile;
                if (profile.Kind == PlantKind.Carpet && carpet == null) carpet = profile;
            }
            var random = new System.Random(73);
            var half = substrate != null ? substrate.Size * 0.5f : new Vector2(0.44f, 0.21f);
            var origin = substrate != null ? substrate.transform.position : field.transform.position;
            // 深度帶（z 由前到後的比例）：草皮前 55 %、有莖草中段、苦草後 25 %。
            var stemAdded = TopUp(field, substrate, stem, TargetStem, random, origin, half, 0.35f, 0.8f);
            var ribbonAdded = TopUp(field, substrate, ribbon, TargetRibbon, random, origin, half, 0.75f, 0.98f);
            var carpetAdded = TopUp(field, substrate, carpet, TargetCarpet, random, origin, half, 0.02f, 0.55f);

            var fishAdded = 0;
            var agents = Object.FindObjectsByType<FishAgent>();
            System.Array.Sort(agents, (a, b) => string.CompareOrdinal(a.name, b.name));
            if (agents.Length > 0 && fishSchool.SwimBounds != null)
            {
                var bounds = fishSchool.SwimBounds.WorldBounds;
                for (var i = fishSchool.Count; i < TargetFish; i++)
                {
                    var source = agents[i % agents.Length];
                    var position = new Vector3(
                        Mathf.Lerp(bounds.min.x + 0.05f, bounds.max.x - 0.05f, (float)random.NextDouble()),
                        Mathf.Lerp(bounds.center.y, bounds.max.y - 0.05f, (float)random.NextDouble()),
                        Mathf.Lerp(bounds.min.z + 0.05f, bounds.max.z - 0.05f, (float)random.NextDouble()));
                    var clone = Object.Instantiate(source.gameObject, position, Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f), source.transform.parent);
                    clone.name = $"{source.name}_Load{i}";
                    fishAdded++;
                }
            }
            return $"補上有莖草 {stemAdded}、苦草 {ribbonAdded}、草皮 {carpetAdded}、魚 {fishAdded}（水草共 {field.Count} 株、魚 {fishSchool.Count} 條、造景物 {HardscapeObject.Active.Count} 件）";
        }

        private static int TopUp(PlantField field, SubstrateHeightfield substrate, PlantProfile profile, int target, System.Random random,
            Vector3 origin, Vector2 half, float zFrom, float zTo)
        {
            if (profile == null) return 0;
            var index = -1;
            for (var i = 0; i < field.Species.Count; i++) if (field.Species[i] == profile) index = i;
            var missing = target - (index >= 0 ? field.CountOf(index) : 0);
            for (var i = 0; i < missing; i++)
            {
                var x = origin.x + Mathf.Lerp(-half.x + 0.015f, half.x - 0.015f, (float)random.NextDouble());
                var z = origin.z + Mathf.Lerp(-half.y + 0.015f, half.y - 0.015f, Mathf.Lerp(zFrom, zTo, (float)random.NextDouble()));
                var position = new Vector3(x, 0f, z);
                position.y = substrate != null ? substrate.SampleSurfaceY(position) : origin.y;
                field.Add(profile, random.Next(Mathf.Max(1, profile.VariantCount)), position, (float)random.NextDouble() * 360f,
                    Mathf.Lerp(profile.ScaleRange.x, profile.ScaleRange.y, (float)random.NextDouble()), (float)random.NextDouble());
            }
            return Mathf.Max(0, missing);
        }

        private static void Sample()
        {
            if (school == null || plants == null || !EditorApplication.isPlaying) { Stop(); return; }
            if (lastFrame == Time.frameCount) return;
            lastFrame = Time.frameCount;
            FrameTimingManager.CaptureFrameTimings();
            if (frames++ < 0) return;
            var interval = Time.unscaledDeltaTime * 1000f;
            // Editor 暫停、失焦或編譯造成的長幀不列入統計，這一幀也不算數。
            if (interval > StallMs)
            {
                stalls++;
                frames--;
                return;
            }
            if (locked)
            {
                lockedIntervals.Add(interval);
                if (lockedIntervals.Count < MeasureFrames) return;
                Report();
                Stop();
                return;
            }

            for (var i = 0; i < Markers.Length; i++) markerTotals[i] += markerRecorders[i].LastValue * 1e-6;
            mainTotal += mainRecorder.LastValue * 1e-6;
            globalGc += gcRecorder.LastValue;
            if (school.LastUpdateAllocatedBytes < 0 || plants.LastFrameAllocatedBytes < 0) ownGcValid = false;
            else ownGc += school.LastUpdateAllocatedBytes + plants.LastFrameAllocatedBytes;
            intervals.Add(interval);
            if (FrameTimingManager.GetLatestTimings(1, timings) > 0)
            {
                cpuMainTotal += timings[0].cpuMainThreadFrameTime;
                cpuRenderTotal += timings[0].cpuRenderThreadFrameTime;
                if (timings[0].gpuFrameTime > 0) { gpuTotal += timings[0].gpuFrameTime; gpuSamples++; }
            }
            if (frames < MeasureFrames) return;
            // 第二段：鎖 60 fps，暖機後量測掉幀。
            locked = true;
            if (frameRateOverride != null) frameRateOverride.SetFrameRate(LockedFrameRate);
            else Application.targetFrameRate = LockedFrameRate;
            frames = -LockedWarmupFrames;
        }

        private static string Summary(List<float> values, float threshold, out int over)
        {
            var sorted = new List<float>(values);
            sorted.Sort();
            double sum = 0;
            over = 0;
            foreach (var value in sorted) { sum += value; if (value > threshold) over++; }
            var p95 = sorted[Mathf.Min(sorted.Count - 1, (int)(sorted.Count * 0.95f))];
            return $"平均 {sum / sorted.Count:F2} ms（{1000.0 / (sum / sorted.Count):F0} fps）、p95 {p95:F2} ms、最差 {sorted[sorted.Count - 1]:F2} ms";
        }

        private static float Percentile(List<float> sorted, float fraction) =>
            sorted.Count == 0 ? 0f : sorted[Mathf.Min(sorted.Count - 1, (int)(sorted.Count * fraction))];

        private static void Report()
        {
            var n = (double)intervals.Count;
            var free = Summary(intervals, 16.7f, out var freeOver);
            var capped = Summary(lockedIntervals, DroppedFrameMs, out var dropped);
            LastDroppedFrames = dropped;
            var sortedLoad = new List<float>(intervals);
            sortedLoad.Sort();
            LastLoadP95 = Percentile(sortedLoad, 0.95f);
            var verdict = LastLoadP95 <= BudgetMs ? "在 60 fps 預算內，通過" : "超過 60 fps 預算，未通過";
            var loadLine = $"驗收（不限幀率幀間隔）：p50 {Percentile(sortedLoad, 0.5f):F2}、p95 {LastLoadP95:F2}、p99 {Percentile(sortedLoad, 0.99f):F2} ms；p95 {verdict}";
            // 升溫降頻（AQ-105）：連續滿載時 M3 會降頻，同一段量測的後半明顯變慢；macOS 不提供降頻狀態，以前後半比較提示。
            var half = intervals.Count / 2;
            var firstHalf = intervals.GetRange(0, half);
            var secondHalf = intervals.GetRange(half, intervals.Count - half);
            firstHalf.Sort();
            secondHalf.Sort();
            var early = Percentile(firstHalf, 0.5f);
            var late = Percentile(secondHalf, 0.5f);
            var drift = early > 0f ? late / early - 1f : 0f;
            loadLine += $"\n前後半 p50 {early:F2} → {late:F2} ms（{drift:+0%;-0%;0%}）" +
                        (drift > 0.15f ? "：量測中明顯變慢，多半是主機升溫降頻，請冷機後重量，並與冷機時的基準比較" : "：穩定");
            var stallLine = stalls > 0
                ? $"\n⚠ 排除 {stalls} 個超過 {StallMs / 1000f:F0} 秒的異常長幀（Editor 暫停、失焦或編譯），建議讓 Editor 保持前景後重量"
                : string.Empty;
            var markers = "";
            for (var i = 0; i < Markers.Length; i++)
                markers += $"{Markers[i].Replace("Aquarium.", "")} {(markerRecorders[i].Valid ? (markerTotals[i] / n).ToString("F3") : "無效")} ms、";
            LastReport =
                $"{SystemInfo.processorType}／{SystemInfo.graphicsDeviceName}；{Screen.width}×{Screen.height}；水草 {plants.Count} 株（{plants.LastSubmittedBatches} 批）、魚 {school.Count} 條、造景物 {HardscapeObject.Active.Count} 件；各 {MeasureFrames} 幀（系統時間與 GC 取不限幀率段）\n" +
                $"{loadLine}\n" +
                $"渲染負載（不限幀率的幀間隔）：{free}、≥ 16.7 ms 的幀 {freeOver}（多為等待畫面緩衝，非掉幀）\n" +
                $"限幀器抖動（鎖 60 fps，參考）：{capped}、掉幀（> {DroppedFrameMs:F0} ms）{dropped}／{lockedIntervals.Count}；" +
                $"Editor 的軟體限幀器會和螢幕刷新互相干擾，連量之間差異很大，不用來判斷效能回退{stallLine}\n" +
                $"FrameTiming：CPU 主執行緒 {cpuMainTotal / n:F2} ms、Render 執行緒 {cpuRenderTotal / n:F2} ms、GPU {(gpuSamples > 0 ? (gpuTotal / gpuSamples).ToString("F2") + " ms" : "無資料")}（Editor 中的 GPU 值不可靠，以幀間隔為準）；Main Thread marker {mainTotal / n:F2} ms\n" +
                $"系統主執行緒（每幀平均）：{markers.TrimEnd('、')}\n" +
                (ownGcValid ? $"GC：FishSchool＋PlantField {ownGc} B（{ownGc / n:F1} B/幀）" : "GC：執行緒byte計數器不支援，FishSchool＋PlantField配置量無法驗證（非零GC通過）") + $"；Editor 全幀 {globalGc / n:F1} B/幀";
            Debug.Log($"{Tag} 造景滿載量測\n{LastReport}");
        }

        private static void Stop()
        {
            EditorApplication.update -= Sample;
            if (markerRecorders != null) foreach (var recorder in markerRecorders) recorder.Dispose();
            markerRecorders = null;
            mainRecorder.Dispose();
            gcRecorder.Dispose();
            mainRecorder = gcRecorder = default;
            if (frameRateOverride != null) { frameRateOverride.Dispose(); frameRateOverride = null; }
            else if (Running && EditorApplication.isPlaying) Application.targetFrameRate = previousTargetFrameRate;
            Running = false;
        }
    }
}

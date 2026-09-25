using Aquarium.Fish;
using Unity.Profiling;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>Play 模式中讀取 Unity Profiler 的實際 marker，排除暖機幀後量測 600 幀。</summary>
    [InitializeOnLoad]
    public static class ProfileFishFlock
    {
        private static ProfilerRecorder updateRecorder;
        private static ProfilerRecorder mainRecorder;
        private static ProfilerRecorder gcRecorder;
        private static FishSchool school;
        private static int frames;
        private static int lastFrame;
        private static double updateTotal, updateMax, mainTotal, frameTotal;
        private static long schoolGc, globalGc;
        public static bool Running { get; private set; }
        public static string LastReport { get; private set; }

        static ProfileFishFlock() { AssemblyReloadEvents.beforeAssemblyReload += Stop; EditorApplication.playModeStateChanged += OnPlayMode; }
        private static void OnPlayMode(PlayModeStateChange state) { if (state == PlayModeStateChange.ExitingPlayMode) Stop(); }

        [MenuItem("Aquarium/Validation/Profile Fish Flock (Play Mode)")]
        public static void Begin()
        {
            if (!EditorApplication.isPlaying) { Debug.LogWarning("[AQ-23] 請先進 Play。"); return; }
            Stop();
            school = Object.FindAnyObjectByType<FishSchool>();
            if (school == null) return;
            updateRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Aquarium.FishSchool.Update", 1);
            mainRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1);
            gcRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
            frames = -120;
            lastFrame = -1;
            updateTotal = updateMax = mainTotal = frameTotal = 0;
            schoolGc = globalGc = 0;
            Running = true;
            EditorApplication.update += Sample;
        }
        private static void Sample()
        {
            if (school == null || !EditorApplication.isPlaying) { Stop(); return; }
            if (lastFrame == Time.frameCount) return;
            lastFrame = Time.frameCount;
            if (frames++ < 0) return;
            updateTotal += updateRecorder.LastValue * 1e-6;
            updateMax = System.Math.Max(updateMax, updateRecorder.LastValue * 1e-6);
            mainTotal += mainRecorder.LastValue * 1e-6;
            frameTotal += Time.unscaledDeltaTime * 1000.0;
            schoolGc += school.LastUpdateAllocatedBytes;
            globalGc += gcRecorder.LastValue;
            if (frames < 600) return;
            LastReport = $"{SystemInfo.processorType}；{school.Count} 魚；600 幀；Unity Profiler Update 有效={updateRecorder.Valid}：平均 {updateTotal / frames:F4} ms／最差 {updateMax:F4} ms；Main Thread 有效={mainRecorder.Valid}：平均 {mainTotal / frames:F3} ms；實際幀間隔 {frameTotal / frames:F3} ms；School GC {schoolGc} B（平均 {schoolGc / (double)frames:F1} B/幀）；Editor 全幀 GC {globalGc / (double)frames:F1} B/幀";
            Debug.Log("[AQ-23 Play] " + LastReport);
            Stop();
        }
        private static void Stop()
        {
            EditorApplication.update -= Sample;
            updateRecorder.Dispose();
            mainRecorder.Dispose();
            gcRecorder.Dispose();
            updateRecorder = mainRecorder = gcRecorder = default;
            Running = false;
        }
    }
}

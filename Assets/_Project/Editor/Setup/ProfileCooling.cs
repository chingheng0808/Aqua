using System;
using System.Collections.Generic;
using System.IO;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Settings;
using Unity.Profiling;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>短時間30FPS量測，避免為驗收持續無上限滿載；失焦或離開Play立即停止並還原。</summary>
    [InitializeOnLoad]
    public static class ProfileCooling
    {
        private static PlayerGraphicsSettings.FrameRateOverride rate;
        private static ProfilerRecorder update, late;
        private static readonly List<float> frames = new List<float>(120);
        private static int warmup, lastFrame;
        private static double schoolMs;
        public static bool Running { get; private set; }
        public static string LastReport { get; private set; }
        static ProfileCooling()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.ExitingPlayMode) Stop(); };
        }
        [MenuItem("Aquarium/Validation/Profile Cooling (30 FPS, Short)")]
        public static void Begin()
        {
            if (!EditorApplication.isPlaying || !Application.isFocused || PlayerGraphicsSettings.Active == null)
                throw new InvalidOperationException("請先在魚缸場景按Play，並讓Unity保持前景。");
            Stop();
            rate = PlayerGraphicsSettings.Active.OverrideFrameRate(30);
            update = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Aquarium.FishSchool.Update", 1);
            late = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Aquarium.FishSchool.LateUpdate", 1);
            frames.Clear(); schoolMs = 0; warmup = 30; lastFrame = -1; Running = true;
            EditorApplication.update += Sample;
        }
        private static void Sample()
        {
            if (!EditorApplication.isPlaying || !Application.isFocused) { Stop(); return; }
            if (lastFrame == Time.frameCount) return;
            lastFrame = Time.frameCount;
            if (warmup-- > 0) return;
            frames.Add(Time.unscaledDeltaTime * 1000f);
            schoolMs += (update.LastValue + late.LastValue) * 1e-6;
            if (frames.Count < 120) return;
            frames.Sort();
            var school = UnityEngine.Object.FindAnyObjectByType<FishSchool>();
            var plants = UnityEngine.Object.FindAnyObjectByType<PlantField>();
            LastReport = $"{SystemInfo.processorType}; {Screen.width}x{Screen.height}; fish={school?.Count}; plants={plants?.Count}; cap=30; samples=120; " +
                $"frame p50={frames[60]:F2} ms, p95={frames[114]:F2} ms; FishSchool mean={schoolMs / 120:F3} ms; " +
                "Editor timing includes frame pacing; no power/temperature claim.";
            Directory.CreateDirectory("Screenshots/PerformanceOptimization_20261117");
            File.WriteAllText("Screenshots/PerformanceOptimization_20261117/cooling_30fps.txt", LastReport);
            Debug.Log("[CoolingProfile] " + LastReport); Stop();
        }
        public static void Stop()
        {
            EditorApplication.update -= Sample;
            rate?.Dispose(); rate = null; update.Dispose(); late.Dispose(); Running = false;
        }
    }
}

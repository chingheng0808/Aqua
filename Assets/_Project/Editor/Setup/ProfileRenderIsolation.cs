using System;
using System.Collections.Generic;
using System.IO;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Settings;
using Aquarium.Tank;
using Aquarium.Water;
using Unity.Profiling;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace Aquarium.Editor.Setup
{
    /// <summary>30FPS短測，逐項關閉作成本上界；不是可直接套用的視覺優化。</summary>
    [InitializeOnLoad]
    public static class ProfileRenderIsolation
    {
        private static PlayerGraphicsSettings.FrameRateOverride rate;
        private static PlantField[] plants; private static bool[] plantEnabled;
        private static SwimObstacle[] obstacles; private static bool[] obstacleEnabled;
        private static GameObject volumeObject; private static VolumeProfile volumeProfile;
        private static Unity.Cinemachine.CinemachineBrain brain; private static bool brainEnabled;
        private static ProfilerRecorder update, late, submit;
        private static int phase, count, lastFrame;
        private static double fishTotal, plantTotal;
        private static readonly List<float> frames=new List<float>();
        private static readonly List<string> reports=new List<string>();
        private static readonly string[] names={"Baseline A","Volumetric off","Baseline B","Plants submission off (upper bound)","Baseline C","Obstacles off (diagnostic only)","Baseline D"};
        public static bool Running {get;private set;}
        static ProfileRenderIsolation(){AssemblyReloadEvents.beforeAssemblyReload+=Stop;EditorApplication.playModeStateChanged+=s=>{if(s==PlayModeStateChange.ExitingPlayMode)Stop();};}
        [MenuItem("Aquarium/Validation/Profile Render Isolation (30 FPS, Short)")]
        public static void Begin()
        {
            if(!EditorApplication.isPlaying||!Application.isFocused||PlayerGraphicsSettings.Active==null)throw new InvalidOperationException("請在魚缸Play並保持Unity前景。");
            Stop();plants=UnityEngine.Object.FindObjectsByType<PlantField>();plantEnabled=Array.ConvertAll(plants,p=>p.enabled);
            obstacles=UnityEngine.Object.FindObjectsByType<SwimObstacle>();obstacleEnabled=Array.ConvertAll(obstacles,p=>p.enabled);
            volumeObject=new GameObject("__IsolationVolume"){hideFlags=HideFlags.HideAndDontSave};
            var v=volumeObject.AddComponent<Volume>();v.isGlobal=true;v.priority=100000;volumeProfile=ScriptableObject.CreateInstance<VolumeProfile>();v.sharedProfile=volumeProfile;
            var water=volumeProfile.Add<UnderwaterVolume>();water.volumetricIntensity.Override(0);volumeObject.SetActive(false);
            brain=Camera.main!=null?Camera.main.GetComponent<Unity.Cinemachine.CinemachineBrain>():null;brainEnabled=brain!=null&&brain.enabled;if(brain!=null)brain.enabled=false;
            rate=PlayerGraphicsSettings.Active.OverrideFrameRate(30);
            update=ProfilerRecorder.StartNew(ProfilerCategory.Scripts,"Aquarium.FishSchool.Update",1);
            late=ProfilerRecorder.StartNew(ProfilerCategory.Scripts,"Aquarium.FishSchool.LateUpdate",1);
            submit=ProfilerRecorder.StartNew(ProfilerCategory.Scripts,"Aquarium.PlantField.Submit",1);
            phase=0;lastFrame=-1;reports.Clear();Running=true;Configure();EditorApplication.update+=Sample;
        }
        private static void Configure()
        {
            count=0;frames.Clear();fishTotal=plantTotal=0;
            volumeObject.SetActive(phase==1);
            for(int i=0;i<plants.Length;i++)if(plants[i]!=null)plants[i].enabled=plantEnabled[i]&&phase!=3;
            for(int i=0;i<obstacles.Length;i++)if(obstacles[i]!=null)obstacles[i].enabled=obstacleEnabled[i]&&phase!=5;
        }
        private static void Sample()
        {
            if(!EditorApplication.isPlaying||!Application.isFocused){Stop();return;}
            if(lastFrame==Time.frameCount)return;lastFrame=Time.frameCount;
            if(count++<15)return;
            frames.Add(Time.unscaledDeltaTime*1000);fishTotal+=(update.LastValue+late.LastValue)*1e-6;plantTotal+=submit.LastValue*1e-6;
            if(frames.Count<45)return;
            frames.Sort();reports.Add($"{names[phase]}: frame p50={frames[22]:F2} p95={frames[42]:F2} ms; FishSchool={fishTotal/45:F3} ms; PlantSubmit={plantTotal/45:F3} ms");
            if(++phase<names.Length){Configure();return;}
            Directory.CreateDirectory("Screenshots/PerformanceOptimization_20261117");
            var text="30 FPS; 15 warmup +45 measured frames/phase; camera brain frozen; live fish continue moving. Frame intervals contain pacing. No valid GPU timestamp/draw evidence; off tests are upper bounds, not production settings.\n"+string.Join("\n",reports);
            File.WriteAllText("Screenshots/PerformanceOptimization_20261117/isolation.txt",text);Debug.Log(text);Stop();
        }
        public static void Stop()
        {
            EditorApplication.update-=Sample;
            if(plants!=null)for(int i=0;i<plants.Length;i++)if(plants[i]!=null)plants[i].enabled=plantEnabled[i];
            if(obstacles!=null)for(int i=0;i<obstacles.Length;i++)if(obstacles[i]!=null)obstacles[i].enabled=obstacleEnabled[i];
            plants=null;obstacles=null;
            if(brain!=null)brain.enabled=brainEnabled;brain=null;
            if(volumeObject!=null)UnityEngine.Object.DestroyImmediate(volumeObject);if(volumeProfile!=null)UnityEngine.Object.DestroyImmediate(volumeProfile);
            rate?.Dispose();rate=null;update.Dispose();late.Dispose();submit.Dispose();Running=false;
        }
    }
}

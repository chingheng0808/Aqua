using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Aquarium.Fish;
using UnityEditor;
using UnityEngine;
namespace Aquarium.Editor.Setup
{
    /// <summary>Unity6.6的新FrameDebugger入口；跨Editor tick等事件資料，不把查詢尚未就緒當成0 draw。</summary>
    [InitializeOnLoad]
    public static class CaptureFishGpuBatches
    {
        private static Type utility,dataType;
        private static readonly List<int> candidates=new List<int>();
        private static readonly List<string> result=new List<string>();
        private static int cursor,retries;
        private static bool wasPaused, openedWindow;
        private static EditorWindow window;
        public static bool Running {get;private set;}
        static CaptureFishGpuBatches(){AssemblyReloadEvents.beforeAssemblyReload+=Stop;EditorApplication.playModeStateChanged+=s=>{if(s==PlayModeStateChange.ExitingPlayMode)Stop();};}
        [MenuItem("Aquarium/Validation/Capture Fish GPU Batches")]
        public static void Begin()
        {
            if(!EditorApplication.isPlaying)throw new InvalidOperationException("請先在魚缸Play。");
            Stop();
            utility=typeof(UnityEditor.Editor).Assembly.GetType("UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerUtility");
            dataType=typeof(UnityEditor.Editor).Assembly.GetType("UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerEventData");
            if(utility==null||dataType==null)throw new InvalidOperationException("此Unity版本沒有支援的FrameDebugger API。");
            wasPaused=EditorApplication.isPaused;EditorApplication.isPaused=true;Running=true;
            try
            {
                var windowType=typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.FrameDebuggerWindow");
                openedWindow=true;
                foreach(var existing in Resources.FindObjectsOfTypeAll<EditorWindow>())if(existing.GetType()==windowType)openedWindow=false;
                window=EditorWindow.GetWindow(windowType);window.Show();
                utility.GetMethod("SetEnabled").Invoke(null,new object[]{true,0});
                EditorApplication.delayCall+=CaptureFrame;

            }
            catch{Stop();throw;}
        }
        private static void CaptureFrame()
        {
            if(!Running)return;
            try { CaptureScreenshot.Capture(); EditorApplication.delayCall+=Gather; }
            catch(Exception e){Debug.LogError(e.Message);Stop();}
        }
        private static void Gather()
        {
            if(!Running)return;
            try
            {
                int count=(int)utility.GetProperty("count").GetValue(null);
                candidates.Clear();result.Clear();
                for(int i=0;i<count;i++)
                {
                    var o=utility.GetMethod("GetFrameEventObject").Invoke(null,new object[]{i})as UnityEngine.Object;
                    var go=o as GameObject;if(go==null && o is Component c)go=c.gameObject;
                    if(go!=null&&go.GetComponent<FishMotor>()!=null)candidates.Add(i);
                }
                if(candidates.Count==0)throw new InvalidOperationException("擷取不到魚的事件，未將它當作0 draw通過。");
                cursor=0;Select();EditorApplication.update+=Poll;
            }
            catch(Exception e){Debug.LogError(e.Message);Stop();}
        }
        private static void Select(){retries=0;utility.GetProperty("limit").SetValue(null,candidates[cursor]+1);UnityEditorInternal.InternalEditorUtility.RepaintAllViews();}
        private static void Poll()
        {
            var d=Activator.CreateInstance(dataType);int index=candidates[cursor];
            if(!(bool)utility.GetMethod("GetFrameEventData").Invoke(null,new object[]{index,d}))
            { if(++retries<60)return;result.Add("event "+index+": unavailable"); }
            else
            {
                object Get(string n)=>dataType.GetField(n,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).GetValue(d);
                result.Add($"event {index}: shader={Get("m_RealShaderName")}; pass={Get("m_PassName")}; instances={Get("m_InstanceCount")}; draws={Get("m_DrawCallCount")}");
            }
            if(++cursor<candidates.Count){Select();return;}
            Directory.CreateDirectory("Screenshots/GpuOptimization");File.WriteAllLines("Screenshots/GpuOptimization/fish_batches_capture.txt",result);
            Debug.Log("[GPU] 已擷取魚的實際draw資料，見 Screenshots/GpuOptimization/fish_batches_capture.txt");Stop();
        }
        public static void Stop()
        {
            EditorApplication.update-=Poll;EditorApplication.delayCall-=CaptureFrame;EditorApplication.delayCall-=Gather;
            if(!Running)return;
            utility?.GetMethod("SetEnabled").Invoke(null,new object[]{false,0});EditorApplication.isPaused=wasPaused;Running=false;
            if(openedWindow&&window!=null)window.Close();window=null;
        }
    }
}

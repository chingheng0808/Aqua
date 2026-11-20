using System;
using System.IO;
using UnityEditor;
using UnityEngine;
namespace Aquarium.Editor.Setup
{
    public static class ValidateGpuOptimization
    {
        [MenuItem("Aquarium/Validation/Validate GPU Optimization")]
        public static void Run()
        {
            var bake=File.ReadAllText("Assets/_Project/Shaders/CausticsBake.shader");
            var volume=File.ReadAllText("Assets/_Project/Shaders/UnderwaterVolumetric.shader");
            if(!bake.Contains("float4 BakeFragment") || !volume.Contains("AquaVolumetricPatternBaked"))throw new InvalidOperationException("體積光尚未使用獨立預烘通道。");
            foreach(var name in new[]{"Hidden/Aquarium/CausticsBake","Hidden/Aquarium/UnderwaterVolumetric","Aquarium/Plant"})
            { var shader=Shader.Find(name);if(shader!=null && ShaderUtil.ShaderHasError(shader))throw new InvalidOperationException(name+" Shader錯誤"); }
            ValidatePlantChunks();
            ValidateBakeChannels();
            Debug.Log("[GPU] 體積光獨立預烘與Shader編譯通過；數值/畫面另做GPU對照。");
        }

        private static void ValidatePlantChunks()
        {
            var root=new GameObject("__PlantChunks");var eye=new GameObject("__ChunkCamera",typeof(Camera));
            var p=UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<Aquarium.Plants.PlantProfile>("Assets/_Project/Data/Plants/PlantProfile_JavaMoss.asset"));
            var field=root.AddComponent<Aquarium.Plants.PlantField>();
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            try
            {
                var s=new SerializedObject(p);s.FindProperty("castShadows").boolValue=false;s.ApplyModifiedPropertiesWithoutUndo();
                field.Add(p,0,new Vector3(-2,0,0),0,1,0);field.Add(p,0,new Vector3(2,0,0),0,1,0);
                var c=eye.GetComponent<Camera>();c.enabled=false;c.orthographic=true;c.aspect=1;c.nearClipPlane=.01f;c.farClipPlane=10;c.orthographicSize=.5f;c.transform.position=new Vector3(-2,.1f,-1);
                var submit=(Action<Camera>)Delegate.CreateDelegate(typeof(Action<Camera>),field,typeof(Aquarium.Plants.PlantField).GetMethod("Submit",flags));
                submit(c);
                if(field.LastSubmittedInstances!=1)throw new InvalidOperationException("近拍沒有剔除鏡外無陰影植株。");
                c.transform.position=new Vector3(0,0,-1);c.orthographicSize=5;submit(c);
                if(field.LastSubmittedInstances!=2 || field.LastSubmittedBatches!=1)throw new InvalidOperationException("全景未合併回單批次。");
                s.Update();s.FindProperty("castShadows").boolValue=true;s.ApplyModifiedPropertiesWithoutUndo();field.MarkDirty();c.transform.position=new Vector3(-2,.1f,-1);c.orthographicSize=.5f;submit(c);
                if(field.LastSubmittedInstances!=2)throw new InvalidOperationException("投影植株被錯誤視錐剔除。");
                Debug.Log("[GPU] 水草分塊PASS：近拍2→1 instance、全景1批保留2株、鏡外陰影保留。");
            }
            finally
            {
                typeof(Aquarium.Plants.PlantField).GetMethod("OnDisable",flags).Invoke(field,null);
                UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(eye);UnityEngine.Object.DestroyImmediate(p);
            }
        }
        private static void ValidateBakeChannels()
        {
            var names=new[]{"_AquaCausticsParams0","_AquaCausticsParams1","_AquaVolumetricParams","_AquaVolumetricParams1"};
            var old=Array.ConvertAll(names,Shader.GetGlobalVector);
            var rt=new RenderTexture(128,128,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
            var pixels=new Texture2D(128,128,TextureFormat.RGBAFloat,false,true);
            var material=new Material(Shader.Find("Hidden/Aquarium/CausticsBake"));var previous=RenderTexture.active;
            try
            {
                rt.Create();Shader.SetGlobalVector(names[0],new Vector4(1,.07f,0,0));Shader.SetGlobalVector(names[1],new Vector4(1,3,.18f,0));Shader.SetGlobalVector(names[2],new Vector4(.04f,8,1,12));
                Color[] Capture(int pass)
                {
                    Shader.SetGlobalVector(names[3],new Vector4(.7f,3,1,0));
                    var cmd=new UnityEngine.Rendering.CommandBuffer();
                    try {cmd.SetRenderTarget(rt);cmd.DrawProcedural(Matrix4x4.identity,material,pass,MeshTopology.Triangles,3);Graphics.ExecuteCommandBuffer(cmd);}
                    finally {cmd.Release();}
                    RenderTexture.active=rt;pixels.ReadPixels(new Rect(0,0,128,128),0,0);pixels.Apply();return pixels.GetPixels();
                }
                var reference=Capture(0);var baked=Capture(1);var after=Capture(0);double rgError=0,volumeSignal=0,distinct=0;
                for(int i=0;i<baked.Length;i++)
                {
                    var c=baked[i];if(!float.IsFinite(c.r+c.g+c.r+c.g)||c.r<0||c.r>1.001f||c.g<0||c.g>1.001f)throw new InvalidOperationException("預烘通道含非法數值。");
                    rgError+=Math.Abs(after[i].r-reference[i].r)+Math.Abs(after[i].g-reference[i].g);volumeSignal+=c.r+c.g;distinct+=Math.Abs(c.r-reference[i].r)+Math.Abs(c.g-reference[i].g);
                }
                if(rgError>1e-6||volumeSignal<1||distinct<1)throw new InvalidOperationException("RG被改動或體積光沒有獨立柔化圖案。");
                Debug.Log("[GPU] GPU讀回PASS：底砂RG誤差=0、體積光RG有限且獨立柔化。");
            }
            finally
            {
                for(int i=0;i<names.Length;i++)Shader.SetGlobalVector(names[i],old[i]);RenderTexture.active=previous;rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);UnityEngine.Object.DestroyImmediate(pixels);UnityEngine.Object.DestroyImmediate(material);
            }
        }
    }
}

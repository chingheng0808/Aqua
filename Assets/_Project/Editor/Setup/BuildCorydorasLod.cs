using System;
using System.IO;
using Aquarium.Fish;
using UnityEditor;
using UnityEngine;
namespace Aquarium.Editor.Setup
{
    public static class BuildCorydorasLod
    {
        [Serializable] private class Data { public Vector3[] vertices, normals; public Vector2[] uv, mask; public int[] triangles; }
        [Serializable] private class Levels { public Data[] levels; }
        private const string Source = "Assets/_Project/Art/Meshes/Fish_Corydoras.asset";
        private const string Json = "Assets/_Project/Art/Meshes/CorydorasLod.json";
        [MenuItem("Aquarium/Setup/Export Corydoras LOD Source")]
        public static void Export()
        {
            var m = AssetDatabase.LoadAssetAtPath<Mesh>(Source);
            Directory.CreateDirectory("Screenshots/FishLod");
            File.WriteAllText("Screenshots/FishLod/Corydoras.source.json", JsonUtility.ToJson(new Data { vertices=m.vertices, normals=m.normals, uv=m.uv, mask=m.uv2, triangles=m.triangles }));
        }
        [MenuItem("Aquarium/Setup/Import Corydoras LOD")]
        public static void Import()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("請先停止Play。");
            var original = AssetDatabase.LoadAssetAtPath<Mesh>(Source);
            var data = JsonUtility.FromJson<Levels>(File.ReadAllText(Json));
            if (data.levels.Length != 2) throw new InvalidOperationException("需要兩層LOD。");
            var meshes = new Mesh[2];
            for (var i=0;i<2;i++)
            {
                var d=data.levels[i];
                if (d.vertices.Length!=d.mask.Length || d.vertices.Length!=d.uv.Length || d.triangles.Length>=original.triangles.Length) throw new InvalidOperationException("LOD資料無效。");
                var path=$"Assets/_Project/Art/Meshes/Fish_Corydoras_LOD{i+1}.asset";
                var m=AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if(m==null) { m=new Mesh(); AssetDatabase.CreateAsset(m,path); }
                m.Clear();m.vertices=d.vertices;m.normals=d.normals;m.uv=d.uv;m.uv2=d.mask;m.triangles=d.triangles;m.RecalculateTangents();m.bounds=original.bounds;
                EditorUtility.SetDirty(m);meshes[i]=m;
            }
            const string profilePath="Assets/_Project/Data/FishLod_Corydoras.asset";
            var lod=AssetDatabase.LoadAssetAtPath<FishLodProfile>(profilePath);
            if(lod==null) { lod=ScriptableObject.CreateInstance<FishLodProfile>();AssetDatabase.CreateAsset(lod,profilePath); }
            lod.original=original;lod.medium=meshes[0];lod.distant=meshes[1];EditorUtility.SetDirty(lod);
            var fish=AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_Corydoras.asset");
            var s=new SerializedObject(fish);s.FindProperty("meshLod").objectReferenceValue=lod;s.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();Validate();
        }
        [MenuItem("Aquarium/Setup/Build Corydoras LOD Preview")]
        public static void Preview()
        {
            if(EditorApplication.isPlaying || UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty)throw new InvalidOperationException("請先停止Play並儲存場景。");
            Validate();
            var scene=UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
            var p=AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_Corydoras.asset");
            var camera=new GameObject("Main Camera",typeof(Camera)).GetComponent<Camera>();camera.tag="MainCamera";
            camera.transform.SetPositionAndRotation(new Vector3(.2f,0,0),Quaternion.LookRotation(Vector3.left));camera.orthographic=true;camera.orthographicSize=.065f;camera.nearClipPlane=.001f;
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.025f,.045f,.06f);
            var light=new GameObject("Key Light",typeof(Light)).GetComponent<Light>();light.type=LightType.Directional;light.intensity=1.8f;light.transform.rotation=Quaternion.Euler(35,-60,0);
            RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;RenderSettings.ambientLight=new Color(.4f,.45f,.5f);
            for(var i=0;i<3;i++)
            {
                var m=p.MeshLod.MeshAt(i);var go=new GameObject("LOD"+i);go.transform.position=new Vector3(0,0,(i-1)*.07f);
                go.AddComponent<MeshFilter>().sharedMesh=m;var r=go.AddComponent<MeshRenderer>();r.sharedMaterial=p.Material;
                var block=new MaterialPropertyBlock();block.SetFloat("_FishMaskMode",1);block.SetFloat("_Amplitude",0);r.SetPropertyBlock(block);
                var label=new GameObject("Label",typeof(TextMesh)).GetComponent<TextMesh>();label.text=$"LOD{i} / {m.triangles.Length/3} tris";label.fontSize=48;label.characterSize=.00045f;label.anchor=TextAnchor.MiddleCenter;
                label.transform.SetPositionAndRotation(new Vector3(0,-.03f,(i-1)*.07f),camera.transform.rotation);
            }
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene,"Assets/_Project/Scenes/CorydorasLodPreview.unity");
        }
        [MenuItem("Aquarium/Validation/Validate Fish LOD (Play Mode)")]
        public static void ValidateRuntime()
        {
            if(!EditorApplication.isPlaying)throw new InvalidOperationException("需要Play測試。");
            var go=new GameObject("__LodRuntimeTest");go.SetActive(false);var eye=new GameObject("__LodTestCamera",typeof(Camera));
            try
            {
                var p=AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_Corydoras.asset");
                go.AddComponent<MeshFilter>().sharedMesh=p.Mesh;var renderer=go.AddComponent<MeshRenderer>();renderer.sharedMaterial=p.Material;
                var motor=go.AddComponent<FishMotor>();motor.Configure(p,123,false);go.SetActive(true);var lod=go.GetComponent<FishMeshLod>();
                if(lod==null)throw new InvalidOperationException("魚種未自動接入LOD。");
                var camera=eye.GetComponent<Camera>();camera.enabled=false;camera.orthographic=true;
                typeof(FishMeshLod).GetField("view",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(lod,camera);
                // LateUpdate會忽略停用攝影機，測試攝影機保持啟用但cullingMask=0且不等下一幀。
                camera.enabled=true;camera.cullingMask=0;
                var height=p.Mesh.bounds.size.y*motor.Individual.Size*p.MeshScale;
                var step=typeof(FishMeshLod).GetMethod("LateUpdate",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                var block=new MaterialPropertyBlock();renderer.GetPropertyBlock(block);var phase=block.GetFloat("_Phase");
                for(int level=0;level<3;level++)
                {
                    var fraction=level==0?.5f:level==1?.07f:.01f;camera.orthographicSize=height/(2*fraction);step.Invoke(lod,null);
                    if(go.GetComponent<MeshFilter>().sharedMesh!=p.MeshLod.MeshAt(level))throw new InvalidOperationException("實際Renderer切換錯誤。");
                    renderer.GetPropertyBlock(block);if(block.GetFloat("_Phase")!=phase)throw new InvalidOperationException("LOD遺失動畫參數。");
                }
                camera.orthographicSize=height;step.Invoke(lod,null);
                if(go.GetComponent<MeshFilter>().sharedMesh!=p.Mesh)throw new InvalidOperationException("近拍未立即恢復。");
                Debug.Log("[FishLOD] Runtime PASS：自動掛載、三層實際網格、MPB保留、近拍立即恢復。");
            }
            finally {UnityEngine.Object.DestroyImmediate(go);UnityEngine.Object.DestroyImmediate(eye);}
        }
        [MenuItem("Aquarium/Validation/Validate Fish LOD")]
        public static void Validate()
        {
            var f=AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_Corydoras.asset");var p=f.MeshLod;
            if(p==null || p.original!=f.Mesh || p.medium==null || p.distant==null) throw new InvalidOperationException("缺少LOD引用。");
            if(p.Choose(.5f,2)!=0 || p.Choose(.07f,0)!=1 || p.Choose(.01f,1)!=2 || p.Choose(.12f,0)!=0 || p.Choose(.12f,1)!=1) throw new InvalidOperationException("近拍/遠景/遲滯切換錯誤。");
            foreach(var m in new[]{p.medium,p.distant})
            {
                if(m.uv2.Length!=m.vertexCount || m.uv.Length!=m.vertexCount || m.triangles.Length>=p.original.triangles.Length)throw new InvalidOperationException("LOD未保留遮罩或未減少幾何。");
                foreach(var w in m.uv2) if(!float.IsFinite(w.x)||w.x<0||w.x>1.001f)throw new InvalidOperationException("遮罩錯誤。");
            }
            Debug.Log($"[FishLOD] PASS: {p.original.triangles.Length/3} → {p.medium.triangles.Length/3} → {p.distant.triangles.Length/3} triangles；近拍保留原網格。");
        }
    }
}

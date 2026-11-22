using System;
using System.IO;
using System.Reflection;
using Aquarium.Fish;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>魚的材質共享與 MPB 合約；不儲存場景或資產，實際合批另由 Frame Debugger 確認。</summary>
    public static class ValidateFishInstancing
    {
        [MenuItem("Aquarium/Validation/Validate Fish Instancing")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("請先離開 Play Mode 再驗證魚的材質合約。");
            var shader = Shader.Find("Aquarium/Fish Swim");
            Require(shader != null, "找不到 Fish Swim shader");
            var source = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, enableInstancing = true };
            var profile = ScriptableObject.CreateInstance<FishProfile>();
            var appearance = ScriptableObject.CreateInstance<FishAppearance>();
            var animation = ScriptableObject.CreateInstance<FishAnimationProfile>();
            var texture = new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave };
            var randomState = UnityEngine.Random.state;
            GameObject a = null, b = null;
            try
            {
                var look = new SerializedObject(appearance);
                look.FindProperty("baseMap").objectReferenceValue = texture;
                look.FindProperty("tint").colorValue = new Color(0.2f, 0.4f, 0.8f);
                look.ApplyModifiedPropertiesWithoutUndo();
                Changed(appearance);
                SetAppearance(profile, appearance);
                var originalColor = source.GetColor("_BaseColor");
                a = Fish(source, profile, 11f);
                b = Fish(source, profile, 22f);
                var ra = a.GetComponent<Renderer>();
                var rb = b.GetComponent<Renderer>();
                var ma = a.GetComponent<FishMotor>();
                var mb = b.GetComponent<FishMotor>();
                ma.PushToShader(0.2f, 0.003f, 0.001f, 0.3f);
                mb.PushToShader(1.2f, 0.004f, -0.001f, 0.9f);

                Require(ra.sharedMaterial != source, "外觀必須使用共用衍生材質，不能把材質常數與貼圖寫進 MPB");
                Require(ra.sharedMaterial == rb.sharedMaterial, "相同原材質與外觀的魚必須共用同一份材質");
                Require(ra.sharedMaterial.enableInstancing, "衍生材質必須開啟 instancing");
                Require(ra.sharedMaterial.GetTexture("_BaseMap") == texture, "外觀貼圖沒有保留");
                Require(source.GetColor("_BaseColor") == originalColor && source.GetTexture("_BaseMap") != texture, "不得修改原材質");
                var pa = new MaterialPropertyBlock();
                var pb = new MaterialPropertyBlock();
                ra.GetPropertyBlock(pa); rb.GetPropertyBlock(pb);
                foreach (var name in new[] { "_BaseColor", "_BaseMap", "_ScaleParams", "_IridescenceMask", "_FinParams", "_SpotParams" })
                    Require(!pa.HasProperty(Shader.PropertyToID(name)), $"MPB 不得含非 instanced 外觀參數 {name}");
                Require(Mathf.Abs(pa.GetFloat("_Phase") - 0.2f) < 1e-5f && Mathf.Abs(pb.GetFloat("_Phase") - 1.2f) < 1e-5f, "擺尾相位必須保持逐魚差異");
                Require(Mathf.Abs(pa.GetFloat("_Health") - 0.3f) < 1e-5f && Mathf.Abs(pb.GetFloat("_Health") - 0.9f) < 1e-5f, "健康必須保持逐魚差異");

                look.Update();
                look.FindProperty("baseMap").objectReferenceValue = null;
                look.FindProperty("tint").colorValue = Color.red;
                look.ApplyModifiedPropertiesWithoutUndo();
                Changed(appearance);
                ma.PushToShader(0.2f, 0.003f, 0.001f);
                Require(ra.sharedMaterial == rb.sharedMaterial && ra.sharedMaterial.GetColor("_BaseColor") == Color.red, "Inspector 外觀變更必須更新同一份共享材質");
                Require(ra.sharedMaterial.GetTexture("_BaseMap") == source.GetTexture("_BaseMap"), "清除外觀貼圖應恢復原材質貼圖");

                var variant = ra.sharedMaterial;
                SetAppearance(profile, null);
                ma.PushToShader(0.2f, 0.003f, 0.001f);
                mb.PushToShader(1.2f, 0.004f, -0.001f);
                Require(ra.sharedMaterial == source && rb.sharedMaterial == source, "清除外觀應還原原材質");
                Require(variant == null, "最後一條魚釋放外觀後應銷毀衍生材質");

                // 獨立鰭動畫也有逐魚覆寫，不能只驗證 Individual／Health。
                source.SetFloat("_FishKitDeform", 1f);
                var animationSettings = new SerializedObject(profile);
                animationSettings.FindProperty("animation").objectReferenceValue = animation;
                animationSettings.ApplyModifiedPropertiesWithoutUndo();
                animation.wavelength = 0.72f;
                animation.finSteering = 0.23f;
                animation.finTrail = 0.7f;
                SetAppearance(profile, appearance);
                ma.PushToShader(0f, 0.003f, 0f);
                ra.GetPropertyBlock(pa);
                var envelope = pa.GetVector("_FishKitEnvelope");
                Require(Mathf.Abs(pa.GetFloat("_WaveLength") - 0.72f) < 1e-5f &&
                    Mathf.Abs(pa.GetFloat("_FishKitSteering") - 0.23f) < 1e-5f &&
                    ((Vector3)envelope - animation.bodyEnvelope).sqrMagnitude < 1e-10f &&
                    Mathf.Abs(envelope.w - 0.7f) < 1e-5f,
                    "獨立鰭動畫的波長、包絡、鰭的跟隨與舵角沒有保留");
                var kitMaterial = ra.sharedMaterial;
                ma.enabled = false;
                typeof(FishMotor).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(ma, null);
                Require(ra.sharedMaterial == kitMaterial, "只停用 Motor 的死魚仍須保留外觀");
                a.SetActive(false);
                typeof(FishMotor).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(ma, null);
                Require(ra.sharedMaterial == source && kitMaterial == null, "魚物件停用後必須還原與釋放材質");

                var text = File.ReadAllText("Assets/_Project/Shaders/FishSwim.shader");
                var start = text.IndexOf("UNITY_INSTANCING_BUFFER_START(PerInstance)", StringComparison.Ordinal);
                var end = text.IndexOf("UNITY_INSTANCING_BUFFER_END(PerInstance)", StringComparison.Ordinal);
                Require(start >= 0 && end > start, "找不到魚的 instancing 宣告");
                var contract = text.Substring(start, end - start);
                foreach (var name in new[] { "_Individual", "_Individual2", "_Health", "_FishMaskMode", "_FinRootZ", "_RigidFront", "_WaveLength", "_FishKitEnvelope", "_FishKitSteering" })
                    Require(contract.Contains(", " + name + ")"), $"逐魚／動畫參數 {name} 沒有宣告為 instanced property");
                Debug.Log("[Aquarium] Fish Instancing 合約驗證通過：共享材質、原資產不變、外觀更新／還原、相位／健康逐魚差異、MPB 無貼圖與材質常數。實際 draw 合批與 GPU 耗時仍需 Frame Debugger／Profiler。");
            }
            finally
            {
                // 編輯模式的非 ExecuteAlways 元件不保證呼叫 OnDestroy。
                if (a != null) a.GetComponent<FishMotor>().ReleaseRenderingMaterial();
                if (b != null) b.GetComponent<FishMotor>().ReleaseRenderingMaterial();
                if (a != null) Object.DestroyImmediate(a);
                if (b != null) Object.DestroyImmediate(b);
                Object.DestroyImmediate(texture); Object.DestroyImmediate(appearance);
                Object.DestroyImmediate(animation); Object.DestroyImmediate(profile); Object.DestroyImmediate(source);
                UnityEngine.Random.state = randomState;
            }
        }

        private static GameObject Fish(Material material, FishProfile profile, float seed)
        {
            var go = new GameObject("__FishInstancingValidation") { hideFlags = HideFlags.HideAndDontSave };
            go.SetActive(false);
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            go.AddComponent<FishMotor>().Configure(profile, seed, false);
            go.SetActive(true);
            return go;
        }

        private static void Changed(FishAppearance appearance) =>
            typeof(FishAppearance).GetMethod("OnValidate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(appearance, null);

        private static void SetAppearance(FishProfile profile, FishAppearance appearance)
        {
            var data = new SerializedObject(profile);
            data.FindProperty("appearance").objectReferenceValue = appearance;
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}

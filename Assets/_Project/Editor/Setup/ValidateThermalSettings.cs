using System;
using System.Reflection;
using Aquarium.Settings;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Aquarium.Editor.Setup
{
    public static class ValidateThermalSettings
    {
        [MenuItem("Aquarium/Validation/Validate Thermal Settings")]
        public static void Run()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("請先離開 Play。");
            const string prefix = "ThermalValidation.";
            var original = Application.targetFrameRate;
            var root = new GameObject("__ThermalValidation"); root.SetActive(false);
            var data = ScriptableObject.CreateInstance<UniversalRendererData>();
            var pipeline = UniversalRenderPipelineAsset.Create(data);
            PlayerGraphicsSettings settings = null;
            IDisposable outer = null, inner = null;
            try
            {
                PlayerPrefs.DeleteKey(prefix + PlayerGraphicsSettings.FrameRateKey);
                PlayerPrefs.DeleteKey(prefix + PlayerGraphicsSettings.QualityKey);
                settings = root.AddComponent<PlayerGraphicsSettings>(); settings.UsePipeline(pipeline); settings.UsePrefsPrefix(prefix);
                Application.targetFrameRate = 45;
                Invoke(settings, "OnEnable");
                Require(settings.FrameRate == 30, "新設定不是30FPS");
                Invoke(settings, "OnApplicationFocus", true); Require(Application.targetFrameRate == 30, "前景不是30FPS");
                Invoke(settings, "OnApplicationFocus", false); Require(Application.targetFrameRate == 10, "失焦沒有降到10FPS");
                settings.SetFrameRate(5); Require(Application.targetFrameRate == 5, "背景提高了原本更低的幀率");
                settings.SetFrameRate(30);
                var begin = typeof(PlayerGraphicsSettings).GetMethod("OverrideFrameRate"); Require(begin != null, "缺少profiling override");
                outer = (IDisposable)begin.Invoke(settings, new object[] { -1 });
                Invoke(settings, "LateUpdate"); Require(Application.targetFrameRate == -1, "profiling上限被覆寫");
                inner = (IDisposable)begin.Invoke(settings, new object[] { 60 });
                Require(Application.targetFrameRate == 60, "內層override未生效");
                outer.Dispose(); outer = null;
                Invoke(settings, "LateUpdate"); Require(Application.targetFrameRate == 60, "提前釋放外層破壞內層");
                inner.Dispose(); inner = null;
                Require(Application.targetFrameRate == 10, "profiling結束未還原背景上限");
                Invoke(settings, "OnApplicationFocus", true); Require(Application.targetFrameRate == 30, "恢復焦點未回30FPS");
                Invoke(settings, "OnDisable"); Require(Application.targetFrameRate == 45, "停用未交還原本上限");
                Debug.Log("[Thermal] PASS：前景30/背景10、低上限、焦點恢復、巢狀override與停用還原。");
            }
            finally
            {
                inner?.Dispose(); outer?.Dispose();
                if (settings != null) Invoke(settings, "OnDisable");
                UnityEngine.Object.DestroyImmediate(root); UnityEngine.Object.DestroyImmediate(pipeline); UnityEngine.Object.DestroyImmediate(data);
                PlayerPrefs.DeleteKey(prefix + PlayerGraphicsSettings.FrameRateKey); PlayerPrefs.DeleteKey(prefix + PlayerGraphicsSettings.QualityKey);
                Application.targetFrameRate = original;
            }
        }
        private static void Invoke(PlayerGraphicsSettings s, string name, params object[] args)
        {
            var m = typeof(PlayerGraphicsSettings).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance);
            Require(m != null, "缺少方法 " + name); m.Invoke(s, args);
        }
        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException("[Thermal] " + message); }
    }
}

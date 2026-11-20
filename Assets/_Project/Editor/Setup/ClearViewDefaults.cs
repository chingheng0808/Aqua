using System;
using Aquarium.Viewing;
using Aquarium.Water;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Aquarium.Editor.Setup
{
    /// <summary>清晰優先：預設不使用會造成模糊、彩邊或折射錯位的效果。</summary>
    public static class ClearViewDefaults
    {
        [MenuItem("Aquarium/Setup/Apply Clear View Defaults")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("請先離開 Play Mode，再儲存清晰預設。");
            ConfigureURP.Run();
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets/_Project" }))
                ConfigureMaterial(AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid)));
            foreach (var guid in AssetDatabase.FindAssets("t:VolumeProfile", new[] { "Assets/_Project", "Assets/SourceFiles/Settings" }))
            {
                var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(AssetDatabase.GUIDToAssetPath(guid));
                foreach (var effect in profile.components)
                {
                    if (effect is Bloom bloom) { bloom.intensity.Override(0f); bloom.active = false; }
                    else if (effect is ChromaticAberration color) { color.intensity.Override(0f); color.active = false; }
                    else if (effect is FilmGrain grain) { grain.intensity.Override(0f); grain.active = false; }
                    else if (effect is MotionBlur motion) { motion.intensity.Override(0f); motion.active = false; }
                    else if (effect is DepthOfField dof) { dof.mode.Override(DepthOfFieldMode.Off); dof.active = false; }
                    else if (effect is UnderwaterVolume water) water.causticsDispersion.Override(0f);
                    else continue;
                    EditorUtility.SetDirty(effect);
                    EditorUtility.SetDirty(profile);
                }
            }
            AssetDatabase.SaveAssets();
            // 品質／全域 Volume 預設有快取，套用資產後立即重建，避免舊 Bloom 留到下一次啟動。
            var manager = VolumeManager.instance;
            if (manager.isInitialized) manager.SetQualityDefaultProfile(manager.qualityDefaultProfile);
            Validate();
            Debug.Log("[Aquarium] 清晰預設已套用：全解析度背景；折射、色散、Bloom、色差、顆粒與景深預設關閉。");
        }

        internal static void ConfigureMaterial(Material material)
        {
            if (material == null || material.shader == null) return;
            var shader = material.shader.name;
            if (shader != "Aquarium/TankGlass" && shader != "Aquarium/WaterSurface") return;
            material.SetFloat("_RefractionStrength", 0f);
            if (shader == "Aquarium/TankGlass")
            {
                material.SetFloat("_Dispersion", 0f);
                material.SetFloat("_EdgeEffects", 0f);
                material.SetFloat("_AlgaeBlurStrength", 0f);
            }
            EditorUtility.SetDirty(material);
        }

        [MenuItem("Aquarium/Validation/Validate Clear View Defaults")]
        public static void Validate()
        {
            foreach (var name in new[] { "Aquarium/TankGlass", "Aquarium/WaterSurface" })
            {
                var material = new Material(Shader.Find(name));
                try { Require(material.GetFloat("_RefractionStrength") == 0f, $"{name} 新材質仍預設折射"); }
                finally { UnityEngine.Object.DestroyImmediate(material); }
            }
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets/_Project" }))
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (material.shader.name != "Aquarium/TankGlass" && material.shader.name != "Aquarium/WaterSurface") continue;
                Require(material.GetFloat("_RefractionStrength") == 0f, $"{material.name} 還有折射");
                if (material.shader.name == "Aquarium/TankGlass")
                    Require(material.GetFloat("_Dispersion") == 0f && material.GetFloat("_EdgeEffects") == 0f && material.GetFloat("_AlgaeBlurStrength") == 0f, $"{material.name} 還有邊緣偏移或色散");
            }
            foreach (var guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset", new[] { "Assets" }))
            {
                var rp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(guid));
                Require(rp.opaqueDownsampling == Downsampling.None, $"{rp.name} 背景仍降採樣");
            }
            foreach (var guid in AssetDatabase.FindAssets("t:VolumeProfile", new[] { "Assets/_Project", "Assets/SourceFiles/Settings" }))
            {
                var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(AssetDatabase.GUIDToAssetPath(guid));
                foreach (var effect in profile.components)
                {
                    if (effect is Bloom || effect is ChromaticAberration || effect is FilmGrain || effect is MotionBlur || effect is DepthOfField)
                        Require(!effect.active, $"{profile.name} 的 {effect.GetType().Name} 仍開啟");
                    if (effect is UnderwaterVolume water) Require(water.causticsDispersion.value == 0f, "焦散仍有色散");
                }
            }
            var go = new GameObject("__ClearViewDefaultValidation");
            go.SetActive(false);
            try { Require(!go.AddComponent<FishShotController>().MacroDepthOfField, "微距景深預設仍開啟"); }
            finally { UnityEngine.Object.DestroyImmediate(go); }
            Debug.Log("[Aquarium] 清晰預設驗證通過。");
        }

        private static void Require(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }
    }
}

using System;
using System.Reflection;
using Aquarium.Settings;
using Aquarium.Water;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 畫質與幀率設定（AQ-123）的驗證：各等級的參數由低到高單調；套用到暫時的 URP 資產與 Renderer（含 SSAO）後數值正確；
    /// 停用時還原成原本的值；PlayerPrefs 讀寫一致。使用獨立的 PlayerPrefs 前綴與暫時資產，不動到玩家設定、專案的 URP 資產與場景。
    /// </summary>
    public static class ValidateGraphicsSettings
    {
        private const string Prefix = "AQ123Validation.";
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

        [MenuItem("Aquarium/Validation/Validate Graphics Settings")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行畫質設定驗證。");
                return;
            }
            var previousFrameRate = Application.targetFrameRate;
            GameObject root = null, second = null;
            UniversalRendererData rendererData = null;
            UniversalRenderPipelineAsset pipeline = null;
            ScriptableRendererFeature ssao = null;
            try
            {
                // 1. 各等級由低到高單調：越低越省。
                var low = GraphicsPreset.For(GraphicsQuality.Low);
                var medium = GraphicsPreset.For(GraphicsQuality.Medium);
                var high = GraphicsPreset.For(GraphicsQuality.High);
                Require(low.RenderScale < medium.RenderScale && medium.RenderScale < high.RenderScale && Mathf.Approximately(high.RenderScale, 1f),
                    "渲染解析度應由低到高遞增，高 = 1");
                Require(low.Msaa <= medium.Msaa && medium.Msaa <= high.Msaa, "MSAA 應由低到高不遞減");
                Require(low.VolumetricSteps <= medium.VolumetricSteps && medium.VolumetricSteps <= high.VolumetricSteps, "體積光取樣數應由低到高不遞減");
                Require(Rank(low.LampShadows) <= Rank(medium.LampShadows) && Rank(medium.LampShadows) <= Rank(high.LampShadows), "陰影應由低到高不遞減");
                Require(!low.Ssao && high.Ssao && !low.LightShafts && high.LightShafts && low.Volumetric <= 0f && high.Volumetric >= 1f,
                    "低畫質應關閉 SSAO、光柱與體積光，高畫質全部開啟");

                // 2. 暫時的 URP 資產與 Renderer（含 SSAO），原值：render scale 1、MSAA 4（和每個等級都不同，才看得出有沒有還原）、SSAO 開。
                rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
                var ssaoType = typeof(UniversalRendererData).Assembly.GetType("UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion");
                Require(ssaoType != null, "找不到 URP 的 ScreenSpaceAmbientOcclusion 類別");
                ssao = (ScriptableRendererFeature)ScriptableObject.CreateInstance(ssaoType);
                ssao.SetActive(true);
                rendererData.rendererFeatures.Add(ssao);
                pipeline = UniversalRenderPipelineAsset.Create(rendererData);
                pipeline.renderScale = 1f;
                pipeline.msaaSampleCount = 4;

                root = new GameObject("__AQ123Validation") { hideFlags = HideFlags.HideAndDontSave };
                var lamps = new[] { AddLamp(root, "Lamp A"), AddLamp(root, "Lamp B") };
                var shafts = new GameObject("Shafts");
                shafts.transform.SetParent(root.transform, false);
                var settings = root.AddComponent<PlayerGraphicsSettings>();
                settings.Configure(lamps, shafts);
                settings.UsePipeline(pipeline);
                settings.UsePrefsPrefix(Prefix);
                DeletePrefs();
                Application.targetFrameRate = 45;
                Invoke(settings, "OnEnable");
                Invoke(settings, "OnApplicationFocus", true);
                Require(settings.Quality == GraphicsQuality.High && settings.FrameRate == 30, $"沒有存檔時應為高畫質 30 fps（{settings.Quality}、{settings.FrameRate}）");

                // 3. 每個等級套用後的數值。
                foreach (GraphicsQuality quality in Enum.GetValues(typeof(GraphicsQuality)))
                {
                    settings.SetQuality(quality);
                    var p = GraphicsPreset.For(quality);
                    Require(Mathf.Approximately(pipeline.renderScale, p.RenderScale) && pipeline.msaaSampleCount == p.Msaa,
                        $"{quality}：render scale／MSAA 為 {pipeline.renderScale}／{pipeline.msaaSampleCount}");
                    Require(ssao.isActive == p.Ssao, $"{quality}：SSAO 應為 {p.Ssao}");
                    foreach (var lamp in lamps) Require(lamp.shadows == p.LampShadows, $"{quality}：燈具陰影為 {lamp.shadows}");
                    Require(shafts.activeSelf == p.LightShafts, $"{quality}：光柱應為 {p.LightShafts}");
                    var volume = root.GetComponent<Volume>();
                    var reduced = p.VolumetricSteps < 8 || p.Volumetric < 1f;
                    Require(reduced == (volume != null && volume.enabled), $"{quality}：體積光覆寫 Volume 應{(reduced ? "啟用" : "停用")}");
                    if (reduced)
                    {
                        Require(volume.profile.TryGet<UnderwaterVolume>(out var water) && water.volumetricSteps.overrideState &&
                                water.volumetricSteps.value == p.VolumetricSteps, $"{quality}：體積光取樣數應為 {p.VolumetricSteps}");
                        Require(water.volumetricIntensity.overrideState == (p.Volumetric <= 0f), $"{quality}：體積光強度的覆寫不正確");
                    }
                }

                // 4. 幀率上限。
                foreach (var rate in PlayerGraphicsSettings.FrameRates)
                {
                    settings.SetFrameRate(rate);
                    Require(Application.targetFrameRate == rate && settings.FrameRate == rate, $"幀率上限 {rate} 沒有套用（{Application.targetFrameRate}）");
                }

                // 5. 停用時還原成原本的值。
                settings.SetQuality(GraphicsQuality.Low);
                settings.SetFrameRate(30);
                Invoke(settings, "OnDisable");
                Require(Mathf.Approximately(pipeline.renderScale, 1f) && pipeline.msaaSampleCount == 4 && ssao.isActive,
                    "停用後 URP 資產與 SSAO 沒有還原");
                foreach (var lamp in lamps) Require(lamp.shadows == LightShadows.Soft, "停用後燈具陰影沒有還原");
                Require(Application.targetFrameRate == 45, $"停用後幀率上限沒有交還（{Application.targetFrameRate}）");
                Require(shafts.activeSelf, "停用後光柱沒有還原");

                // 6. PlayerPrefs：另一個實例讀回上次的選擇。
                second = new GameObject("__AQ123Validation2") { hideFlags = HideFlags.HideAndDontSave };
                var reloaded = second.AddComponent<PlayerGraphicsSettings>();
                reloaded.UsePipeline(pipeline);
                reloaded.UsePrefsPrefix(Prefix);
                Invoke(reloaded, "OnEnable");
                Require(reloaded.Quality == GraphicsQuality.Low && reloaded.FrameRate == 30,
                    $"PlayerPrefs 讀回的設定不一致（{reloaded.Quality}、{reloaded.FrameRate}）");
                Invoke(reloaded, "OnDisable");
                Require(Mathf.Approximately(pipeline.renderScale, 1f), "第二個實例停用後沒有還原");

                Debug.Log($"[AQ-123] 畫質設定驗證通過：低／中／高的解析度 {low.RenderScale:P0}／{medium.RenderScale:P0}／{high.RenderScale:P0}、" +
                          $"MSAA {low.Msaa}／{medium.Msaa}／{high.Msaa}、體積光取樣 {low.VolumetricSteps}／{medium.VolumetricSteps}／{high.VolumetricSteps} 單調；" +
                          "套用到暫時的 URP 資產後 render scale、MSAA、SSAO、燈具陰影、光柱、體積光覆寫正確；幀率上限 30／60／無限制套用；" +
                          "停用後全部還原並交還幀率上限；PlayerPrefs 讀回一致");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                if (root != null) Object.DestroyImmediate(root);
                if (second != null) Object.DestroyImmediate(second);
                if (pipeline != null) Object.DestroyImmediate(pipeline);
                if (ssao != null) Object.DestroyImmediate(ssao);
                if (rendererData != null) Object.DestroyImmediate(rendererData);
                DeletePrefs();
                Application.targetFrameRate = previousFrameRate;
            }
        }

        private static int Rank(LightShadows shadows) => shadows switch
        {
            LightShadows.None => 0,
            LightShadows.Hard => 1,
            _ => 2,
        };

        private static Light AddLamp(GameObject root, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            var light = go.AddComponent<Light>();
            light.type = LightType.Spot;
            light.shadows = LightShadows.Soft;
            return light;
        }

        private static void Invoke(PlayerGraphicsSettings settings, string method, params object[] args) =>
            typeof(PlayerGraphicsSettings).GetMethod(method, Private).Invoke(settings, args);

        private static void DeletePrefs()
        {
            PlayerPrefs.DeleteKey(Prefix + PlayerGraphicsSettings.QualityKey);
            PlayerPrefs.DeleteKey(Prefix + PlayerGraphicsSettings.FrameRateKey);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-123] " + message);
        }
    }
}

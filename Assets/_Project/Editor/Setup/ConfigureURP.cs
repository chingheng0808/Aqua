using System.Collections.Generic;
using Aquarium.Rendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 把專案內所有 URP 設定校正到水族箱渲染所需的狀態。
    ///
    /// Depth 與 Opaque Texture 是階段 3 水體光學（折射、深度衰減）的前提；
    /// Forward+ 則是 CLAUDE.md 指定的渲染路徑。
    ///
    /// 可重複執行：已符合目標的項目不會重複寫入，Console 只列出實際變更。
    /// </summary>
    public static class ConfigureURP
    {
        /// <summary>HDR 調色的 LUT 邊長。HDR 模式以對數編碼涵蓋較大的亮度範圍，32 已足夠平滑；調大會增加 LUT 烘焙成本。</summary>
        private const int ColorGradingLutSize = 32;

        [MenuItem("Aquarium/Setup/Configure URP")]
        public static void Run()
        {
            var changes = new List<string>();

            foreach (var rpAsset in LoadProjectAssets<UniversalRenderPipelineAsset>())
            {
                var changed = false;

                // 玻璃取樣背景時維持原解析度，避免整個魚缸被縮小再放大。
                if (rpAsset.opaqueDownsampling != Downsampling.None)
                {
                    var serialized = new SerializedObject(rpAsset);
                    serialized.FindProperty("m_OpaqueDownsampling").intValue = (int)Downsampling.None;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    changes.Add($"{rpAsset.name}：Opaque Downsampling → None");
                    changed = true;
                }

                if (!rpAsset.supportsCameraDepthTexture)
                {
                    rpAsset.supportsCameraDepthTexture = true;
                    changes.Add($"{rpAsset.name}：Depth Texture 關閉 → 開啟");
                    changed = true;
                }

                if (!rpAsset.supportsCameraOpaqueTexture)
                {
                    rpAsset.supportsCameraOpaqueTexture = true;
                    changes.Add($"{rpAsset.name}：Opaque Texture 關閉 → 開啟");
                    changed = true;
                }

                if (!rpAsset.supportsHDR)
                {
                    rpAsset.supportsHDR = true;
                    changes.Add($"{rpAsset.name}：HDR 關閉 → 開啟");
                    changed = true;
                }

                // HDR 調色（AQ-88）：白平衡與調色在 tonemap 之前的線性 HDR 空間做，
                // 燈具、水面、光柱頂端的高光保有色彩並平滑滾降，不會在 LDR 空間被壓成一片乳白。
                if (rpAsset.colorGradingMode != ColorGradingMode.HighDynamicRange)
                {
                    changes.Add($"{rpAsset.name}：Color Grading Mode {rpAsset.colorGradingMode} → HighDynamicRange");
                    rpAsset.colorGradingMode = ColorGradingMode.HighDynamicRange;
                    changed = true;
                }

                if (rpAsset.colorGradingLutSize != ColorGradingLutSize)
                {
                    changes.Add($"{rpAsset.name}：Color Grading LUT {rpAsset.colorGradingLutSize} → {ColorGradingLutSize}");
                    rpAsset.colorGradingLutSize = ColorGradingLutSize;
                    changed = true;
                }

                if (changed)
                {
                    EditorUtility.SetDirty(rpAsset);
                }
            }

            // 建置版的後製 shader（AQ-143）：景深由觀賞攝影機、ShowcaseGrading 與攝影模式在執行期加進 Volume，
            // 場景中的 Volume Profile 不含景深，「剝除未使用的後製」會把景深 shader 從建置中移除，微距與攝影模式失去景深。
            if (UnityEngine.Rendering.GraphicsSettings.TryGetRenderPipelineSettings<URPShaderStrippingSetting>(out var stripping) &&
                stripping.stripUnusedPostProcessingVariants)
            {
                stripping.stripUnusedPostProcessingVariants = false;
                var globalSettings = UnityEngine.Rendering.GraphicsSettings.GetSettingsForRenderPipeline<UniversalRenderPipeline>();
                if (globalSettings != null) EditorUtility.SetDirty(globalSettings);
                changes.Add("URP Global Settings：剝除未使用的後製 開啟 → 關閉（景深在執行期加入，建置時不能被剝除）");
            }

            foreach (var rendererData in LoadProjectAssets<UniversalRendererData>())
            {
                if (rendererData.renderingMode != RenderingMode.ForwardPlus)
                {
                    changes.Add($"{rendererData.name}：渲染模式 {rendererData.renderingMode} → ForwardPlus");
                    rendererData.renderingMode = RenderingMode.ForwardPlus;
                    EditorUtility.SetDirty(rendererData);
                }

                EnsureUnderwaterFeature(rendererData, changes);
                EnsureFishFinFeature(rendererData, changes);
            }

            if (changes.Count == 0)
            {
                Debug.Log("[Aquarium] Configure URP：已是目標狀態，無變更。");
                return;
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[Aquarium] Configure URP：套用 {changes.Count} 項變更\n- {string.Join("\n- ", changes)}");
        }

        /// <summary>
        /// 確保 Renderer 上有水中光學 Renderer Feature（AQ-27/34），並指定 shader 參照
        /// （Hidden shader 沒被材質引用時不會進 build，靠序列化參照保留）。
        /// </summary>
        private static void EnsureUnderwaterFeature(UniversalRendererData rendererData, List<string> changes)
        {
            var shader = Shader.Find(UnderwaterAbsorptionPass.ShaderName);
            var volumetricShader = Shader.Find(UnderwaterVolumetricPass.ShaderName);
            var causticsBakeShader = Shader.Find(WaterGlobalsPass.BakeShaderName);
            foreach (var existing in rendererData.rendererFeatures)
            {
                if (existing is not UnderwaterAbsorptionFeature underwater) continue;
                var changed = false;
                if (underwater.Shader != shader)
                {
                    underwater.Shader = shader;
                    changes.Add($"{rendererData.name}：水中吸收 Feature 的 shader 參照已修正");
                    changed = true;
                }
                if (underwater.VolumetricShader != volumetricShader)
                {
                    underwater.VolumetricShader = volumetricShader;
                    changes.Add($"{rendererData.name}：體積光 shader 參照已設定");
                    changed = true;
                }
                if (underwater.CausticsBakeShader != causticsBakeShader)
                {
                    underwater.CausticsBakeShader = causticsBakeShader;
                    changes.Add($"{rendererData.name}：焦散烘焙 shader 參照已設定");
                    changed = true;
                }
                if (changed)
                {
                    EditorUtility.SetDirty(underwater);
                    rendererData.SetDirty();
                }
                return;
            }

            var feature = ScriptableObject.CreateInstance<UnderwaterAbsorptionFeature>();
            feature.name = nameof(UnderwaterAbsorptionFeature);
            feature.Shader = shader;
            feature.VolumetricShader = volumetricShader;
            feature.CausticsBakeShader = causticsBakeShader;
            AddFeature(rendererData, feature);
            changes.Add($"{rendererData.name}：加入水中吸收 Renderer Feature");
        }

        /// <summary>確保 Renderer 上有半透明魚鰭的 Renderer Feature（AQ-94）。</summary>
        private static void EnsureFishFinFeature(UniversalRendererData rendererData, List<string> changes)
        {
            foreach (var existing in rendererData.rendererFeatures)
                if (existing is FishFinFeature) return;
            var feature = ScriptableObject.CreateInstance<FishFinFeature>();
            feature.name = nameof(FishFinFeature);
            AddFeature(rendererData, feature);
            changes.Add($"{rendererData.name}：加入半透明魚鰭 Renderer Feature");
        }

        /// <summary>
        /// 加入方式比照 URP 的 ScriptableRendererDataEditor.AddComponent：
        /// 存成 sub-asset，並同步 m_RendererFeatures 與 m_RendererFeatureMap。
        /// </summary>
        private static void AddFeature(UniversalRendererData rendererData, ScriptableRendererFeature feature)
        {
            AssetDatabase.AddObjectToAsset(feature, rendererData);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);

            var serialized = new SerializedObject(rendererData);
            var features = serialized.FindProperty("m_RendererFeatures");
            var featureMap = serialized.FindProperty("m_RendererFeatureMap");
            features.arraySize++;
            features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
            featureMap.arraySize++;
            featureMap.GetArrayElementAtIndex(featureMap.arraySize - 1).longValue = localId;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            rendererData.SetDirty();
            EditorUtility.SetDirty(rendererData);
        }

        /// <summary>
        /// 找出專案 Assets/ 底下指定型別的資產。
        ///
        /// 刻意排除 Packages/ 下的資產：URP 套件本身帶有預設的 RP Asset 與 Renderer Data，
        /// 那些是唯讀的套件內容，不該也不能修改。
        /// </summary>
        private static IEnumerable<T> LoadProjectAssets<T>() where T : UnityEngine.Object
        {
            foreach (var guid in AssetDatabase.FindAssets($"t:{typeof(T).Name}"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.StartsWith("Assets/"))
                {
                    continue;
                }

                var asset = AssetDatabase.LoadAssetAtPath<T>(path);
                if (asset != null)
                {
                    yield return asset;
                }
            }
        }
    }
}

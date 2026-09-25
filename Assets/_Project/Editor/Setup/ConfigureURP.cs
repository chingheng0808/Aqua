using System.Collections.Generic;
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
        [MenuItem("Aquarium/Setup/Configure URP")]
        public static void Run()
        {
            var changes = new List<string>();

            foreach (var rpAsset in LoadProjectAssets<UniversalRenderPipelineAsset>())
            {
                var changed = false;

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

                if (changed)
                {
                    EditorUtility.SetDirty(rpAsset);
                }
            }

            foreach (var rendererData in LoadProjectAssets<UniversalRendererData>())
            {
                if (rendererData.renderingMode == RenderingMode.ForwardPlus)
                {
                    continue;
                }

                changes.Add($"{rendererData.name}：渲染模式 {rendererData.renderingMode} → ForwardPlus");
                rendererData.renderingMode = RenderingMode.ForwardPlus;
                EditorUtility.SetDirty(rendererData);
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

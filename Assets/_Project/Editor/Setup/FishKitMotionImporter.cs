using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>讀取 Blender 匯出的原始部件／樞紐，避免 FBX 遺失 _FIN、_PIV。</summary>
    public static class FishKitMotionImporter
    {
        private const string Path = "Assets/_Project/Art/Models/Fish/HarlequinRasbora/HarlequinRasbora.motion.json";
        internal static void Apply(Mesh mesh, Material material)
        {
            FishMotionImporter.Apply(AssetDatabase.LoadAssetAtPath<TextAsset>(Path), mesh, material);
        }

        [MenuItem("Aquarium/Validation/Validate Fish Kit Motion")]
        public static void Validate()
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(ImportHarlequinRasbora.MeshPath);
            var material = AssetDatabase.LoadAssetAtPath<Material>(ImportHarlequinRasbora.MaterialPath);
            var rig = new List<Vector4>(); var pivots = new List<Vector4>(); var flutter = new List<Vector2>();
            mesh.GetUVs(2, rig); mesh.GetUVs(3, pivots); mesh.GetUVs(4, flutter);
            if (rig.Count != mesh.vertexCount || pivots.Count != mesh.vertexCount || flutter.Count != mesh.vertexCount)
                throw new InvalidOperationException("缺少魚鰭根部或 flutter 頂點資料。");
            var parts = new HashSet<int>(); int moving = 0, roots = 0;
            for (var i = 0; i < rig.Count; i++)
            {
                parts.Add(Mathf.RoundToInt(rig[i].x));
                if (!float.IsFinite(pivots[i].x + pivots[i].y + pivots[i].z + pivots[i].w + rig[i].z))
                    throw new InvalidOperationException("動作資料有非有限值。");
                if (rig[i].x > 0.5f && rig[i].x < 5.5f)
                {
                    if (pivots[i].w > 0.1f) moving++;
                    if (pivots[i].w < 0.01f) roots++;
                }
            }
            foreach (var part in new[] { 0, 1, 2, 3, 4, 5, 6 })
                if (!parts.Contains(part)) throw new InvalidOperationException($"缺少部位 {part}。");
            if (moving == 0 || roots == 0 || material.GetFloat("_FishKitDeform") < 0.5f)
                throw new InvalidOperationException("鰭權重或 Shader 未啟用。");
            if (ShaderUtil.ShaderHasError(material.shader)) throw new InvalidOperationException("Fish Swim Shader 編譯錯誤。");
            Debug.Log($"[Fish Kit] 動作資料驗證通過：{mesh.vertexCount} 頂點、7 種部位、{moving} 可動鰭頂點、{roots} 固定根部頂點。");
        }
    }
}

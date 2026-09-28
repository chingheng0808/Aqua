using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 魚模型匯入的驗證（AQ-92），不更動資產。
    /// ① 孔雀魚 FBX：自動判斷的方向與原本手動校正（來源 +Y → 頭 +Z、來源 −Z → 背 +Y）一致。
    /// ② 與模型原本的擺向無關：把孔雀魚與 Fish_Basic 以多種角度旋轉後轉換，結果與未旋轉時逐頂點一致。
    /// ③ Fish_Basic（已知魚鰭標記）轉換後：頭尾範圍不變，推估的魚鰭遮罩與原本標記的一致程度。
    /// </summary>
    public static class ValidateFishImport
    {
        private const string GuppyPath = "Assets/_Project/Art/Models/Guppy.fbx";
        private const string BasicPath = "Assets/_Project/Art/Meshes/Fish_Basic.asset";

        [MenuItem("Aquarium/Validation/Validate Fish Import")]
        public static void Run()
        {
            var created = new List<Object>();
            try
            {
                var guppyReport = "找不到 Guppy.fbx，略過";
                var guppyObject = AssetDatabase.LoadAssetAtPath<GameObject>(GuppyPath);
                var guppy = guppyObject != null ? guppyObject.GetComponentInChildren<MeshFilter>(true)?.sharedMesh : null;
                if (guppy != null)
                {
                    var result = FishModelImporter.Convert(guppy, FishModelImporter.Options.Default);
                    created.Add(result.Mesh);
                    var head = result.Rotation * Vector3.up;
                    var dorsal = result.Rotation * Vector3.back;
                    Require(Vector3.Dot(head, Vector3.forward) > 0.95f, $"孔雀魚的頭應朝 +Z（來源 +Y 轉成 {head}）");
                    Require(Vector3.Dot(dorsal, Vector3.up) > 0.95f, $"孔雀魚的背應朝 +Y（來源 −Z 轉成 {dorsal}）");
                    var rotations = Invariance(guppy, result, created);
                    guppyReport = $"孔雀魚：頭 +Z、背 +Y 與原本的手動校正一致，體長 {result.BodyLength * 100f:F1} cm、魚鰭 {result.FinVertices}／{result.Mesh.vertexCount} 頂點，{rotations}";
                }

                var basic = AssetDatabase.LoadAssetAtPath<Mesh>(BasicPath);
                Require(basic != null, "找不到 Fish_Basic，請先執行 Generate Fish Mesh");
                var converted = FishModelImporter.Convert(basic, FishModelImporter.Options.Default);
                created.Add(converted.Mesh);
                Require(Mathf.Abs(converted.BodyLength - basic.bounds.size.z) < 1e-4f, $"Fish_Basic 的體長改變了（{converted.BodyLength:F4} / {basic.bounds.size.z:F4}）");
                Require(Vector3.Dot(converted.Rotation * Vector3.forward, Vector3.forward) > 0.99f && Vector3.Dot(converted.Rotation * Vector3.up, Vector3.up) > 0.99f,
                    "已經是專案慣例的 Fish_Basic 不應被轉向");
                var basicRotations = Invariance(basic, converted, created);

                // 魚鰭遮罩與原本標記的比較。鰭根的頂點貼在身體表面（與身體頂點的距離不到 1 mm），幾何上與身體無法區分，
                // 標成身體反而讓鰭從根部往鰭尖漸變；覆蓋率只計算離開身體的鰭頂點，誤判率計算所有身體頂點。
                var truth = new List<Vector2>();
                basic.GetUVs(1, truth);
                var estimate = new List<Vector2>();
                converted.Mesh.GetUVs(1, estimate);
                var positions = basic.vertices;
                int finTotal = 0, finHit = 0, bodyTotal = 0, bodyFalse = 0;
                for (var i = 0; i < truth.Count; i++)
                {
                    if (truth[i].x > 0.5f)
                    {
                        var onBody = false;
                        for (var j = 0; j < truth.Count && !onBody; j++)
                            onBody = truth[j].x < 0.5f && (positions[j] - positions[i]).sqrMagnitude < 1e-6f;
                        if (onBody) continue;
                        finTotal++;
                        if (estimate[i].x > 0.5f) finHit++;
                    }
                    else
                    {
                        bodyTotal++;
                        if (estimate[i].x > 0.5f) bodyFalse++;
                    }
                }
                var recall = finHit / (float)Mathf.Max(1, finTotal);
                var falseRate = bodyFalse / (float)Mathf.Max(1, bodyTotal);
                Require(finTotal > 0 && recall >= 0.95f, $"魚鰭遮罩漏掉離開身體的魚鰭頂點（找到 {finHit}／{finTotal}）");
                Require(falseRate <= 0.15f, $"魚鰭遮罩把太多身體當成魚鰭（{falseRate:P0}）");

                Debug.Log($"[AQ-92] 魚模型匯入驗證通過：{guppyReport}；Fish_Basic：不轉向、體長不變、{basicRotations}，" +
                          $"魚鰭遮罩找到 {finHit}／{finTotal} 個離開身體的鰭頂點、身體誤判 {falseRate:P0}");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            }
        }

        /// <summary>以多種角度旋轉來源後轉換，結果應與未旋轉時逐頂點一致（容許體長的 0.1%）。</summary>
        private static string Invariance(Mesh source, FishModelImporter.Result reference, List<Object> created)
        {
            var expected = reference.Mesh.vertices;
            var tolerance = reference.BodyLength * 1e-3f;
            var angles = new[] { new Vector3(0f, 90f, 0f), new Vector3(0f, 180f, 0f), new Vector3(90f, 0f, 0f), new Vector3(0f, 0f, 90f), new Vector3(33f, 71f, 118f) };
            var maxError = 0f;
            foreach (var angle in angles)
            {
                var rotated = Object.Instantiate(source);
                created.Add(rotated);
                var rotation = Quaternion.Euler(angle);
                var vertices = rotated.vertices;
                for (var i = 0; i < vertices.Length; i++) vertices[i] = rotation * vertices[i];
                rotated.vertices = vertices;
                var result = FishModelImporter.Convert(rotated, FishModelImporter.Options.Default);
                created.Add(result.Mesh);
                var actual = result.Mesh.vertices;
                for (var i = 0; i < actual.Length; i++) maxError = Mathf.Max(maxError, (actual[i] - expected[i]).magnitude);
                Require(maxError < tolerance, $"旋轉 {angle} 後轉換結果不同（最大差 {maxError * 1000f:F2} mm）");
            }
            return $"旋轉 {angles.Length} 種角度結果一致（最大差 {maxError * 1e6f:F1} µm）";
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-92] " + message);
        }
    }
}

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
    /// ④ 鼠魚（AQ-97，Art/Models/Fish/Corydoras.fbx 與 .fish.json）：依方向提示擺正（尾鰭在 −Z、背鰭在 +Y）、全長 6 cm、
    ///    鏡像那半邊的繞向已翻正（身體每個切片的面法線都朝外）；Fish_Basic 與孔雀魚這類繞向一致的網格不會被翻轉。
    /// </summary>
    public static class ValidateFishImport
    {
        private const string GuppyPath = "Assets/_Project/Art/Models/Guppy.fbx";
        private const string BasicPath = "Assets/_Project/Art/Meshes/Fish_Basic.asset";
        private const string CorydorasPath = "Assets/_Project/Art/Models/Fish/Corydoras.fbx";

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
                    Require(result.FlippedTriangles == 0, $"孔雀魚的繞向本來就一致，不應翻轉（翻了 {result.FlippedTriangles} 個三角形）");
                    guppyReport = $"孔雀魚：頭 +Z、背 +Y 與原本的手動校正一致，體長 {result.BodyLength * 100f:F1} cm、魚鰭 {result.FinVertices}／{result.Mesh.vertexCount} 頂點、未翻轉繞向，{rotations}";
                }

                var basic = AssetDatabase.LoadAssetAtPath<Mesh>(BasicPath);
                Require(basic != null, "找不到 Fish_Basic，請先執行 Generate Fish Mesh");
                var converted = FishModelImporter.Convert(basic, FishModelImporter.Options.Default);
                created.Add(converted.Mesh);
                Require(Mathf.Abs(converted.BodyLength - basic.bounds.size.z) < 1e-4f, $"Fish_Basic 的體長改變了（{converted.BodyLength:F4} / {basic.bounds.size.z:F4}）");
                Require(Vector3.Dot(converted.Rotation * Vector3.forward, Vector3.forward) > 0.99f && Vector3.Dot(converted.Rotation * Vector3.up, Vector3.up) > 0.99f,
                    "已經是專案慣例的 Fish_Basic 不應被轉向");
                Require(converted.FlippedTriangles == 0, $"Fish_Basic 的繞向本來就一致，不應翻轉（翻了 {converted.FlippedTriangles} 個三角形）");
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

                var corydorasReport = Corydoras(created);
                Debug.Log($"[AQ-92] 魚模型匯入驗證通過：{guppyReport}；Fish_Basic：不轉向、體長不變、{basicRotations}，" +
                          $"魚鰭遮罩找到 {finHit}／{finTotal} 個離開身體的鰭頂點、身體誤判 {falseRate:P0}；{corydorasReport}");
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

        /// <summary>
        /// 鼠魚（AQ-97）：方向、全長與繞向。魚鰭子網格（背鰭、脂鰭、尾鰭）最往後的頂點在尾端、最高的頂點在背上；
        /// 身體（非魚鰭）沿 z 分 12 段，各段以身體頂點的質心為軸，面積加權後朝外的比例要 ≥ 95%（翻正前約 50%）。
        /// </summary>
        private static string Corydoras(List<Object> created)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(CorydorasPath);
            var source = model != null ? model.GetComponentInChildren<MeshFilter>(true)?.sharedMesh : null;
            if (source == null) return "找不到 Corydoras.fbx，略過鼠魚";
            var result = FishModelImporter.Convert(source, FishModelImporter.OptionsFor(CorydorasPath));
            created.Add(result.Mesh);
            var mesh = result.Mesh;
            var vertices = mesh.vertices;
            var triangles = mesh.triangles;
            var masks = new List<Vector2>();
            mesh.GetUVs(1, masks);
            Require(Mathf.Abs(result.BodyLength - 0.06f) < 1e-4f, $"鼠魚全長應為 6 cm（{result.BodyLength * 100f:F2} cm）");

            float finMinZ = float.MaxValue, finMaxY = float.MinValue, bodyMinZ = float.MaxValue, bodyMaxY = float.MinValue;
            const int slices = 12;
            var sums = new Vector3[slices];
            var counts = new int[slices];
            var bounds = mesh.bounds;
            int Slice(float z) => Mathf.Clamp((int)((z - bounds.min.z) / bounds.size.z * slices), 0, slices - 1);
            for (var i = 0; i < vertices.Length; i++)
            {
                var v = vertices[i];
                if (masks[i].x > 0.5f)
                {
                    finMinZ = Mathf.Min(finMinZ, v.z);
                    finMaxY = Mathf.Max(finMaxY, v.y);
                    continue;
                }
                bodyMinZ = Mathf.Min(bodyMinZ, v.z);
                bodyMaxY = Mathf.Max(bodyMaxY, v.y);
                sums[Slice(v.z)] += v;
                counts[Slice(v.z)]++;
            }
            Require(finMinZ < bodyMinZ, $"尾鰭應在身體後方（−Z）：鰭最後 {finMinZ * 100f:F2} cm、身體最後 {bodyMinZ * 100f:F2} cm");
            Require(finMaxY > bodyMaxY, $"背鰭應在身體上方（+Y）：鰭最高 {finMaxY * 100f:F2} cm、身體最高 {bodyMaxY * 100f:F2} cm");

            // 只看軀幹（體長 20%～80%），頭部的觸鬚與胸鰭、尾柄都不是以中軸為中心的殼。
            float outward = 0f, total = 0f;
            for (var t = 0; t < triangles.Length; t += 3)
            {
                if (masks[triangles[t]].x > 0.5f) continue;
                var p0 = vertices[triangles[t]];
                var p1 = vertices[triangles[t + 1]];
                var p2 = vertices[triangles[t + 2]];
                var c = (p0 + p1 + p2) / 3f;
                var along = (c.z - bounds.min.z) / bounds.size.z;
                if (along < 0.2f || along > 0.8f) continue;
                var slice = Slice(c.z);
                var axis = sums[slice] / Mathf.Max(1, counts[slice]);
                var radial = new Vector3(c.x - axis.x, c.y - axis.y, 0f);
                var cross = Vector3.Cross(p1 - p0, p2 - p0);
                var area = cross.magnitude;
                total += area;
                if (Vector3.Dot(cross, radial) > 0f) outward += area;
            }
            var ratio = outward / Mathf.Max(total, 1e-12f);
            Require(ratio >= 0.95f, $"鼠魚軀幹的面法線朝外比例太低（{ratio:P1}），鏡像那半邊的繞向沒有翻正");
            Require(result.FlippedTriangles > 0, "鼠魚的鏡像半邊應被翻轉");
            return $"鼠魚：尾鰭在 −Z、背鰭在 +Y、全長 {result.BodyLength * 100f:F1} cm，翻正 {result.FlippedTriangles} 個三角形後軀幹朝外 {ratio:P1}";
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

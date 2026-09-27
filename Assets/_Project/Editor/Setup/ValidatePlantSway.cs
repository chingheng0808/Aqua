using System;
using System.Collections.Generic;
using Aquarium.Plants;
using Aquarium.Water;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 水草擺動的固定步長驗證（AQ-62）。
    /// ① 公式：葉尖往水流方向倒、到根部的距離不變、彎曲隨流速單調增加並在參考流速飽和、靜水無擾動時不動。
    /// ② GPU 與 C# 一致：以 compute shader 執行 PlantSway.hlsl，與 PlantSway.Apply 比對。
    /// ③ 目前場景（例如 AquariumAquascape）：受流的水草葉尖都往下游倒，位移隨流速增加。
    /// 不更動場景與資產。
    /// </summary>
    public static class ValidatePlantSway
    {
        private const string ComputePath = "Assets/_Project/Editor/Setup/ValidatePlantSway.compute";

        [MenuItem("Aquarium/Validation/Validate Plant Sway")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行水草擺動驗證。");
                return;
            }
            try
            {
                ValidateFormula();
                var gpuError = ValidateGpuParity();
                var sceneReport = ValidateScene();
                Debug.Log("[AQ-62] 水草擺動驗證通過：葉尖順流方向、長度保持、隨流速單調並在參考流速飽和、靜水不動；" +
                          $"GPU 與 C# 最大差 {gpuError * 1e6f:F2} µm；{sceneReport}");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        private static void ValidateFormula()
        {
            var random = new System.Random(62);
            var root = new float3(0.1f, 0.7f, -0.05f);
            var tip = root + new float3(0f, 0.2f, 0f);
            // 擾動設為 0，只看水流造成的穩態彎曲。
            var parameters = new float4(math.radians(60f), 0f, PlantSway.DefaultReferenceSpeed, 0f);
            for (var i = 0; i < 200; i++)
            {
                var angle = (float)random.NextDouble() * Mathf.PI * 2f;
                var speed = 0.005f + (float)random.NextDouble() * 0.2f;
                var flow = new float3(math.cos(angle) * speed, ((float)random.NextDouble() - 0.5f) * 0.05f, math.sin(angle) * speed);
                var bent = PlantSway.Apply(root, 1f, (float)random.NextDouble(), (float)random.NextDouble() * 100f, flow, parameters, tip);
                var displacement = (bent - tip).xz;
                var cosine = math.dot(math.normalize(displacement), math.normalize(flow.xz));
                Require(cosine > math.cos(math.radians(0.5f)), $"葉尖沒有往水流方向倒（夾角 {math.degrees(math.acos(math.saturate(cosine))):F2}°）");
                var lengthRatio = math.length(bent - root) / math.length(tip - root);
                Require(math.abs(lengthRatio - 1f) < 1e-5f, $"彎曲改變了長度（比例 {lengthRatio:F6}）");
            }

            // 隨流速單調增加，超過參考流速後飽和。
            var previous = -1f;
            foreach (var speed in new[] { 0.01f, 0.02f, 0.04f, 0.06f, 0.08f })
            {
                var bent = PlantSway.Apply(root, 1f, 0.3f, 5f, new float3(speed, 0f, 0f), parameters, tip);
                var bend = math.length((bent - tip).xz);
                Require(bend > previous + 1e-5f, "彎曲沒有隨流速增加");
                previous = bend;
            }
            var saturated = math.length((PlantSway.Apply(root, 1f, 0.3f, 5f, new float3(0.2f, 0f, 0f), parameters, tip) - tip).xz);
            Require(math.abs(saturated - previous) < 1e-5f, "超過參考流速後沒有飽和");

            // 靜水、無擾動：完全不動；根部的頂點（相對高度 0）任何情況都不動。
            Require(math.all(PlantSway.Apply(root, 1f, 0.3f, 5f, float3.zero, parameters, tip) == tip), "靜水時仍有位移");
            var withFlutter = new float4(parameters.x, 0.5f, parameters.z, 0f);
            Require(math.all(PlantSway.Apply(root, 0f, 0.3f, 5f, new float3(0.1f, 0f, 0f), withFlutter, root) == root), "根部被移動");
        }

        private static float ValidateGpuParity()
        {
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(ComputePath);
            Require(shader != null, "找不到 ValidatePlantSway.compute");
            Require(SystemInfo.supportsComputeShaders, "此平台不支援 compute shader");
            const int Count = 256;
            const int Stride = 64;
            var samples = new float[Count * 16];
            var expected = new float3[Count];
            var random = new System.Random(620);
            float R(float a, float b) => a + (float)random.NextDouble() * (b - a);
            for (var i = 0; i < Count; i++)
            {
                var root = new float3(R(-0.4f, 0.4f), R(0.72f, 0.8f), R(-0.2f, 0.2f));
                var height = R(0f, 1f);
                var position = root + new float3(R(-0.02f, 0.02f), height * R(0.05f, 0.25f), R(-0.02f, 0.02f));
                var phase = R(0f, 1f);
                var flow = new float3(R(-0.15f, 0.15f), R(-0.03f, 0.03f), R(-0.15f, 0.15f));
                var time = R(0f, 200f);
                var parameters = new float4(math.radians(R(10f, 70f)) * R(0.2f, 1f), R(0f, 0.5f), PlantSway.DefaultReferenceSpeed, 0f);
                var o = i * 16;
                samples[o + 0] = root.x; samples[o + 1] = root.y; samples[o + 2] = root.z; samples[o + 3] = height;
                samples[o + 4] = position.x; samples[o + 5] = position.y; samples[o + 6] = position.z; samples[o + 7] = phase;
                samples[o + 8] = flow.x; samples[o + 9] = flow.y; samples[o + 10] = flow.z; samples[o + 11] = time;
                samples[o + 12] = parameters.x; samples[o + 13] = parameters.y; samples[o + 14] = parameters.z; samples[o + 15] = parameters.w;
                expected[i] = PlantSway.Apply(root, height, phase, time, flow, parameters, position);
            }

            var result = new Vector4[Count];
            var sampleBuffer = new ComputeBuffer(Count, Stride);
            var resultBuffer = new ComputeBuffer(Count, 16);
            try
            {
                sampleBuffer.SetData(samples);
                var kernel = shader.FindKernel("SwayParity");
                shader.SetBuffer(kernel, "_Samples", sampleBuffer);
                shader.SetBuffer(kernel, "_Result", resultBuffer);
                shader.SetInt("_Count", Count);
                shader.Dispatch(kernel, (Count + 63) / 64, 1, 1);
                resultBuffer.GetData(result);
            }
            finally
            {
                sampleBuffer.Release();
                resultBuffer.Release();
            }

            var maxError = 0f;
            for (var i = 0; i < Count; i++)
                maxError = Mathf.Max(maxError, math.length((float3)(Vector3)result[i] - expected[i]));
            // 時間可達 200 秒，sin 的引數較大；GPU 與 CPU 的 sin 近似差異在 0.1 mm 以內可接受。
            Require(maxError < 1e-4f, $"GPU 與 C# 的擺動結果不一致（最大差 {maxError * 1000f:F3} mm）");
            return maxError;
        }

        /// <summary>目前場景中每株的葉尖（根部往上一個網格高度）在穩態下的彎曲方向與流向一致。</summary>
        private static string ValidateScene()
        {
            var field = UnityEngine.Object.FindAnyObjectByType<PlantField>();
            var flowField = field != null && field.Count > 0 ? WaterFlowField.Find(field[0].position) : null;
            if (flowField == null)
                return "目前場景沒有水草或流場，略過場景檢查（請在 AquariumAquascape 執行）";

            // 停止 Play 後 ExecuteAlways 的 Update 可能尚未執行；驗證不可依賴下一次編輯器更新才烘焙流場。
            flowField.RebuildImmediate();

            var checkedCount = 0;
            var maxAngle = 0f;
            var bends = new List<(float speed, float bend)>();
            for (var i = 0; i < field.Count; i++)
            {
                var instance = field[i];
                var profile = field.Species[instance.species];
                if (profile == null || profile.VariantCount == 0) continue;
                var mesh = profile.Variants[Mathf.Clamp(instance.variant, 0, profile.VariantCount - 1)];
                if (mesh == null) continue;
                var root = (float3)instance.position;
                var tip = root + new float3(0f, mesh.bounds.max.y * instance.scale, 0f);
                var flow = (float3)WaterFlowField.GetVelocity(tip);
                var speed = math.length(flow.xz);
                if (speed < 0.01f) continue;
                var parameters = PlantSway.Parameters(profile);
                parameters.y = 0f;
                var bent = PlantSway.Apply(root, 1f, 0f, 0f, flow, parameters, tip);
                var displacement = (bent - tip).xz;
                var angle = math.degrees(math.acos(math.saturate(math.dot(math.normalize(displacement), flow.xz / speed))));
                maxAngle = Mathf.Max(maxAngle, angle);
                Require(angle < 5f, $"{profile.DisplayName} 的葉尖沒有往下游倒（夾角 {angle:F1}°）");
                Require(math.abs(math.length(bent - root) / math.length(tip - root) - 1f) < 1e-5f, "場景中的水草彎曲改變了長度");
                if (profile.Kind == PlantKind.Ribbon) bends.Add((speed, math.length(displacement)));
                checkedCount++;
            }
            Require(checkedCount > 0, "場景中沒有任何水草位於水流中（流速 ≥ 1 cm/s）");

            // 苦草：流速較快的一半平均彎得比較慢的一半多。
            var ratio = 0f;
            if (bends.Count >= 4)
            {
                bends.Sort((a, b) => a.speed.CompareTo(b.speed));
                var half = bends.Count / 2;
                float slow = 0f, fast = 0f;
                for (var i = 0; i < half; i++) slow += bends[i].bend;
                for (var i = bends.Count - half; i < bends.Count; i++) fast += bends[i].bend;
                ratio = fast / Mathf.Max(slow, 1e-6f);
                Require(ratio > 1f, "流速較快的苦草沒有彎得比較多");
            }
            return $"場景中 {checkedCount}/{field.Count} 株受流（≥ 1 cm/s），葉尖與流向最大夾角 {maxAngle:F2}°，苦草快流／慢流位移比 {ratio:F2}";
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-62] " + message);
        }
    }
}

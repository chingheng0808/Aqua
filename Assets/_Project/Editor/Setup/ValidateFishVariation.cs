using System;
using Aquarium.Fish;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 魚的個體差異（AQ-146）的驗證，不動到場景與資產：
    /// 每個物種以 10,000 個種子抽樣，各特徵的平均接近 0、標準差接近設定值（以夾在 ±2.5σ 的常態分布的理論值比較，誤差 &lt; 5%）、
    /// 沒有超出截斷範圍、不同特徵互不相關；同一個種子重複抽樣結果相同；沒有差異的設定得到中性值；
    /// FishMotor 依 FishAgent 的種子取得個體差異並寫入 shader；游泳與導航參數依體長與速度倍率縮放。
    /// </summary>
    public static class ValidateFishVariation
    {
        // 1,000 條時標準差的抽樣誤差約 2.2%，5% 的容許只有約 2.3 個標準誤，24 項檢查中常會有一項偶然超出；
        // 改用 10,000 條（抽樣誤差約 0.7%），5% 的容許約為 7 個標準誤。
        private const int Samples = 10000;

        [MenuItem("Aquarium/Validation/Validate Fish Variation")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行個體差異驗證。");
                return;
            }
            GameObject root = null;
            try
            {
                var report = new System.Collections.Generic.List<string>();
                foreach (var name in new[] { "FishProfile_NeonTetra", "FishProfile_Guppy", "FishProfile_Corydoras" })
                {
                    var profile = AssetDatabase.LoadAssetAtPath<FishProfile>($"{BuildFishSpecies.DataFolder}/{name}.asset");
                    Require(profile != null, $"找不到 {name}，請先執行 Build Fish Species");
                    report.Add(ValidateDistribution(profile));
                }

                // 決定性與中性值。
                var neon = AssetDatabase.LoadAssetAtPath<FishProfile>($"{BuildFishSpecies.DataFolder}/FishProfile_NeonTetra.asset");
                var a = FishIndividual.Sample(neon.Variation, 12345);
                var b = FishIndividual.Sample(neon.Variation, 12345);
                Require(a.Size == b.Size && a.Hue == b.Hue && a.Fin == b.Fin && a.SpotSeed == b.SpotSeed, "同一個種子應得到相同的個體差異");
                Require(FishIndividual.Sample(neon.Variation, 12346).Size != a.Size, "不同種子應得到不同的個體差異");
                var none = FishIndividual.Sample(FishVariation.None, 777);
                Require(none.Size == 1f && none.Speed == 1f && none.Hue == 0f && none.Saturation == 1f && none.Value == 1f && none.Fin == 1f &&
                        none.PatternShift == 0f && none.PatternWidth == 1f && none.SpotSeed == 0u, "沒有差異的設定應得到中性值");

                // FishMotor：依 FishAgent 的種子取得個體差異並寫入 shader。
                root = new GameObject("__AQ146Validation") { hideFlags = HideFlags.HideAndDontSave };
                root.SetActive(false);
                root.AddComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath);
                root.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
                var motor = root.AddComponent<FishMotor>();
                motor.Configure(neon, 3f, false);
                var agent = root.AddComponent<FishAgent>();
                agent.Configure(null, 424242);
                var expected = FishIndividual.Sample(neon.Variation, 424242);
                Require(motor.Individual.Size == expected.Size && Math.Abs(motor.BodyLength - neon.BodyLength * expected.Size) < 1e-7f,
                    "FishMotor 應以 FishAgent 的種子取得個體差異");
                motor.RefreshIndividual();
                var block = new MaterialPropertyBlock();
                root.GetComponent<MeshRenderer>().GetPropertyBlock(block);
                var shape = block.GetVector("_Individual2");
                var color = block.GetVector("_Individual");
                Require(Math.Abs(shape.z - expected.Size) < 1e-6f && Math.Abs(color.x - expected.Hue * Mathf.Deg2Rad) < 1e-6f, "個體差異應寫入 shader 的 _Individual／_Individual2");
                var rootZ = block.GetFloat("_FinRootZ");
                Require(rootZ > -0.1f && rootZ < 0f, $"網格的身體後端應在尾部（{rootZ:F4}）");

                // 游泳與導航參數依體長與速度倍率縮放。
                var motorParams = new FishMotorParams(neon, 1.1f, 0.9f);
                Require(Math.Abs(motorParams.BurstSpeed - neon.BurstSpeed * 0.99f) < 1e-6f && Math.Abs(motorParams.StrideDistance - neon.StrideDistance * 1.1f) < 1e-6f,
                    "游泳參數應依體長與速度倍率縮放");
                var steering = new FishSteeringParams(neon, FishNavigationSettings.Default, 1f, 0, 0f, 1.1f, 0.9f);
                var baseline = new FishSteeringParams(neon, FishNavigationSettings.Default, 1f, 0);
                Require(Math.Abs(steering.BodyLength - neon.BodyLength * 1.1f) < 1e-7f && steering.ClearanceRadius > baseline.ClearanceRadius &&
                        Math.Abs(steering.NeighborRadius - baseline.NeighborRadius * 1.1f) < 1e-6f, "導航參數應依體長縮放");

                Debug.Log("[AQ-146] 個體差異驗證通過（每個物種 10,000 條）：\n  " + string.Join("\n  ", report) +
                          "\n  同一個種子結果相同、不同種子不同、沒有差異時為中性；FishMotor 依 FishAgent 的種子寫入 shader；游泳與導航參數依體長與速度縮放");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                if (root != null) Object.DestroyImmediate(root);
            }
        }

        private static readonly string[] FeatureNames = { "體長", "速度", "色相", "飽和度", "明度", "花紋位移", "花紋寬度", "魚鰭" };

        private static string ValidateDistribution(FishProfile profile)
        {
            var variation = profile.Variation;
            var clamp = variation.clampSigmas;
            var expectedStd = TruncatedStd(clamp);
            var sums = new double[FishIndividual.FeatureCount];
            var squares = new double[FishIndividual.FeatureCount];
            double sizeHue = 0.0;
            var values = new FishIndividual[Samples];
            // 固定的種子序列（字串雜湊在不同執行環境可能不同）。
            var random = new System.Random(146 + profile.name.Length * 7919);
            for (var i = 0; i < Samples; i++)
            {
                values[i] = FishIndividual.Sample(variation, random.Next());
                for (var f = 0; f < FishIndividual.FeatureCount; f++)
                {
                    var z = values[i].Feature(f, variation);
                    Require(Math.Abs(z) <= clamp + 1e-4f, $"{profile.name} 的{FeatureNames[f]}超出 ±{clamp}σ（{z:F2}）");
                    sums[f] += z;
                    squares[f] += z * z;
                }
                sizeHue += values[i].Feature(0, variation) * values[i].Feature(2, variation);
            }
            var parts = new System.Collections.Generic.List<string>();
            var sigmas = new[] { variation.size, variation.speed, variation.hue, variation.saturation, variation.value, variation.patternShift, variation.patternWidth, variation.fin };
            for (var f = 0; f < FishIndividual.FeatureCount; f++)
            {
                if (sigmas[f] <= 1e-6f) continue;
                var mean = sums[f] / Samples;
                var std = Math.Sqrt(squares[f] / Samples - mean * mean);
                Require(Math.Abs(mean) < 0.1, $"{profile.name} 的{FeatureNames[f]}平均偏離 0（{mean:F3}σ）");
                Require(Math.Abs(std / expectedStd - 1.0) < 0.05, $"{profile.name} 的{FeatureNames[f]}標準差 {std:F3}σ 與理論值 {expectedStd:F3}σ 相差超過 5%");
                if (f == 0 || f == 2 || f == 7) parts.Add($"{FeatureNames[f]} σ {sigmas[f] * (f == 2 ? 1f : 100f):F0}{(f == 2 ? "°" : "%")}（實測 {std / expectedStd * 100.0:F0}%）");
            }
            var correlation = sizeHue / Samples / (expectedStd * expectedStd);
            Require(variation.hue <= 0f || variation.size <= 0f || Math.Abs(correlation) < 0.1, $"{profile.name} 的體長與色相不應相關（r = {correlation:F2}）");
            var min = double.MaxValue;
            var max = double.MinValue;
            foreach (var v in values)
            {
                min = Math.Min(min, v.Size);
                max = Math.Max(max, v.Size);
            }
            return $"{profile.name.Replace("FishProfile_", "")}：{string.Join("、", parts)}；體長 {profile.BodyLength * min * 100:F1}～{profile.BodyLength * max * 100:F1} cm";
        }

        /// <summary>
        /// 夾在 ±c 的標準常態分布（超出的值夾到 ±c，不是捨棄）的標準差：
        /// 變異數 = ∫₋c^c z²φ(z)dz + 2c²(1 − Φ(c)) = erf(c/√2) − 2cφ(c) + c²·erfc(c/√2)。
        /// </summary>
        private static double TruncatedStd(double c)
        {
            var phi = Math.Exp(-c * c / 2.0) / Math.Sqrt(2.0 * Math.PI);
            var mass = Erf(c / Math.Sqrt(2.0));
            return Math.Sqrt(mass - 2.0 * c * phi + c * c * (1.0 - mass));
        }

        /// <summary>誤差函數（Abramowitz–Stegun 7.1.26，誤差 &lt; 1.5e-7）。</summary>
        private static double Erf(double x)
        {
            var t = 1.0 / (1.0 + 0.3275911 * Math.Abs(x));
            var y = 1.0 - ((((1.061405429 * t - 1.453152027) * t + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-x * x);
            return x >= 0 ? y : -y;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-146] " + message);
        }
    }
}

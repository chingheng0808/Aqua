using System;
using System.Diagnostics;
using Aquarium.Fish;
using Aquarium.Tank;
using Unity.Collections;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Random = System.Random;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// AQ-24：空間網格鄰居查詢的正確性與效能。
    ///
    /// 正確性以 O(n²) 全配對（<see cref="FishSteering.FindNeighbors"/>）為參考答案，
    /// 在隨機配置下逐魚比對兩者選出的鄰居；效能則以同一群魚分別跑兩種查詢，比較 steer 耗時。
    /// </summary>
    public static class ValidateNeighborGrid
    {
        [MenuItem("Aquarium/Validation/Validate Neighbor Grid")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("請先停止 Play。");
            ValidateEquivalence();
            Benchmark();
        }

        /// <summary>
        /// 網格查詢與全配對的結果必須相同。
        /// 距離相等時兩者的取捨可能不同，所以比對「排序後的距離序列」，並在沒有並列時比對魚的索引集合。
        /// </summary>
        internal static void ValidateEquivalence()
        {
            var random = new Random(24);
            var profile = ScriptableObject.CreateInstance<FishProfile>();
            var compared = 0;
            try
            {
                var water = new Bounds(new Vector3(0f, 0.939f, 0f), new Vector3(0.884f, 0.362f, 0.434f));
                foreach (var count in new[] { 1, 2, 7, 30, 100, 300 })
                {
                    foreach (var clustered in new[] { false, true })
                    {
                        for (var trial = 0; trial < 4; trial++)
                        {
                            var positions = new NativeArray<float3>(count, Allocator.Temp);
                            var parameters = new NativeArray<FishSteeringParams>(count, Allocator.Temp);
                            var cellFish = new NativeArray<int>(count, Allocator.Temp);
                            var gridIndices = new NativeArray<int>(FishSteering.NeighborStride, Allocator.Temp);
                            var gridDistances = new NativeArray<float>(FishSteering.NeighborStride, Allocator.Temp);
                            var bruteIndices = new NativeArray<int>(FishSteering.NeighborStride, Allocator.Temp);
                            var bruteDistances = new NativeArray<float>(FishSteering.NeighborStride, Allocator.Temp);
                            var cellStart = default(NativeArray<int>);
                            try
                            {
                                float3 center = water.center + Scale(RandomVector(random), water.extents * 0.6f);
                                for (var i = 0; i < count; i++)
                                {
                                    // 聚集的魚群、均勻散布，以及少數剛被傳送到水域外的魚。
                                    float3 position = clustered
                                        ? (Vector3)center + RandomVector(random) * 0.08f
                                        : water.center + Scale(RandomVector(random), water.extents);
                                    if (random.NextDouble() < 0.02) position += (float3)(RandomVector(random) * 0.5f);
                                    positions[i] = position;
                                }
                                // 三個物種、不同的感知半徑與鄰居上限。
                                for (var i = 0; i < count; i++)
                                {
                                    var species = i % 3;
                                    Set(profile, "neighborRadiusBodyLengths", 2f + species * 3f + trial);
                                    Set(profile, "maxNeighbors", 1 + (i * 7 + trial) % 32);
                                    parameters[i] = new FishSteeringParams(profile, FishNavigationSettings.Default, 1f, species);
                                }

                                var maxRadius = 0f;
                                for (var i = 0; i < count; i++) maxRadius = Mathf.Max(maxRadius, parameters[i].NeighborRadius);
                                var grid = new FishNeighborGrid(water.min, water.size, maxRadius);
                                cellStart = new NativeArray<int>(grid.CellCount + 1, Allocator.Temp);
                                FishNeighborSearch.Build(count, positions, grid, cellStart, cellFish);
                                Require(cellStart[grid.CellCount] == count, "建表後魚數不符");

                                var gridSorted = new float[FishSteering.NeighborStride];
                                var bruteSorted = new float[FishSteering.NeighborStride];
                                var gridSortedIndices = new int[FishSteering.NeighborStride];
                                var bruteSortedIndices = new int[FishSteering.NeighborStride];
                                for (var i = 0; i < count; i++)
                                {
                                    var fromGrid = FishNeighborSearch.FindNeighbors(i, positions, parameters, grid, cellStart, cellFish,
                                        gridIndices, gridDistances, 0, FishSteering.NeighborStride);
                                    var fromBrute = FishSteering.FindNeighbors(i, count, positions, parameters,
                                        bruteIndices, bruteDistances, 0, FishSteering.NeighborStride);
                                    Require(fromGrid == fromBrute, $"鄰居數不同：魚 {i}／{count} 條，網格 {fromGrid}、全配對 {fromBrute}");
                                    for (var n = 0; n < fromGrid; n++)
                                    {
                                        gridSorted[n] = gridDistances[n];
                                        gridSortedIndices[n] = gridIndices[n];
                                        bruteSorted[n] = bruteDistances[n];
                                        bruteSortedIndices[n] = bruteIndices[n];
                                    }
                                    Array.Sort(gridSorted, gridSortedIndices, 0, fromGrid);
                                    Array.Sort(bruteSorted, bruteSortedIndices, 0, fromBrute);
                                    var tied = false;
                                    for (var n = 0; n < fromGrid; n++)
                                    {
                                        Require(gridSorted[n] == bruteSorted[n], $"鄰居距離不同：魚 {i}／{count} 條");
                                        if (n > 0 && gridSorted[n] == gridSorted[n - 1]) tied = true;
                                    }
                                    if (!tied)
                                    {
                                        for (var n = 0; n < fromGrid; n++)
                                            Require(gridSortedIndices[n] == bruteSortedIndices[n], $"鄰居不同：魚 {i}／{count} 條");
                                    }
                                    compared++;
                                }
                            }
                            finally
                            {
                                positions.Dispose();
                                parameters.Dispose();
                                cellFish.Dispose();
                                gridIndices.Dispose();
                                gridDistances.Dispose();
                                bruteIndices.Dispose();
                                bruteDistances.Dispose();
                                if (cellStart.IsCreated) cellStart.Dispose();
                            }
                        }
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(profile);
            }
            Debug.Log($"[AQ-24] 網格查詢與 O(n²) 全配對逐魚比對 {compared} 次，結果完全一致（含聚集、均勻、出界、三個物種、不同半徑與上限）。");
        }

        /// <summary>
        /// 同一群魚分別以「一律全配對」與「實際採用的路徑」跑 10 秒，比較 steer 耗時。
        /// 未達 <see cref="FishNeighborGrid.MinFishCount"/> 時兩者相同。
        /// </summary>
        private static void Benchmark()
        {
            var state = UnityEngine.Random.state;
            try
            {
                var report = "";
                foreach (var count in new[] { 50, 100, 150, 200, 400 })
                {
                    var brute = Measure(count, false);
                    var gridded = Measure(count, true);
                    var path = count >= FishNeighborGrid.MinFishCount ? "網格" : "全配對";
                    report += $"\n{count} 魚：一律全配對 {brute:F3} ms → 實際採用（{path}）{gridded:F3} ms（{brute / gridded:F1} 倍）";
                }
                Debug.Log("[AQ-24] steer 平均耗時（暖機 5 秒後量 10 秒，Editor 內）" + report);
            }
            finally
            {
                UnityEngine.Random.state = state;
            }
        }

        private static double Measure(int count, bool useGrid)
        {
            using (var fixture = new ValidateFishFlock.Fixture(count, SwimObstacleShape.Sphere))
            {
                fixture.School.UseSpatialGrid = useGrid;
                for (var i = 0; i < 300; i++) fixture.School.Simulate(1f / 60f);
                var total = 0.0;
                for (var i = 0; i < 600; i++)
                {
                    fixture.School.Simulate(1f / 60f);
                    total += fixture.School.LastSteerMilliseconds;
                }
                return total / 600;
            }
        }

        private static Vector3 RandomVector(Random random) => new Vector3(
            (float)(random.NextDouble() * 2 - 1), (float)(random.NextDouble() * 2 - 1), (float)(random.NextDouble() * 2 - 1));

        private static Vector3 Scale(Vector3 a, Vector3 b) => Vector3.Scale(a, b);

        private static void Set(UnityEngine.Object target, string field, float value)
        {
            var serialized = new SerializedObject(target);
            var property = serialized.FindProperty(field);
            if (property.propertyType == SerializedPropertyType.Integer) property.intValue = (int)value;
            else property.floatValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-24] " + message);
        }
    }
}

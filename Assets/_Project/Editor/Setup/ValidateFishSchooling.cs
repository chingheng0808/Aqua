using System;
using Aquarium.Fish;
using Unity.Collections;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    public static class ValidateFishSchooling
    {
        [MenuItem("Aquarium/Validation/Validate Fish Schooling")]
        public static void Run()
        {
            var profile = ScriptableObject.CreateInstance<FishProfile>();
            var p = new NativeArray<FishSteeringParams>(5, Allocator.Temp);
            var positions = new NativeArray<float3>(5, Allocator.Temp);
            // 暫存區只給 2 格，驗證數量上限。
            var indices = new NativeArray<int>(2, Allocator.Temp);
            var distances = new NativeArray<float>(2, Allocator.Temp);
            try
            {
                Set(profile, "schoolingTightness", 1f);
                for (var i = 0; i < 5; i++) p[i] = new FishSteeringParams(profile, FishNavigationSettings.Default, 1f, i == 4 ? 1 : 0);
                positions[0] = float3.zero;
                positions[1] = new float3(.04f, 0f, 0f);
                positions[2] = new float3(.02f, 0f, 0f);
                positions[3] = new float3(.03f, 0f, 0f);
                positions[4] = new float3(.001f, 0f, 0f);
                var found = FishSteering.FindNeighbors(0, 5, positions, p, indices, distances, 0, 2);
                Require(found == 2 && ((indices[0] == 2 && indices[1] == 3) || (indices[0] == 3 && indices[1] == 2)), "最近鄰上限或物種隔離錯誤");
                positions[2] = float3.zero;
                found = FishSteering.FindNeighbors(0, 5, positions, p, indices, distances, 0, 2);
                Require(found == 2 && (indices[0] == 2 || indices[1] == 2), "完全重疊鄰居被忽略");
                var radius = p[0].SeparationRadius;
                Set(profile, "schoolingTightness", 0f);
                p[0] = new FishSteeringParams(profile, FishNavigationSettings.Default, 1f, 0);
                Require(p[0].SeparationRadius > radius, "緊密度未縮小分離半徑");
                // 緊密度零只關閉對齊與聚集；鄰居仍要查詢，分離（避免碰撞）才能運作。
                Require(FishSteering.FindNeighbors(0, 5, positions, p, indices, distances, 0, 2) == 2, "緊密度零時未查詢鄰居，分離會失效");
                Debug.Log("[AQ-20] 最近鄰、數量上限、同種隔離、重疊處理、緊密度零仍保留分離、分離半徑驗證通過。");
            }
            finally
            {
                p.Dispose();
                positions.Dispose();
                indices.Dispose();
                distances.Dispose();
                UnityEngine.Object.DestroyImmediate(profile);
            }
        }

        internal static void Set(UnityEngine.Object target, string field, float value)
        {
            var so = new SerializedObject(target);
            so.FindProperty(field).floatValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        internal static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}

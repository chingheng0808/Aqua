using System;
using Aquarium.Fish;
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
            try
            {
                Set(profile, "schoolingTightness", 1f);
                var p = new FishSteeringParams[5];
                for (var i = 0; i < 5; i++) p[i] = new FishSteeringParams(profile, FishNavigationSettings.Default, 1f, i == 4 ? 1 : 0);
                var positions = new[] { Vector3.zero, Vector3.right * .04f, Vector3.right * .02f, Vector3.right * .03f, Vector3.right * .001f };
                var indices = new int[2];
                var distances = new float[2];
                var found = FishSteering.FindNeighbors(0, 5, positions, p, indices, distances);
                Require(found == 2 && ((indices[0] == 2 && indices[1] == 3) || (indices[0] == 3 && indices[1] == 2)), "最近鄰上限或物種隔離錯誤");
                positions[2] = Vector3.zero;
                found = FishSteering.FindNeighbors(0, 5, positions, p, indices, distances);
                Require(found == 2 && (indices[0] == 2 || indices[1] == 2), "完全重疊鄰居被忽略");
                var radius = p[0].SeparationRadius;
                Set(profile, "schoolingTightness", 0f);
                p[0] = new FishSteeringParams(profile, FishNavigationSettings.Default, 1f, 0);
                Require(p[0].SeparationRadius > radius, "緊密度未縮小分離半徑");
                // 緊密度零只關閉對齊與聚集；鄰居仍要查詢，分離（避免碰撞）才能運作。
                Require(FishSteering.FindNeighbors(0, 5, positions, p, indices, distances) == 2, "緊密度零時未查詢鄰居，分離會失效");
                Debug.Log("[AQ-20] 最近鄰、數量上限、同種隔離、重疊處理、緊密度零仍保留分離、分離半徑驗證通過。");
            }
            finally { UnityEngine.Object.DestroyImmediate(profile); }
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

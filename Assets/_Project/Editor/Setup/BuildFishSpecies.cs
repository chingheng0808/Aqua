using Aquarium.Fish;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 產生示範物種的 FishProfile 資產。
    ///
    /// 與 BuildTestFish.LoadProfile 不同，本工具會覆寫既有資產的所有欄位：
    /// 這是「重跑結果一致」的建置工具，用途是提供調整前的基準物種。
    /// 想保留自己調出來的數值，請另存一份資產。
    /// </summary>
    public static class BuildFishSpecies
    {
        private const string DataFolder = "Assets/_Project/Data";

        /// <summary>一個物種的作者值。未列出的欄位沿用 FishProfile 的預設值。</summary>
        private sealed class Species
        {
            public string FileName;
            public string Summary;

            public float BodyLength;
            public float StrideLength;
            public float MinSpeed;
            public float CruiseSpeed;
            public float BurstSpeed;
            public float BurstAcceleration;
            public float BurstDuration;
            public float BurstIntervalMin;
            public float BurstIntervalMax;
            public float DragCoefficient;
            public float MaxTurnRate;

            public float PreferredDepthMin;
            public float PreferredDepthMax;
            public float DepthWeight;

            public float NeighborRadiusBodyLengths;
            public float SeparationRadiusBodyLengths;
            public float SeparationWeight;
            public float AlignmentWeight;
            public float CohesionWeight;
            public float SchoolingTightness;
            public int MaxNeighbors;

            public float FleeSpeedMultiplier;
            public float StartleDuration;
            public float StartleTightnessBoost;
        }

        // 速度以體長／秒思考：巡航約 1 BL/s、衝刺約 3 BL/s，小型魚轉向較靈活。
        private static readonly Species[] Catalog =
        {
            new Species
            {
                FileName = "FishProfile_NeonTetra",
                Summary = "燈科魚：緊密群游、泳層中段",
                BodyLength = 0.035f, StrideLength = 0.65f,
                MinSpeed = 0.012f, CruiseSpeed = 0.035f, BurstSpeed = 0.12f, BurstAcceleration = 0.7f,
                BurstDuration = 0.25f, BurstIntervalMin = 0.6f, BurstIntervalMax = 1.6f, DragCoefficient = 1.4f,
                MaxTurnRate = 140f,
                PreferredDepthMin = 0.25f, PreferredDepthMax = 0.65f, DepthWeight = 1.4f,
                NeighborRadiusBodyLengths = 7f, SeparationRadiusBodyLengths = 1.6f,
                SeparationWeight = 1.6f, AlignmentWeight = 1.4f, CohesionWeight = 0.8f,
                SchoolingTightness = 0.9f, MaxNeighbors = 10,
                FleeSpeedMultiplier = 2.4f, StartleDuration = 2.5f, StartleTightnessBoost = 0.4f,
            },
            new Species
            {
                FileName = "FishProfile_Guppy",
                Summary = "孔雀魚：鬆散、泳層偏上",
                BodyLength = 0.05f, StrideLength = 0.7f,
                MinSpeed = 0.02f, CruiseSpeed = 0.05f, BurstSpeed = 0.16f, BurstAcceleration = 0.6f,
                BurstDuration = 0.35f, BurstIntervalMin = 0.8f, BurstIntervalMax = 2.5f, DragCoefficient = 1.2f,
                MaxTurnRate = 100f,
                PreferredDepthMin = 0.45f, PreferredDepthMax = 0.95f, DepthWeight = 0.8f,
                NeighborRadiusBodyLengths = 5f, SeparationRadiusBodyLengths = 2f,
                SeparationWeight = 1.6f, AlignmentWeight = 0.6f, CohesionWeight = 0.35f,
                SchoolingTightness = 0.25f, MaxNeighbors = 6,
                FleeSpeedMultiplier = 2f, StartleDuration = 2f, StartleTightnessBoost = 0.25f,
            },
            new Species
            {
                FileName = "FishProfile_Corydoras",
                Summary = "鼠魚：底棲、幾乎不成群",
                BodyLength = 0.055f, StrideLength = 0.55f,
                MinSpeed = 0.008f, CruiseSpeed = 0.03f, BurstSpeed = 0.1f, BurstAcceleration = 0.5f,
                BurstDuration = 0.3f, BurstIntervalMin = 1.2f, BurstIntervalMax = 3.5f, DragCoefficient = 1.6f,
                MaxTurnRate = 80f,
                PreferredDepthMin = 0f, PreferredDepthMax = 0.25f, DepthWeight = 2f,
                NeighborRadiusBodyLengths = 4f, SeparationRadiusBodyLengths = 2.2f,
                SeparationWeight = 1.8f, AlignmentWeight = 0.3f, CohesionWeight = 0.2f,
                SchoolingTightness = 0.15f, MaxNeighbors = 4,
                FleeSpeedMultiplier = 2.6f, StartleDuration = 3f, StartleTightnessBoost = 0.15f,
            },
        };

        [MenuItem("Aquarium/Setup/Build Fish Species")]
        public static void Run()
        {
            var created = 0;
            var updated = 0;
            try
            {
                AssetDatabase.StartAssetEditing();
                foreach (var species in Catalog)
                {
                    var path = $"{DataFolder}/{species.FileName}.asset";
                    var profile = AssetDatabase.LoadAssetAtPath<FishProfile>(path);
                    if (profile == null)
                    {
                        profile = ScriptableObject.CreateInstance<FishProfile>();
                        Apply(profile, species);
                        AssetDatabase.CreateAsset(profile, path);
                        created++;
                    }
                    else
                    {
                        Apply(profile, species);
                        updated++;
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[Aquarium] 示範物種已就緒：新增 {created} 個、覆寫 {updated} 個，位於 {DataFolder}/。\n" +
                      string.Join("\n", System.Array.ConvertAll(Catalog, s => $"　{s.FileName} — {s.Summary}")));
        }

        private static void Apply(FishProfile profile, Species species)
        {
            var serialized = new SerializedObject(profile);

            serialized.FindProperty("bodyLength").floatValue = species.BodyLength;
            serialized.FindProperty("strideLength").floatValue = species.StrideLength;
            serialized.FindProperty("minSpeed").floatValue = species.MinSpeed;
            serialized.FindProperty("cruiseSpeed").floatValue = species.CruiseSpeed;
            serialized.FindProperty("burstSpeed").floatValue = species.BurstSpeed;
            serialized.FindProperty("burstAcceleration").floatValue = species.BurstAcceleration;
            serialized.FindProperty("burstDuration").floatValue = species.BurstDuration;
            serialized.FindProperty("burstIntervalMin").floatValue = species.BurstIntervalMin;
            serialized.FindProperty("burstIntervalMax").floatValue = species.BurstIntervalMax;
            serialized.FindProperty("dragCoefficient").floatValue = species.DragCoefficient;
            serialized.FindProperty("maxTurnRate").floatValue = species.MaxTurnRate;

            // 變形量是公尺，必須隨體長縮放，否則小魚會扭得比身體還寬。
            var bodyScale = species.BodyLength / 0.05f;
            serialized.FindProperty("waveAmplitude").floatValue = 0.1f * species.BodyLength;
            serialized.FindProperty("maxTurnBend").floatValue = 0.08f * species.BodyLength;
            serialized.FindProperty("turnBendGain").floatValue = 0.00004f * bodyScale;

            serialized.FindProperty("preferredDepthMin").floatValue = species.PreferredDepthMin;
            serialized.FindProperty("preferredDepthMax").floatValue = species.PreferredDepthMax;
            serialized.FindProperty("depthWeight").floatValue = species.DepthWeight;

            serialized.FindProperty("neighborRadiusBodyLengths").floatValue = species.NeighborRadiusBodyLengths;
            serialized.FindProperty("separationRadiusBodyLengths").floatValue = species.SeparationRadiusBodyLengths;
            serialized.FindProperty("separationWeight").floatValue = species.SeparationWeight;
            serialized.FindProperty("alignmentWeight").floatValue = species.AlignmentWeight;
            serialized.FindProperty("cohesionWeight").floatValue = species.CohesionWeight;
            serialized.FindProperty("schoolingTightness").floatValue = species.SchoolingTightness;
            serialized.FindProperty("maxNeighbors").intValue = species.MaxNeighbors;

            serialized.FindProperty("fleeSpeedMultiplier").floatValue = species.FleeSpeedMultiplier;
            serialized.FindProperty("startleDuration").floatValue = species.StartleDuration;
            serialized.FindProperty("startleTightnessBoost").floatValue = species.StartleTightnessBoost;

            // 導航已接上，佔位漂移不應再介入。
            serialized.FindProperty("wanderYawRange").floatValue = 0f;
            serialized.FindProperty("wanderPitchRange").floatValue = 0f;

            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(profile);
        }
    }
}

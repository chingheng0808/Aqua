using Aquarium.Fish;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>建立共用網格與材質的魚群，並掛上集中式的 FishSchool 管理器。</summary>
    public static class BuildTestFish
    {
        /// <summary>三條魚各用一份測試參數，與階段 1 的測試場景相同。</summary>
        public static void Run(SwimBounds bounds) => Run(bounds, 3, null);

        /// <param name="fishCount">魚數。</param>
        /// <param name="species">指定物種；留空則循環套用 FishProfile_Test_01～03。</param>
        public static void Run(SwimBounds bounds, int fishCount, FishProfile species, bool includeObstacle = false, SwimObstacleShape shape = SwimObstacleShape.Sphere)
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath);
            if (mesh == null)
            {
                GenerateFishMesh.Run();
                mesh = AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath);
            }
            var material = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
            if (material == null)
            {
                material = new Material(Shader.Find("Aquarium/Fish Swim"));
                AssetDatabase.CreateAsset(material, SetupFishMotorTest.MaterialPath);
            }
            // 只在真的改到時才標記：無條件 SetDirty 會讓 SaveAssets 把 shader 的所有預設屬性寫進檔案，
            // 每次 Build 場景都產生 git diff（AQ-125）。
            if (!material.enableInstancing)
            {
                material.enableInstancing = true;
                EditorUtility.SetDirty(material);
            }

            var group = new GameObject("Fish");
            var school = group.AddComponent<FishSchool>();
            // 有高度場底砂時，魚的底部邊界跟隨坡地（AQ-54）。
            var substrate = SubstrateHeightfield.Find(bounds.WorldBounds.center);
            school.Configure(bounds, substrate);

            SwimObstacle obstacle = null;
            if (includeObstacle)
            {
                var rock = GameObject.CreatePrimitive(shape == SwimObstacleShape.Sphere ? PrimitiveType.Sphere : PrimitiveType.Cube);
                rock.name = "SwimObstacle_Test";
                rock.transform.SetParent(group.transform);
                rock.transform.position = bounds.WorldBounds.center;
                rock.transform.localScale = new Vector3(.11f, .11f, .11f);
                if (shape == SwimObstacleShape.Box) rock.transform.rotation = Quaternion.Euler(0f, 25f, 0f);
                obstacle = rock.AddComponent<SwimObstacle>();
                obstacle.Configure(school, shape);
            }
            fishCount = Mathf.Max(0, fishCount);
            var placed = new Vector3[fishCount];
            var placement = new System.Random(20260925);
            for (var i = 0; i < fishCount; i++)
            {
                var profile = species != null ? species : LoadProfile(i % 3);
                var fish = new GameObject($"Fish_{i + 1:00}");
                fish.SetActive(false);
                fish.transform.SetParent(group.transform, false);
                var candidate = bounds.WorldBounds.center;
                var best = candidate;
                var bestDistance = -1f;
                var clearance = Mathf.Max(profile.BodyLength * 1.1f, profile.BodyLength * .9f + profile.WaveAmplitude + profile.MaxTurnBend);
                for (var attempt = 0; attempt < 96; attempt++)
                {
                    candidate = bounds.WorldBounds.center + Offset(i, fishCount, bounds, placement);
                    if (!bounds.GetInsetBounds(clearance).Contains(candidate)) continue;
                    // 坡地較高處，候選點可能落在底砂裡或太貼近底砂。
                    if (substrate != null && candidate.y < substrate.SampleSurfaceY(candidate) + profile.BodyLength) continue;
                    if (obstacle != null && obstacle.Bake().Distance(candidate, out _) < clearance + .015f) continue;
                    var nearest = float.PositiveInfinity;
                    for (var j = 0; j < i; j++) nearest = Mathf.Min(nearest, (candidate - placed[j]).sqrMagnitude);
                    if (nearest > bestDistance) { bestDistance = nearest; best = candidate; }
                    if (nearest >= profile.SeparationRadius * profile.SeparationRadius) break;
                }
                placed[i] = best;
                fish.transform.position = best;
                fish.transform.rotation = Quaternion.Euler(0f, 70f + i * 115f, 0f);
                // 物種有自己的模型時使用（AQ-97），否則用共用的 Fish_Basic。
                var ownModel = profile.Mesh != null && profile.Material != null;
                fish.AddComponent<MeshFilter>().sharedMesh = ownModel ? profile.Mesh : mesh;
                fish.AddComponent<MeshRenderer>().sharedMaterial = ownModel ? profile.Material : material;
                var motor = fish.AddComponent<FishMotor>();
                var serialized = new SerializedObject(motor);
                serialized.FindProperty("profile").objectReferenceValue = profile;
                serialized.FindProperty("wanderWhenUnsteered").boolValue = false;
                serialized.FindProperty("seed").floatValue = 101f + i * 137f;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                // Configure 必須在啟用之前完成，FishAgent 在 OnEnable 才向 School 註冊。
                fish.AddComponent<FishAgent>().Configure(school, 101 + i * 137);
                fish.SetActive(true);
            }
        }

        /// <summary>
        /// 在既有魚群中加入另一個物種（AQ-97）：物件名稱為 &lt;prefix&gt;_01…，起始位置依物種偏好泳層的中間高度、
        /// 在缸內中央 70% 的範圍以固定亂數種子散佈。物種有自己的模型時使用，否則用 Fish_Basic。
        /// </summary>
        public static void AddSpecies(FishSchool school, FishProfile profile, int count, int seed, string prefix)
        {
            var bounds = school.SwimBounds;
            if (bounds == null || profile == null) return;
            var mesh = profile.Mesh != null && profile.Material != null ? profile.Mesh : AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath);
            var material = profile.Mesh != null && profile.Material != null ? profile.Material : AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
            var substrate = school.Substrate;
            var random = new System.Random(seed);
            var world = bounds.WorldBounds;
            // 起始位置要離開造景物的避讓距離：生在留白內的魚開場就要先轉身滑出來（AQ-99 之後不會再卡住），
            // 底棲魚貼近底砂、最容易生在石頭旁邊。
            var obstacles = Object.FindObjectsByType<SwimObstacle>();
            var clearance = Mathf.Max(profile.BodyLength * 1.1f, profile.BodyLength * .9f + profile.WaveAmplitude + profile.MaxTurnBend) + .015f;
            var placed = new System.Collections.Generic.List<Vector3>();
            for (var i = 0; i < count; i++)
            {
                var fish = new GameObject($"{prefix}_{i + 1:00}");
                fish.SetActive(false);
                fish.transform.SetParent(school.transform, false);
                var p = world.center;
                var bestScore = float.NegativeInfinity;
                for (var attempt = 0; attempt < 64; attempt++)
                {
                    var candidate = world.center + new Vector3(
                        (float)(random.NextDouble() * 2 - 1) * world.extents.x * 0.7f, 0f,
                        (float)(random.NextDouble() * 2 - 1) * world.extents.z * 0.7f);
                    var floor = substrate != null ? substrate.SampleSurfaceY(candidate) : world.min.y;
                    var band = 0.5f * (profile.PreferredDepthMin + profile.PreferredDepthMax);
                    candidate.y = Mathf.Clamp(Mathf.Lerp(floor, world.max.y, band), floor + profile.BodyLength, world.max.y - profile.BodyLength);
                    // 分數：與最近障礙物（扣掉留白）及已放置的魚的距離，取較小者；超過留白就直接採用。
                    var score = float.PositiveInfinity;
                    foreach (var obstacle in obstacles) score = Mathf.Min(score, obstacle.Bake().Distance(candidate, out _) - clearance);
                    foreach (var other in placed) score = Mathf.Min(score, (other - candidate).magnitude - profile.SeparationRadius);
                    if (score > bestScore) { bestScore = score; p = candidate; }
                    if (score >= 0f) break;
                }
                placed.Add(p);
                fish.transform.position = p;
                fish.transform.rotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);
                fish.AddComponent<MeshFilter>().sharedMesh = mesh;
                fish.AddComponent<MeshRenderer>().sharedMaterial = material;
                var motor = fish.AddComponent<FishMotor>();
                var serialized = new SerializedObject(motor);
                serialized.FindProperty("profile").objectReferenceValue = profile;
                serialized.FindProperty("wanderWhenUnsteered").boolValue = false;
                serialized.FindProperty("seed").floatValue = seed + i * 137f;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                fish.AddComponent<FishAgent>().Configure(school, seed + i * 137);
                fish.SetActive(true);
            }
        }

        /// <summary>三條魚沿用階段 1 的固定站位；更多魚則以固定亂數種子散佈，重跑結果一致。</summary>
        private static Vector3 Offset(int index, int fishCount, SwimBounds bounds, System.Random placement)
        {
            if (fishCount <= 3)
            {
                var positions = new[]
                {
                    new Vector3(-0.22f, -0.035f, -0.04f),
                    new Vector3(0f, 0.04f, 0.04f),
                    new Vector3(0.21f, 0f, -0.035f),
                };
                return positions[index];
            }

            // 只用中央 70%，避免一開始就有魚貼在玻璃上觸發閃避。
            var extents = bounds.WorldBounds.extents * 0.7f;
            return new Vector3(
                (float)(placement.NextDouble() * 2f - 1f) * extents.x,
                (float)(placement.NextDouble() * 2f - 1f) * extents.y,
                (float)(placement.NextDouble() * 2f - 1f) * extents.z);
        }

        private static FishProfile LoadProfile(int index)
        {
            var path = $"Assets/_Project/Data/FishProfile_Test_{index + 1:00}.asset";
            var profile = AssetDatabase.LoadAssetAtPath<FishProfile>(path);
            if (profile != null) return profile; // 保留使用者調整，再建場景也不重置。
            profile = ScriptableObject.CreateInstance<FishProfile>();
            var serialized = new SerializedObject(profile);
            serialized.FindProperty("cruiseSpeed").floatValue = 0.045f + index * 0.007f;
            serialized.FindProperty("burstSpeed").floatValue = 0.13f + index * 0.025f;
            serialized.FindProperty("strideLength").floatValue = 0.62f + index * 0.08f;
            serialized.FindProperty("burstDuration").floatValue = 0.28f + index * 0.05f;
            serialized.FindProperty("burstIntervalMin").floatValue = 0.7f + index * 0.12f;
            serialized.FindProperty("burstIntervalMax").floatValue = 1.8f + index * 0.25f;
            serialized.FindProperty("waveAmplitude").floatValue = 0.004f + index * 0.0005f;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(profile, path);
            return profile;
        }
    }
}

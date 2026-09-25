using Aquarium.Fish;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>建立三條共用網格與材質、各自使用不同游動參數的魚。</summary>
    public static class BuildTestFish
    {
        public static void Run(SwimBounds bounds)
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
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);

            var group = new GameObject("Fish");
            var positions = new[] { new Vector3(-0.22f, -0.035f, -0.04f), new Vector3(0f, 0.04f, 0.04f), new Vector3(0.21f, 0f, -0.035f) };
            for (var i = 0; i < 3; i++)
            {
                var profile = LoadProfile(i);
                var fish = new GameObject($"Fish_{i + 1:00}");
                fish.SetActive(false);
                fish.transform.SetParent(group.transform, false);
                fish.transform.position = bounds.WorldBounds.center + positions[i];
                fish.transform.rotation = Quaternion.Euler(0f, 70f + i * 115f, 0f);
                fish.AddComponent<MeshFilter>().sharedMesh = mesh;
                fish.AddComponent<MeshRenderer>().sharedMaterial = material;
                var motor = fish.AddComponent<FishMotor>();
                var serialized = new SerializedObject(motor);
                serialized.FindProperty("profile").objectReferenceValue = profile;
                serialized.FindProperty("wanderWhenUnsteered").boolValue = false;
                serialized.FindProperty("seed").floatValue = 101f + i * 137f;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                fish.AddComponent<FishNavigator>().Configure(bounds, 101 + i * 137);
                fish.SetActive(true);
            }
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

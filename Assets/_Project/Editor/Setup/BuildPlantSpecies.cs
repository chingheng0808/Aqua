using System.IO;
using Aquarium.Plants;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 產生／覆寫示範水草的 PlantProfile（AQ-57）。與 Build Fish Species 相同：每次重設所有欄位，
    /// 自己調的數值請另存資產。網格不存在時先執行 Generate Plant Meshes。
    /// 材質欄位在建立繪製系統時才指定，這裡保留既有值。
    /// </summary>
    public static class BuildPlantSpecies
    {
        internal const string DataFolder = "Assets/_Project/Data/Plants";
        internal const string RotalaPath = DataFolder + "/PlantProfile_Rotala.asset";

        [MenuItem("Aquarium/Setup/Build Plant Species")]
        public static void Run()
        {
            if (AssetDatabase.LoadAssetAtPath<Mesh>(GeneratePlantMeshes.StemMeshPath(0)) == null) GeneratePlantMeshes.Run();
            Directory.CreateDirectory(DataFolder);
            AssetDatabase.Refresh();

            var rotala = LoadOrCreate(RotalaPath);
            var serialized = new SerializedObject(rotala);
            serialized.FindProperty("displayName").stringValue = "紅蝴蝶";
            serialized.FindProperty("kind").enumValueIndex = (int)PlantKind.Stem;
            SetVariants(serialized, GeneratePlantMeshes.StemVariantCount, GeneratePlantMeshes.StemMeshPath);
            serialized.FindProperty("scaleRange").vector2Value = new Vector2(0.85f, 1.15f);
            serialized.FindProperty("tintA").colorValue = Color.white;
            serialized.FindProperty("tintB").colorValue = new Color(0.9f, 0.96f, 0.86f);
            // 一叢約 1.6 cm 寬；成排種植時叢與叢之間留一點空隙。
            serialized.FindProperty("minSpacing").floatValue = 0.018f;
            serialized.FindProperty("stiffness").floatValue = 0.55f;
            serialized.FindProperty("maxBendDegrees").floatValue = 25f;
            serialized.FindProperty("flutter").floatValue = 0.25f;
            serialized.FindProperty("castShadows").boolValue = true;
            serialized.FindProperty("matureHeight").floatValue = 0.15f;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(rotala);

            AssetDatabase.SaveAssets();
            Debug.Log($"[Aquarium] 示範水草已就緒：{RotalaPath}（紅蝴蝶，{GeneratePlantMeshes.StemVariantCount} 個變體）");
        }

        private static PlantProfile LoadOrCreate(string path)
        {
            var profile = AssetDatabase.LoadAssetAtPath<PlantProfile>(path);
            if (profile != null) return profile;
            profile = ScriptableObject.CreateInstance<PlantProfile>();
            AssetDatabase.CreateAsset(profile, path);
            return profile;
        }

        private static void SetVariants(SerializedObject serialized, int count, System.Func<int, string> path)
        {
            var variants = serialized.FindProperty("variants");
            variants.arraySize = count;
            for (var i = 0; i < count; i++)
                variants.GetArrayElementAtIndex(i).objectReferenceValue = AssetDatabase.LoadAssetAtPath<Mesh>(path(i));
        }
    }
}

using System.IO;
using Aquarium.Plants;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 產生／覆寫示範水草的 PlantProfile（AQ-57、AQ-58、AQ-75）：紅蝴蝶、苦草、牛毛氈、莫絲（附生）。與 Build Fish Species 相同：每次重設所有欄位，
    /// 自己調的數值請另存資產。網格不存在時先執行 Generate Plant Meshes。
    /// 三種水草共用 Art/Materials/Plant_Default.mat（Aquarium/Plant）；材質上的參數保留，重建只確認 shader。
    /// </summary>
    public static class BuildPlantSpecies
    {
        internal const string DataFolder = "Assets/_Project/Data/Plants";
        internal const string RotalaPath = DataFolder + "/PlantProfile_Rotala.asset";
        internal const string VallisneriaPath = DataFolder + "/PlantProfile_Vallisneria.asset";
        internal const string EleocharisPath = DataFolder + "/PlantProfile_Eleocharis.asset";
        internal const string JavaMossPath = DataFolder + "/PlantProfile_JavaMoss.asset";
        internal const string MaterialPath = "Assets/_Project/Art/Materials/Plant_Default.mat";

        [MenuItem("Aquarium/Setup/Build Plant Species")]
        public static void Run()
        {
            if (AssetDatabase.LoadAssetAtPath<Mesh>(GeneratePlantMeshes.StemMeshPath(0)) == null ||
                AssetDatabase.LoadAssetAtPath<Mesh>(GeneratePlantMeshes.RibbonMeshPath(0)) == null ||
                AssetDatabase.LoadAssetAtPath<Mesh>(GeneratePlantMeshes.CarpetMeshPath(0)) == null ||
                AssetDatabase.LoadAssetAtPath<Mesh>(GeneratePlantMeshes.MossMeshPath(0)) == null)
                GeneratePlantMeshes.Run();
            Directory.CreateDirectory(DataFolder);
            AssetDatabase.Refresh();
            var material = LoadOrCreateMaterial();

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
            // 生長（AQ-131）：有莖草長得快，需要中等光照。
            serialized.FindProperty("growthHours").floatValue = 120f;
            serialized.FindProperty("lightRequirement").floatValue = 0.8f;
            serialized.FindProperty("nutrientRequirement").floatValue = 0.05f;
            // 修剪與繁殖（AQ-133）：有莖草：剪下頂芽當插枝。
            serialized.FindProperty("trimmableBelow").floatValue = 0.15f;
            serialized.FindProperty("trimmedImmaturity").floatValue = 0.55f;
            serialized.FindProperty("propagation").enumValueIndex = (int)PlantPropagation.Cuttings;
            serialized.FindProperty("yieldPerTrim").intValue = 1;
            serialized.FindProperty("material").objectReferenceValue = material;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(rotala);

            var vallisneria = LoadOrCreate(VallisneriaPath);
            serialized = new SerializedObject(vallisneria);
            serialized.FindProperty("displayName").stringValue = "苦草";
            serialized.FindProperty("kind").enumValueIndex = (int)PlantKind.Ribbon;
            SetVariants(serialized, GeneratePlantMeshes.RibbonVariantCount, GeneratePlantMeshes.RibbonMeshPath);
            serialized.FindProperty("scaleRange").vector2Value = new Vector2(0.8f, 1.1f);
            serialized.FindProperty("tintA").colorValue = Color.white;
            serialized.FindProperty("tintB").colorValue = new Color(0.88f, 0.95f, 0.8f);
            serialized.FindProperty("minSpacing").floatValue = 0.025f;
            // 帶狀葉很軟，隨水流大幅飄動。
            serialized.FindProperty("stiffness").floatValue = 0.15f;
            serialized.FindProperty("maxBendDegrees").floatValue = 70f;
            serialized.FindProperty("flutter").floatValue = 0.35f;
            serialized.FindProperty("castShadows").boolValue = true;
            serialized.FindProperty("matureHeight").floatValue = 0.28f;
            // 生長（AQ-131）：苦草耐陰。
            serialized.FindProperty("growthHours").floatValue = 168f;
            serialized.FindProperty("lightRequirement").floatValue = 0.6f;
            serialized.FindProperty("nutrientRequirement").floatValue = 0.03f;
            // 修剪與繁殖（AQ-133）：苦草：只剪短老葉，靠走莖自己蔓延，不產生插枝。
            serialized.FindProperty("trimmableBelow").floatValue = 0.15f;
            serialized.FindProperty("trimmedImmaturity").floatValue = 0.4f;
            serialized.FindProperty("propagation").enumValueIndex = (int)PlantPropagation.None;
            serialized.FindProperty("yieldPerTrim").intValue = 1;
            serialized.FindProperty("material").objectReferenceValue = material;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(vallisneria);

            var eleocharis = LoadOrCreate(EleocharisPath);
            serialized = new SerializedObject(eleocharis);
            serialized.FindProperty("displayName").stringValue = "牛毛氈";
            serialized.FindProperty("kind").enumValueIndex = (int)PlantKind.Carpet;
            SetVariants(serialized, GeneratePlantMeshes.CarpetVariantCount, GeneratePlantMeshes.CarpetMeshPath);
            serialized.FindProperty("scaleRange").vector2Value = new Vector2(0.75f, 1.2f);
            serialized.FindProperty("tintA").colorValue = Color.white;
            serialized.FindProperty("tintB").colorValue = new Color(0.85f, 0.95f, 0.75f);
            // 草皮要鋪滿，叢與叢幾乎相連。
            serialized.FindProperty("minSpacing").floatValue = 0.008f;
            serialized.FindProperty("stiffness").floatValue = 0.6f;
            serialized.FindProperty("maxBendDegrees").floatValue = 20f;
            serialized.FindProperty("flutter").floatValue = 0.2f;
            // 數千叢都投影太貴；根部變暗由 shader 的高度 AO 補償。
            serialized.FindProperty("castShadows").boolValue = false;
            serialized.FindProperty("matureHeight").floatValue = 0.05f;
            // 生長（AQ-131）：草皮需要強光與充足養分：標準燈只能勉強長。
            serialized.FindProperty("growthHours").floatValue = 240f;
            serialized.FindProperty("lightRequirement").floatValue = 1.2f;
            serialized.FindProperty("nutrientRequirement").floatValue = 0.08f;
            // 修剪與繁殖（AQ-133）：草皮：修剪後可以分株。
            serialized.FindProperty("trimmableBelow").floatValue = 0.2f;
            serialized.FindProperty("trimmedImmaturity").floatValue = 0.5f;
            serialized.FindProperty("propagation").enumValueIndex = (int)PlantPropagation.Division;
            serialized.FindProperty("yieldPerTrim").intValue = 1;
            serialized.FindProperty("material").objectReferenceValue = material;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(eleocharis);

            var moss = LoadOrCreate(JavaMossPath);
            serialized = new SerializedObject(moss);
            serialized.FindProperty("displayName").stringValue = "莫絲";
            serialized.FindProperty("kind").enumValueIndex = (int)PlantKind.Moss;
            // 附生：只種在沉木與石頭表面，跟著造景物移動（AQ-75）。
            serialized.FindProperty("epiphyte").boolValue = true;
            SetVariants(serialized, GeneratePlantMeshes.MossVariantCount, GeneratePlantMeshes.MossMeshPath);
            serialized.FindProperty("scaleRange").vector2Value = new Vector2(0.7f, 1.15f);
            serialized.FindProperty("tintA").colorValue = Color.white;
            serialized.FindProperty("tintB").colorValue = new Color(0.82f, 0.92f, 0.72f);
            // 一團約 3 cm 寬；間距取一半，團與團交疊成一整片。
            serialized.FindProperty("minSpacing").floatValue = 0.011f;
            serialized.FindProperty("stiffness").floatValue = 0.7f;
            serialized.FindProperty("maxBendDegrees").floatValue = 18f;
            serialized.FindProperty("flutter").floatValue = 0.35f;
            // 貼在造景物上，投影幾乎看不到，數量又多。
            serialized.FindProperty("castShadows").boolValue = false;
            serialized.FindProperty("matureHeight").floatValue = 0.012f;
            // 生長（AQ-131）：莫絲很耐陰，但長得慢。
            serialized.FindProperty("growthHours").floatValue = 336f;
            serialized.FindProperty("lightRequirement").floatValue = 0.3f;
            serialized.FindProperty("nutrientRequirement").floatValue = 0.02f;
            // 修剪與繁殖（AQ-133）：莫絲：修剪只是整形，碎片不另外計入庫存。
            serialized.FindProperty("trimmableBelow").floatValue = 0.2f;
            serialized.FindProperty("trimmedImmaturity").floatValue = 0.5f;
            serialized.FindProperty("propagation").enumValueIndex = (int)PlantPropagation.None;
            serialized.FindProperty("yieldPerTrim").intValue = 1;
            serialized.FindProperty("material").objectReferenceValue = material;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(moss);

            AssetDatabase.SaveAssets();
            Debug.Log($"[Aquarium] 示範水草已就緒：紅蝴蝶 {GeneratePlantMeshes.StemVariantCount}、苦草 {GeneratePlantMeshes.RibbonVariantCount}、" +
                      $"牛毛氈 {GeneratePlantMeshes.CarpetVariantCount}、莫絲 {GeneratePlantMeshes.MossVariantCount} 個變體，位於 {DataFolder}/");
        }

        private static Material LoadOrCreateMaterial()
        {
            var shader = Shader.Find("Aquarium/Plant");
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(shader) { name = "Plant_Default" };
                AssetDatabase.CreateAsset(material, MaterialPath);
            }
            else if (material.shader != shader)
            {
                material.shader = shader;
                EditorUtility.SetDirty(material);
            }
            return material;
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

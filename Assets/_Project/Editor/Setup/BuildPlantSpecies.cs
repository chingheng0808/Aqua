using System.Collections.Generic;
using System.IO;
using Aquarium.Plants;
using Aquarium.Recognition;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 產生／覆寫水草的 PlantProfile（AQ-57、AQ-58、AQ-75），內容由 <see cref="Catalog"/> 規格表決定（AQ-137）：
    /// 每一列是一種水草的所有作者值與商品資料，Build Shop Catalog 與 Build Aquascape Assets 也讀同一張表，
    /// 新增水草只要加一列。與 Build Fish Species 相同：每次重設所有欄位並保留 GUID，自己調的數值請另存資產。
    /// 網格不存在時先執行 Generate Plant Meshes。所有水草共用 Art/Materials/Plant_Default.mat（Aquarium/Plant）；材質上的參數保留，重建只確認 shader。
    /// </summary>
    public static class BuildPlantSpecies
    {
        internal const string DataFolder = "Assets/_Project/Data/Plants";
        internal const string RotalaPath = DataFolder + "/PlantProfile_Rotala.asset";
        internal const string VallisneriaPath = DataFolder + "/PlantProfile_Vallisneria.asset";
        internal const string EleocharisPath = DataFolder + "/PlantProfile_Eleocharis.asset";
        internal const string JavaMossPath = DataFolder + "/PlantProfile_JavaMoss.asset";
        internal const string PearlWeedPath = DataFolder + "/PlantProfile_PearlWeed.asset";
        internal const string MaterialPath = "Assets/_Project/Art/Materials/Plant_Default.mat";

        /// <summary>網格族：同一族共用 Generate Plant Meshes 的變體。</summary>
        internal enum MeshFamily
        {
            Stem,
            Ribbon,
            Carpet,
            Moss,
        }

        /// <summary>一種水草的規格（AQ-137）：PlantProfile 的作者值與對應的商品。</summary>
        internal sealed class PlantSpec
        {
            public string Path;
            public string DisplayName;
            public PlantKind Kind;
            public bool Epiphyte;
            public MeshFamily Meshes;
            public Vector2 ScaleRange;
            public Color TintA = Color.white;
            public Color TintB;
            public float MinSpacing;
            public float Stiffness;
            public float MaxBendDegrees;
            public float Flutter;
            public bool CastShadows;
            public float MatureHeight;
            public float GrowthHours;
            public float LightRequirement;
            public float NutrientRequirement;
            public float TrimmableBelow;
            public float TrimmedImmaturity;
            public PlantPropagation Propagation;
            /// <summary>造景調色盤的順序（小的在前）。</summary>
            public int Palette;

            // 照片重建的辨識資料（AQ-154）：catalogId 與商品 id 相同；類群、英文外觀描述與推定位置的預設圖層。
            public string TaxonGroup;
            public string RecognitionDescription;
            public RecognitionLayer Layer;
            // 商品（Build Shop Catalog）：id 是存檔的對應鍵，發布後不要改。
            public string ProductFile;
            public string ProductId;
            public string ProductName;
            public string ProductDescription;
            public int Price;
            public int Quantity;
            public int MaxOwned;
        }

        internal static readonly PlantSpec[] Catalog =
        {
            new PlantSpec
            {
                Path = RotalaPath, DisplayName = "紅蝴蝶", Kind = PlantKind.Stem, Meshes = MeshFamily.Stem, Palette = 1,
                ScaleRange = new Vector2(0.85f, 1.15f), TintB = new Color(0.9f, 0.96f, 0.86f),
                // 一叢約 1.6 cm 寬；成排種植時叢與叢之間留一點空隙。
                MinSpacing = 0.018f, Stiffness = 0.55f, MaxBendDegrees = 25f, Flutter = 0.25f, CastShadows = true, MatureHeight = 0.15f,
                // 生長（AQ-131）：有莖草長得快，需要中等光照。修剪（AQ-133）：剪下頂芽當插枝。
                GrowthHours = 120f, LightRequirement = 0.8f, NutrientRequirement = 0.05f,
                TrimmableBelow = 0.15f, TrimmedImmaturity = 0.55f, Propagation = PlantPropagation.Cuttings,
                TaxonGroup = "plant.stem.red", Layer = RecognitionLayer.Mid,
                RecognitionDescription = "Stem plant with many small narrow leaves along upright stems; the tops turn pink to red under strong light; grows as dense bushes in the midground.",
                ProductFile = "Product_Rotala", ProductId = "plant.rotala", ProductName = "紅蝴蝶（10 叢）",
                ProductDescription = "中景的有莖草，葉片帶紅，成排種植時層次豐富。", Price = 150, Quantity = 10, MaxOwned = 400,
            },
            new PlantSpec
            {
                Path = VallisneriaPath, DisplayName = "苦草", Kind = PlantKind.Ribbon, Meshes = MeshFamily.Ribbon, Palette = 2,
                ScaleRange = new Vector2(0.8f, 1.1f), TintB = new Color(0.88f, 0.95f, 0.8f),
                // 帶狀葉很軟，隨水流大幅飄動。
                MinSpacing = 0.025f, Stiffness = 0.15f, MaxBendDegrees = 70f, Flutter = 0.35f, CastShadows = true, MatureHeight = 0.28f,
                // 生長：耐陰。修剪：只剪短老葉，靠走莖自己蔓延，不產生插枝。
                GrowthHours = 168f, LightRequirement = 0.6f, NutrientRequirement = 0.03f,
                TrimmableBelow = 0.15f, TrimmedImmaturity = 0.4f, Propagation = PlantPropagation.None,
                TaxonGroup = "plant.ribbon", Layer = RecognitionLayer.Back,
                RecognitionDescription = "Long thin ribbon-like bright green leaves growing from the base, often reaching and bending along the water surface; background plant.",
                ProductFile = "Product_Vallisneria", ProductId = "plant.vallisneria", ProductName = "苦草（5 叢）",
                ProductDescription = "後景的帶狀長葉，隨水流大幅飄動。", Price = 120, Quantity = 5, MaxOwned = 150,
            },
            new PlantSpec
            {
                Path = EleocharisPath, DisplayName = "牛毛氈", Kind = PlantKind.Carpet, Meshes = MeshFamily.Carpet, Palette = 0,
                ScaleRange = new Vector2(0.75f, 1.2f), TintB = new Color(0.85f, 0.95f, 0.75f),
                // 草皮要鋪滿，叢與叢幾乎相連；數千叢都投影太貴，根部變暗由 shader 的高度 AO 補償。
                MinSpacing = 0.008f, Stiffness = 0.6f, MaxBendDegrees = 20f, Flutter = 0.2f, CastShadows = false, MatureHeight = 0.05f,
                // 生長：需要強光與充足養分，標準燈只能勉強長。修剪：可以分株。
                GrowthHours = 240f, LightRequirement = 1.2f, NutrientRequirement = 0.08f,
                TrimmableBelow = 0.2f, TrimmedImmaturity = 0.5f, Propagation = PlantPropagation.Division,
                TaxonGroup = "plant.carpet", Layer = RecognitionLayer.Front,
                RecognitionDescription = "Very fine grass-like needle leaves forming a low dense lawn over the substrate in the foreground.",
                ProductFile = "Product_Eleocharis", ProductId = "plant.eleocharis", ProductName = "牛毛氈（30 叢）",
                ProductDescription = "前景草皮，細密的針狀葉鋪滿底砂。", Price = 180, Quantity = 30, MaxOwned = 3000,
            },
            new PlantSpec
            {
                // 附生：只種在沉木與石頭表面，跟著造景物移動（AQ-75）。
                Path = JavaMossPath, DisplayName = "莫絲", Kind = PlantKind.Moss, Epiphyte = true, Meshes = MeshFamily.Moss, Palette = 3,
                ScaleRange = new Vector2(0.7f, 1.15f), TintB = new Color(0.82f, 0.92f, 0.72f),
                // 一團約 3 cm 寬；間距取一半，團與團交疊成一整片。貼在造景物上，投影幾乎看不到，數量又多。
                MinSpacing = 0.011f, Stiffness = 0.7f, MaxBendDegrees = 18f, Flutter = 0.35f, CastShadows = false, MatureHeight = 0.012f,
                // 生長：很耐陰，但長得慢。修剪：只是整形，碎片不另外計入庫存。
                GrowthHours = 336f, LightRequirement = 0.3f, NutrientRequirement = 0.02f,
                TrimmableBelow = 0.2f, TrimmedImmaturity = 0.5f, Propagation = PlantPropagation.None,
                TaxonGroup = "plant.moss", Layer = RecognitionLayer.Host,
                RecognitionDescription = "Dense dark green fluffy moss growing attached to driftwood or rocks in soft irregular clumps.",
                ProductFile = "Product_JavaMoss", ProductId = "plant.java_moss", ProductName = "莫絲（10 團）",
                ProductDescription = "附生水草，只能種在沉木與石頭表面。", Price = 100, Quantity = 10, MaxOwned = 300,
            },
            new PlantSpec
            {
                // 首批新增內容（AQ-137）：珍珠草。沿用有莖草網格，較矮、較細、偏亮綠，適合中前景的過渡。
                Path = PearlWeedPath, DisplayName = "珍珠草", Kind = PlantKind.Stem, Meshes = MeshFamily.Stem, Palette = 4,
                ScaleRange = new Vector2(0.55f, 0.75f), TintA = new Color(0.86f, 1f, 0.78f), TintB = new Color(0.74f, 0.92f, 0.62f),
                MinSpacing = 0.013f, Stiffness = 0.45f, MaxBendDegrees = 30f, Flutter = 0.3f, CastShadows = true, MatureHeight = 0.09f,
                // 生長快、光照需求中等；修剪後可得插枝。
                GrowthHours = 96f, LightRequirement = 0.7f, NutrientRequirement = 0.04f,
                TrimmableBelow = 0.15f, TrimmedImmaturity = 0.5f, Propagation = PlantPropagation.Cuttings,
                TaxonGroup = "plant.stem.green", Layer = RecognitionLayer.Mid,
                RecognitionDescription = "Stem plant with tiny round light-green leaves on thin stems; forms compact bright green bushes in the mid- and foreground.",
                ProductFile = "Product_PearlWeed", ProductId = "plant.pearl_weed", ProductName = "珍珠草（10 叢）",
                ProductDescription = "葉片細小的亮綠色有莖草，長得快，適合中前景的過渡與修剪成草叢。", Price = 130, Quantity = 10, MaxOwned = 400,
            },
        };

        /// <summary>依調色盤順序排列的水草 Profile 路徑（Build Aquascape Assets 使用）。</summary>
        internal static List<string> PalettePaths()
        {
            var specs = new List<PlantSpec>(Catalog);
            specs.Sort((a, b) => a.Palette.CompareTo(b.Palette));
            return specs.ConvertAll(spec => spec.Path);
        }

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
            foreach (var spec in Catalog) Apply(spec, material);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Aquarium] 水草已就緒：{string.Join("、", System.Array.ConvertAll(Catalog, s => s.DisplayName))}（共 {Catalog.Length} 種），位於 {DataFolder}/");
        }

        private static void Apply(PlantSpec spec, Material material)
        {
            var profile = LoadOrCreate(spec.Path);
            var serialized = new SerializedObject(profile);
            serialized.FindProperty("displayName").stringValue = spec.DisplayName;
            Recognition.RecognitionAuthoring.Write(serialized, spec.ProductId, spec.TaxonGroup, spec.RecognitionDescription, spec.Layer);
            serialized.FindProperty("kind").enumValueIndex = (int)spec.Kind;
            serialized.FindProperty("epiphyte").boolValue = spec.Epiphyte;
            switch (spec.Meshes)
            {
                case MeshFamily.Stem: SetVariants(serialized, GeneratePlantMeshes.StemVariantCount, GeneratePlantMeshes.StemMeshPath); break;
                case MeshFamily.Ribbon: SetVariants(serialized, GeneratePlantMeshes.RibbonVariantCount, GeneratePlantMeshes.RibbonMeshPath); break;
                case MeshFamily.Carpet: SetVariants(serialized, GeneratePlantMeshes.CarpetVariantCount, GeneratePlantMeshes.CarpetMeshPath); break;
                default: SetVariants(serialized, GeneratePlantMeshes.MossVariantCount, GeneratePlantMeshes.MossMeshPath); break;
            }
            serialized.FindProperty("scaleRange").vector2Value = spec.ScaleRange;
            serialized.FindProperty("tintA").colorValue = spec.TintA;
            serialized.FindProperty("tintB").colorValue = spec.TintB;
            serialized.FindProperty("minSpacing").floatValue = spec.MinSpacing;
            serialized.FindProperty("stiffness").floatValue = spec.Stiffness;
            serialized.FindProperty("maxBendDegrees").floatValue = spec.MaxBendDegrees;
            serialized.FindProperty("flutter").floatValue = spec.Flutter;
            serialized.FindProperty("castShadows").boolValue = spec.CastShadows;
            serialized.FindProperty("matureHeight").floatValue = spec.MatureHeight;
            serialized.FindProperty("growthHours").floatValue = spec.GrowthHours;
            serialized.FindProperty("lightRequirement").floatValue = spec.LightRequirement;
            serialized.FindProperty("nutrientRequirement").floatValue = spec.NutrientRequirement;
            serialized.FindProperty("trimmableBelow").floatValue = spec.TrimmableBelow;
            serialized.FindProperty("trimmedImmaturity").floatValue = spec.TrimmedImmaturity;
            serialized.FindProperty("propagation").enumValueIndex = (int)spec.Propagation;
            serialized.FindProperty("yieldPerTrim").intValue = 1;
            serialized.FindProperty("material").objectReferenceValue = material;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(profile);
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

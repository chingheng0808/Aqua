using Aquarium.Fish;
using Aquarium.Recognition;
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
    /// 外觀（AQ-89）：每個物種一份 FishAppearance（Data/FishAppearance_*.asset），同樣覆寫所有欄位並保留 GUID。
    /// </summary>
    public static class BuildFishSpecies
    {
        internal const string DataFolder = "Assets/_Project/Data";

        /// <summary>一個物種的作者值。未列出的欄位沿用 FishProfile 的預設值。</summary>
        internal sealed class Species
        {
            public string FileName;
            public string Summary;

            public float BodyLength;
            // 網格的繪製倍率（AQ-144）：沿用其他物種的網格時縮放成這個物種的大小。
            public float MeshScale = 1f;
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

            public Look Look;

            /// <summary>
            /// 物種網格的名稱：Art/Meshes/Fish_&lt;名稱&gt;.asset 與 Art/Materials/Fish_&lt;名稱&gt;.mat。
            /// 外部模型由 Import Fish Models 產生（AQ-97），程序化的由 Generate Fish Mesh 產生（AQ-96）；
            /// 留空或資產還不存在時沿用共用的 Fish_Basic。
            /// </summary>
            public string Model;

            /// <summary>底棲行為（AQ-98）：貼底滑行、翻土、吸附缸壁、上浮換氣。其餘行為參數沿用 FishProfile 的預設值。</summary>
            public bool BottomBehavior;
            // 飼養建議（AQ-134）
            public int MinGroupSize = 1;
            public FishZone Zone = FishZone.Middle;
            public float MinTankLiters = 20f;
            public FishTemperament Temperament = FishTemperament.Peaceful;
            // 個體差異（AQ-146）：每個特徵的標準差，常態分布。
            public FishVariation Variation = FishVariation.Default;
            // 照片重建的辨識資料（AQ-154）：catalogId 與商品 id 相同；類群與給辨識模型看的英文外觀描述。
            public string TaxonGroup;
            public string RecognitionDescription;
            // 商品（AQ-137，Build Shop Catalog 讀這裡）：id 是存檔的對應鍵，發布後不要改。
            public string ProductFile;
            public string ProductId;
            public string ProductName;
            public string ProductDescription;
            public int Price;
            public int MaxOwned;
        }

        /// <summary>一個物種的外觀作者值（寫進 FishAppearance）。</summary>
        internal sealed class Look
        {
            public Color Tint;
            public float Smoothness, Metallic;
            public float ScaleSize, ScaleNormal;
            public float Iridescence;
            public Vector2 Film;
            public Vector4 Band;
            public Color FinColor;
            public float FinOpacity, FinStrength;
            public float EyeSmoothness = 0.95f, EyeHighlight = 1.5f;
            public Vector2 EyePosition = new Vector2(0.88f, 0.35f);
            public float EyeRadius = 0.04f;
            public Color Iris = new Color(0.75f, 0.78f, 0.8f);
            // 花紋（AQ-95）：非虹彩色帶與斑點。
            public FishAppearance.PatternBand[] Patterns = new FishAppearance.PatternBand[0];
            public Color SpotColor = new Color(0.08f, 0.09f, 0.07f);
            public float SpotStrength, SpotSpacing = 0.08f, SpotCoverage = 0.5f, SpotRadius = 0.3f;
            public Vector4 SpotRegion = new Vector4(0f, 1.5f, 0.9f, 0.1f);
            public int SpotSeed;
        }

        // 速度以體長／秒思考：巡航約 1 BL/s、衝刺約 3 BL/s，小型魚轉向較靈活。
        internal static readonly Species[] Catalog =
        {
            new Species
            {
                FileName = "FishProfile_NeonTetra",
                Summary = "燈科魚：緊密群游、泳層中段",
                MinGroupSize = 8, Zone = FishZone.Middle, MinTankLiters = 40f, Temperament = FishTemperament.Peaceful | FishTemperament.Shy,
                // 燈科魚：個體間差異小，主要是體長與藍帶的亮度。
                Variation = new FishVariation
                {
                    size = 0.07f, speed = 0.05f, hue = 4f, saturation = 0.06f, value = 0.08f,
                    patternShift = 0.03f, patternWidth = 0.08f, fin = 0.06f, clampSigmas = 2.5f, individualSpots = false,
                },
                TaxonGroup = "fish.tetra.small",
                RecognitionDescription = "Small slender tetra (about 3 cm) with an iridescent electric-blue stripe from the eye to the adipose fin and a red band on the lower rear half of the body; silvery belly; swims in tight schools in the middle of the tank.",
                ProductFile = "Product_NeonTetra", ProductId = "fish.neon_tetra", ProductName = "霓虹燈", Price = 60, MaxOwned = 40,
                ProductDescription = "藍色螢光帶與紅色後半身的小型群游魚，喜歡成群在中層游動。",
                // 專屬的程序化網格（AQ-96）：Generate Fish Mesh 產生的 Fish_NeonTetra，細長、全長 3.5 cm，有脂鰭與臀鰭。
                Model = "NeonTetra",
                BodyLength = 0.035f, StrideLength = 0.65f,
                MinSpeed = 0.012f, CruiseSpeed = 0.035f, BurstSpeed = 0.12f, BurstAcceleration = 0.7f,
                BurstDuration = 0.25f, BurstIntervalMin = 0.6f, BurstIntervalMax = 1.6f, DragCoefficient = 1.4f,
                MaxTurnRate = 140f,
                PreferredDepthMin = 0.25f, PreferredDepthMax = 0.65f, DepthWeight = 1.4f,
                NeighborRadiusBodyLengths = 7f, SeparationRadiusBodyLengths = 1.6f,
                SeparationWeight = 1.6f, AlignmentWeight = 1.4f, CohesionWeight = 0.8f,
                SchoolingTightness = 0.9f, MaxNeighbors = 10,
                FleeSpeedMultiplier = 2.4f, StartleDuration = 2.5f, StartleTightnessBoost = 0.4f,
                // 銀色身體、細鱗；側線上一條從眼後延伸到脂鰭前的霓虹藍帶，鰭幾乎透明。
                // 薄膜干涉：常見的觀看角度（cos ≈ 0.85）下光程約 650 nm（R 一個整波長最暗、B 接近半波長最亮）
                // → 膜厚 245～270 nm 為藍到青，正面看偏青、斜看往藍紫偏。鱗片法線 0.3（邊緣網紋的傾角約 10°）。
                Look = new Look
                {
                    Tint = new Color(0.78f, 0.82f, 0.86f), Smoothness = 0.7f, Metallic = 0.25f,
                    ScaleSize = 0.04f, ScaleNormal = 0.3f,
                    Iridescence = 1.2f, Film = new Vector2(245f, 270f), Band = new Vector4(0.2f, 0.18f, 0.95f, 0.3f),
                    FinColor = new Color(0.9f, 0.92f, 0.95f), FinOpacity = 0.35f, FinStrength = 1f,
                    // 眼睛大（約體長的 9%），虹膜銀藍色。
                    EyePosition = new Vector2(0.88f, 0.3f), EyeRadius = 0.045f, Iris = new Color(0.72f, 0.8f, 0.88f),
                    // 代表性的紅色（AQ-95）：緊貼藍帶下方，從身體中段到尾柄的下半身；腹部前段維持銀白。
                    // 身體往尾端變細（along 0.3 處高度只剩 ±0.31），帶中心不能太低，否則後半身只剩腹緣一條線。
                    Patterns = new[]
                    {
                        new FishAppearance.PatternBand
                        {
                            color = new Color(0.78f, 0.1f, 0.08f), strength = 0.9f,
                            band = new Vector4(-0.2f, 0.46f, 0.56f, 0.08f), softness = 0.25f,
                        },
                    },
                },
            },
            new Species
            {
                FileName = "FishProfile_Guppy",
                Summary = "孔雀魚：鬆散、泳層偏上",
                MinGroupSize = 3, Zone = FishZone.Top, MinTankLiters = 30f, Temperament = FishTemperament.Peaceful | FishTemperament.LongFinned,
                // 孔雀魚：人工選育，體色與尾鰭的個體差異最大。
                Variation = new FishVariation
                {
                    size = 0.10f, speed = 0.06f, hue = 18f, saturation = 0.15f, value = 0.12f,
                    patternShift = 0.06f, patternWidth = 0.15f, fin = 0.18f, clampSigmas = 2.5f, individualSpots = true,
                },
                TaxonGroup = "fish.livebearer",
                RecognitionDescription = "Small livebearer (3-5 cm). Males have large colorful fan-shaped tails (red, blue, yellow or patterned) and spotted bodies; females are larger and grey-olive with short tails; swims near the surface.",
                ProductFile = "Product_Guppy", ProductId = "fish.guppy", ProductName = "孔雀魚", Price = 80, MaxOwned = 20,
                ProductDescription = "尾鰭寬大、色彩鮮豔，活潑好動，多在上層游動。",
                BodyLength = 0.05f, StrideLength = 0.7f,
                MinSpeed = 0.02f, CruiseSpeed = 0.05f, BurstSpeed = 0.16f, BurstAcceleration = 0.6f,
                BurstDuration = 0.35f, BurstIntervalMin = 0.8f, BurstIntervalMax = 2.5f, DragCoefficient = 1.2f,
                MaxTurnRate = 100f,
                PreferredDepthMin = 0.45f, PreferredDepthMax = 0.95f, DepthWeight = 0.8f,
                NeighborRadiusBodyLengths = 5f, SeparationRadiusBodyLengths = 2f,
                SeparationWeight = 1.6f, AlignmentWeight = 0.6f, CohesionWeight = 0.35f,
                SchoolingTightness = 0.25f, MaxNeighbors = 6,
                FleeSpeedMultiplier = 2f, StartleDuration = 2f, StartleTightnessBoost = 0.25f,
                // 花紋來自貼圖（色調白色不改色）；身體帶淡淡的寬幅虹彩，大尾鰭背光時透出暖色。
                Look = new Look
                {
                    Tint = Color.white, Smoothness = 0.6f, Metallic = 0.1f,
                    ScaleSize = 0.03f, ScaleNormal = 0.2f,
                    Iridescence = 0.35f, Film = new Vector2(350f, 550f), Band = new Vector4(0f, 0.6f, 1f, 0.3f),
                    FinColor = new Color(1f, 0.6f, 0.35f), FinOpacity = 0.45f, FinStrength = 1.8f,
                    // 模型本身的貼圖已經有眼睛，不畫程序化眼睛。
                    EyeRadius = 0f,
                },
            },
            new Species
            {
                FileName = "FishProfile_Corydoras",
                Summary = "鼠魚：底棲、幾乎不成群，貼底滑行、翻土、吸附缸壁",
                MinGroupSize = 5, Zone = FishZone.Bottom, MinTankLiters = 60f, Temperament = FishTemperament.Peaceful,
                // 鼠魚：斑點排列每條不同，體色深淺中等差異。
                Variation = new FishVariation
                {
                    size = 0.08f, speed = 0.05f, hue = 4f, saturation = 0.08f, value = 0.10f,
                    patternShift = 0.04f, patternWidth = 0.10f, fin = 0.06f, clampSigmas = 2.5f, individualSpots = true,
                },
                TaxonGroup = "fish.catfish.bottom",
                RecognitionDescription = "Small armored catfish (5-6 cm) with a bronze-green metallic body, rounded snout, short barbels and a down-turned mouth; rests and forages on the substrate in groups.",
                ProductFile = "Product_Corydoras", ProductId = "fish.corydoras", ProductName = "青銅鼠魚", Price = 120, MaxOwned = 12,
                ProductDescription = "底棲魚，貼著底砂覓食翻土，偶爾吸附在玻璃上或衝到水面換氣。",
                Model = "Corydoras",
                BottomBehavior = true,
                BodyLength = 0.06f, StrideLength = 0.55f,
                MinSpeed = 0.008f, CruiseSpeed = 0.03f, BurstSpeed = 0.1f, BurstAcceleration = 0.5f,
                BurstDuration = 0.3f, BurstIntervalMin = 1.2f, BurstIntervalMax = 3.5f, DragCoefficient = 1.6f,
                MaxTurnRate = 80f,
                PreferredDepthMin = 0f, PreferredDepthMax = 0.25f, DepthWeight = 2f,
                NeighborRadiusBodyLengths = 4f, SeparationRadiusBodyLengths = 2.2f,
                SeparationWeight = 1.8f, AlignmentWeight = 0.3f, CohesionWeight = 0.2f,
                SchoolingTightness = 0.15f, MaxNeighbors = 4,
                FleeSpeedMultiplier = 2.6f, StartleDuration = 3f, StartleTightnessBoost = 0.15f,
                // AQ-97：改用外部的青銅鼠魚模型（貼圖已有青銅底色、體側暗綠斑帶與眼睛），色調不再染色、不畫程序化眼睛；
                // 骨板的細節由貼圖提供，關閉程序化鱗片（體長 6 cm 的 5% 鱗片在微距下像一顆顆圓點）；虹彩只留一點，讓體側在斜光下帶青綠金屬光澤。
                Look = new Look
                {
                    Tint = new Color(0.92f, 0.92f, 0.9f), Smoothness = 0.45f, Metallic = 0.1f,
                    ScaleSize = 0.05f, ScaleNormal = 0f,
                    Iridescence = 0.12f, Film = new Vector2(280f, 320f), Band = new Vector4(0.1f, 0.5f, 0.95f, 0.2f),
                    FinColor = new Color(0.85f, 0.8f, 0.7f), FinOpacity = 0.6f, FinStrength = 0.8f,
                    EyeRadius = 0f,
                    // 體側的深色小斑點（AQ-95）：疊在貼圖的青銅底色上，只在體側中段、不到腹部與頭部。
                    SpotColor = new Color(0.1f, 0.12f, 0.08f), SpotStrength = 0.6f,
                    SpotSpacing = 0.055f, SpotCoverage = 0.6f, SpotRadius = 0.28f,
                    SpotRegion = new Vector4(0.15f, 1.3f, 0.85f, 0.12f), SpotSeed = 7,
                },
            },
            new Species
            {
                FileName = "FishProfile_GreenNeon",
                Summary = "綠蓮燈：比燈科魚更小、群游更緊密，受驚反應快",
                MinGroupSize = 10, Zone = FishZone.Middle, MinTankLiters = 40f, Temperament = FishTemperament.Peaceful | FishTemperament.Shy,
                // 綠蓮燈：與燈科魚同屬，個體差異同樣小。
                Variation = new FishVariation
                {
                    size = 0.06f, speed = 0.05f, hue = 4f, saturation = 0.06f, value = 0.08f,
                    patternShift = 0.03f, patternWidth = 0.08f, fin = 0.05f, clampSigmas = 2.5f, individualSpots = false,
                },
                TaxonGroup = "fish.tetra.small",
                RecognitionDescription = "Very small slender tetra (about 2.5-3 cm) with a wide iridescent blue-green stripe running the full length from the eye to the base of the tail; red only on the lower rear belly; olive back; swims in very tight large schools.",
                ProductFile = "Product_GreenNeon", ProductId = "fish.green_neon", ProductName = "綠蓮燈", Price = 70, MaxOwned = 40,
                ProductDescription = "比燈科魚更綠、更小，藍綠色帶一路延伸到尾柄；喜歡大群，10 條以上才安心。",
                // 沿用燈科魚的程序化網格（全長 3.5 cm），繪製時縮成 0.8 倍 = 2.8 cm。
                Model = "NeonTetra", MeshScale = 0.8f,
                // 游泳參數由燈科魚以體長等比例縮小（體長／秒相同）；小魚轉向更靈活。
                BodyLength = 0.028f, StrideLength = 0.65f,
                MinSpeed = 0.0096f, CruiseSpeed = 0.028f, BurstSpeed = 0.096f, BurstAcceleration = 0.56f,
                BurstDuration = 0.22f, BurstIntervalMin = 0.5f, BurstIntervalMax = 1.4f, DragCoefficient = 1.4f,
                MaxTurnRate = 150f,
                PreferredDepthMin = 0.35f, PreferredDepthMax = 0.75f, DepthWeight = 1.4f,
                // 比燈科魚更緊密：鄰居多、間距小、對齊與聚集更強。
                NeighborRadiusBodyLengths = 7f, SeparationRadiusBodyLengths = 1.4f,
                SeparationWeight = 1.6f, AlignmentWeight = 1.6f, CohesionWeight = 0.95f,
                SchoolingTightness = 0.95f, MaxNeighbors = 12,
                // 受驚反應快：逃竄更快、更久，群體收得更緊。
                FleeSpeedMultiplier = 2.7f, StartleDuration = 3f, StartleTightnessBoost = 0.5f,
                // 銀白腹部、暗橄欖色背部；藍綠色帶比燈科魚更寬、更長（從眼睛一路到尾柄），紅色只在腹部後段的下緣。
                // 膜厚 270～290 nm：常見的觀看角度（cos ≈ 0.85）下 G、B 都亮、R 暗 → 藍綠；正面看偏綠、斜看往藍紫偏
                // （燈科魚 245～270 nm 偏藍）。
                Look = new Look
                {
                    Tint = new Color(0.8f, 0.84f, 0.84f), Smoothness = 0.7f, Metallic = 0.25f,
                    ScaleSize = 0.04f, ScaleNormal = 0.3f,
                    Iridescence = 1.3f, Film = new Vector2(270f, 290f), Band = new Vector4(0.22f, 0.22f, 0.92f, 0.06f),
                    FinColor = new Color(0.9f, 0.93f, 0.92f), FinOpacity = 0.3f, FinStrength = 1f,
                    EyePosition = new Vector2(0.88f, 0.3f), EyeRadius = 0.05f, Iris = new Color(0.7f, 0.82f, 0.82f),
                    Patterns = new[]
                    {
                        // 背部：色帶上方的暗橄欖色。側面看得到的身體高度約在 ±0.6 內，帶中心不能太高，否則只剩背脊一條線。
                        new FishAppearance.PatternBand
                        {
                            color = new Color(0.22f, 0.24f, 0.13f), strength = 0.85f,
                            band = new Vector4(0.62f, 0.36f, 1f, 0f), softness = 0.15f,
                        },
                        // 紅色：只在腹部後段的下緣，面積明顯比燈科魚小（燈科魚是中段到尾柄的整個下半身）。
                        new FishAppearance.PatternBand
                        {
                            color = new Color(0.78f, 0.1f, 0.08f), strength = 0.9f,
                            band = new Vector4(-0.4f, 0.36f, 0.5f, 0.1f), softness = 0.18f,
                        },
                    },
                },
            },
        };

        [MenuItem("Aquarium/Setup/Build Fish Species")]
        public static void Run()
        {
            var created = 0;
            var updated = 0;
            // 外觀資產先建好（在 StartAssetEditing 之外），FishProfile 才引用得到。
            var looks = new System.Collections.Generic.Dictionary<Species, FishAppearance>();
            foreach (var species in Catalog) looks[species] = SaveAppearance(species);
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
                        Apply(profile, species, looks[species]);
                        AssetDatabase.CreateAsset(profile, path);
                        created++;
                    }
                    else
                    {
                        Apply(profile, species, looks[species]);
                        updated++;
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            ImportPearlNeon.RestoreAvailable();
            AssetDatabase.SaveAssets();
            Debug.Log($"[Aquarium] 示範物種已就緒：新增 {created} 個、覆寫 {updated} 個，位於 {DataFolder}/。\n" +
                      string.Join("\n", System.Array.ConvertAll(Catalog, s => $"　{s.FileName} — {s.Summary}")));
        }

        /// <summary>寫入（或建立）這個物種的 FishAppearance，覆寫所有欄位並保留 GUID。</summary>
        private static FishAppearance SaveAppearance(Species species)
        {
            var path = $"{DataFolder}/{species.FileName.Replace("FishProfile_", "FishAppearance_")}.asset";
            var appearance = AssetDatabase.LoadAssetAtPath<FishAppearance>(path);
            if (appearance == null)
            {
                appearance = ScriptableObject.CreateInstance<FishAppearance>();
                AssetDatabase.CreateAsset(appearance, path);
            }
            var look = species.Look;
            var serialized = new SerializedObject(appearance);
            serialized.FindProperty("tint").colorValue = look.Tint;
            serialized.FindProperty("baseMap").objectReferenceValue = null;
            serialized.FindProperty("smoothness").floatValue = look.Smoothness;
            serialized.FindProperty("metallic").floatValue = look.Metallic;
            serialized.FindProperty("scaleSize").floatValue = look.ScaleSize;
            serialized.FindProperty("scaleNormalStrength").floatValue = look.ScaleNormal;
            serialized.FindProperty("iridescenceStrength").floatValue = look.Iridescence;
            serialized.FindProperty("filmThickness").vector2Value = look.Film;
            serialized.FindProperty("iridescenceBand").vector4Value = look.Band;
            serialized.FindProperty("iridescenceMask").objectReferenceValue = null;
            serialized.FindProperty("finTransmission").colorValue = look.FinColor;
            serialized.FindProperty("finOpacity").floatValue = look.FinOpacity;
            serialized.FindProperty("finTransmissionStrength").floatValue = look.FinStrength;
            serialized.FindProperty("eyeSmoothness").floatValue = look.EyeSmoothness;
            serialized.FindProperty("eyeHighlight").floatValue = look.EyeHighlight;
            serialized.FindProperty("eyePosition").vector2Value = look.EyePosition;
            serialized.FindProperty("eyeRadius").floatValue = look.EyeRadius;
            serialized.FindProperty("irisColor").colorValue = look.Iris;
            var patterns = serialized.FindProperty("patterns");
            patterns.arraySize = look.Patterns.Length;
            for (var i = 0; i < look.Patterns.Length; i++)
            {
                var element = patterns.GetArrayElementAtIndex(i);
                element.FindPropertyRelative("color").colorValue = look.Patterns[i].color;
                element.FindPropertyRelative("strength").floatValue = look.Patterns[i].strength;
                element.FindPropertyRelative("band").vector4Value = look.Patterns[i].band;
                element.FindPropertyRelative("softness").floatValue = look.Patterns[i].softness;
            }
            serialized.FindProperty("spotColor").colorValue = look.SpotColor;
            serialized.FindProperty("spotStrength").floatValue = look.SpotStrength;
            serialized.FindProperty("spotSpacing").floatValue = look.SpotSpacing;
            serialized.FindProperty("spotCoverage").floatValue = look.SpotCoverage;
            serialized.FindProperty("spotRadius").floatValue = look.SpotRadius;
            serialized.FindProperty("spotRegion").vector4Value = look.SpotRegion;
            serialized.FindProperty("spotSeed").intValue = look.SpotSeed;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(appearance);
            return appearance;
        }

        private static void Apply(FishProfile profile, Species species, FishAppearance appearance)
        {
            var serialized = new SerializedObject(profile);
            serialized.FindProperty("appearance").objectReferenceValue = appearance;
            var hasModel = !string.IsNullOrEmpty(species.Model);
            serialized.FindProperty("mesh").objectReferenceValue = hasModel ? AssetDatabase.LoadAssetAtPath<Mesh>($"Assets/_Project/Art/Meshes/Fish_{species.Model}.asset") : null;
            serialized.FindProperty("material").objectReferenceValue = hasModel ? AssetDatabase.LoadAssetAtPath<Material>($"Assets/_Project/Art/Materials/Fish_{species.Model}.mat") : null;

            Recognition.RecognitionAuthoring.Write(serialized, species.ProductId, species.TaxonGroup, species.RecognitionDescription, RecognitionLayer.Mid);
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

            serialized.FindProperty("meshScale").floatValue = species.MeshScale;
            // 變形量是公尺，必須隨體長縮放，否則小魚會扭得比身體還寬。
            // 擺動在網格空間計算、繪製時才乘上網格倍率，所以以網格本身的長度換算。
            var meshLength = species.BodyLength / species.MeshScale;
            var bodyScale = meshLength / 0.05f;
            serialized.FindProperty("waveAmplitude").floatValue = 0.1f * meshLength;
            serialized.FindProperty("maxTurnBend").floatValue = 0.08f * meshLength;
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

            // 底棲行為（AQ-98）：開關依物種，其餘參數一律寫回預設值，重跑結果一致。
            serialized.FindProperty("bottomBehavior").boolValue = species.BottomBehavior;
            // 飼養建議（AQ-134）。
            serialized.FindProperty("minGroupSize").intValue = species.MinGroupSize;
            serialized.FindProperty("activityZone").enumValueIndex = (int)species.Zone;
            serialized.FindProperty("minTankLiters").floatValue = species.MinTankLiters;
            serialized.FindProperty("loadFactor").floatValue = 1f;
            serialized.FindProperty("temperament").intValue = (int)species.Temperament;
            // 個體差異（AQ-146）。
            var variation = species.Variation;
            serialized.FindProperty("variation.size").floatValue = variation.size;
            serialized.FindProperty("variation.speed").floatValue = variation.speed;
            serialized.FindProperty("variation.hue").floatValue = variation.hue;
            serialized.FindProperty("variation.saturation").floatValue = variation.saturation;
            serialized.FindProperty("variation.value").floatValue = variation.value;
            serialized.FindProperty("variation.patternShift").floatValue = variation.patternShift;
            serialized.FindProperty("variation.patternWidth").floatValue = variation.patternWidth;
            serialized.FindProperty("variation.fin").floatValue = variation.fin;
            serialized.FindProperty("variation.clampSigmas").floatValue = variation.clampSigmas;
            serialized.FindProperty("variation.individualSpots").boolValue = variation.individualSpots;
            serialized.FindProperty("glideSeconds").vector2Value = new Vector2(5f, 12f);
            serialized.FindProperty("glideSpeedFactor").floatValue = 0.45f;
            serialized.FindProperty("forageChance").floatValue = 0.55f;
            serialized.FindProperty("clingChance").floatValue = 0.12f;
            serialized.FindProperty("breatheChance").floatValue = 0.02f;
            serialized.FindProperty("forageSeconds").vector2Value = new Vector2(2.5f, 6f);
            serialized.FindProperty("foragePitch").floatValue = 35f;
            serialized.FindProperty("clingSeconds").vector2Value = new Vector2(4f, 12f);
            serialized.FindProperty("clingPitch").floatValue = 60f;

            // 導航已接上，佔位漂移不應再介入。
            serialized.FindProperty("wanderYawRange").floatValue = 0f;
            serialized.FindProperty("wanderPitchRange").floatValue = 0f;

            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(profile);
        }
    }
}

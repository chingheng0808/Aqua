using Aquarium.Fish;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 階段 8 的遊戲場景（AQ-108）：以 Build Showcase Scene 的流程重建 AquariumGame.unity，再加入遊戲狀態（錢包、庫存）與商店 UI。
    /// Showcase 維持階段 6 的驗收用途，不修改。內容與既有檔案只差 fileID 時保留原檔。
    /// </summary>
    public static class BuildGameScene
    {
        internal const string ScenePath = "Assets/_Project/Scenes/AquariumGame.unity";
        internal const string VisualTreePath = BuildAquascapeAssets.UIFolder + "/ShopUI.uxml";
        internal const string WaterQualityProfilePath = "Assets/_Project/Data/Simulation/WaterQuality_Default.asset";
        internal const string RatingProfilePath = "Assets/_Project/Data/Simulation/AquariumRating_Default.asset";
        private const string RootName = "Game";
        private const int FishCount = 14;

        [MenuItem("Aquarium/Setup/Build Game Scene")]
        public static void Run()
        {
            if (AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath) == null ||
                AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath) == null)
                BuildShopCatalog.Run();
            var tetra = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_NeonTetra.asset");
            BuildTestScene.Run(FishCount, tetra, scenePath: ScenePath, afterBuild: scene =>
            {
                if (SetupStage4Atmosphere.Build(scene) != null) SetupLightShafts.Build(scene);
                BuildAquascapeScene.Build(scene);
                BuildShowcaseScene.Build(scene);
                Build(scene);
            });
        }

        /// <summary>在場景中加入階段 8 的內容。</summary>
        internal static GameObject Build(Scene scene)
        {
            var root = new GameObject(RootName);
            SceneManager.MoveGameObjectToScene(root, scene);
            // 放魚（AQ-118）：掛在魚群上，購買活體時從水面附近入缸。
            var school = Object.FindAnyObjectByType<FishSchool>();
            FishSpawner spawner = null;
            if (school != null)
            {
                spawner = school.gameObject.AddComponent<FishSpawner>();
                spawner.Configure(school, AssetDatabase.LoadAssetAtPath<Mesh>(SetupFishMotorTest.MeshPath),
                    AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath));
            }
            var game = root.AddComponent<AquariumGame>();
            game.Configure(AssetDatabase.LoadAssetAtPath<ShopCatalog>(BuildShopCatalog.CatalogPath),
                AssetDatabase.LoadAssetAtPath<EconomySettings>(BuildShopCatalog.EconomyPath), spawner);

            // 造景庫存（AQ-109）：調色盤只列出擁有的造景材料與水草。
            var aquascape = Object.FindAnyObjectByType<Aquarium.Aquascape.AquascapeMode>();
            var operations = Object.FindAnyObjectByType<Aquarium.Aquascape.AquascapeOperations>();
            if (aquascape != null && operations != null) root.AddComponent<AquascapeStock>().Configure(game, aquascape, operations);

            // 水質（AQ-110）：時間與光照跟著日夜週期；設備（過濾、打氣、燈具）的初始值對應場景中已有的器材。
            var quality = new GameObject("WaterQuality");
            quality.transform.SetParent(root.transform, false);
            var dayCycle = Object.FindAnyObjectByType<Aquarium.Lighting.AquariumDayCycle>();
            var waterQuality = quality.AddComponent<Aquarium.Simulation.WaterQuality>();
            game.SetQuality(waterQuality);
            waterQuality.Configure(SaveWaterQualityProfile(), dayCycle,
                AssetDatabase.LoadAssetAtPath<Aquarium.Lighting.DayCycleProfile>(BuildShowcaseScene.DayCyclePath),
                school, Object.FindAnyObjectByType<Aquarium.Plants.PlantField>(), operations != null ? operations.HardscapeRoot : null);

            // 水色（AQ-111）：乾淨時的吸收與濃度取自場景的 UnderwaterVolume，水質乾淨時畫面與原本相同。
            var cleanAbsorption = new Vector3(0.75f, 0.36f, 0.55f);
            var cleanDensity = 1f;
            foreach (var volume in Object.FindObjectsByType<UnityEngine.Rendering.Volume>())
                if (volume.sharedProfile != null && volume.sharedProfile.TryGet<Aquarium.Water.UnderwaterVolume>(out var clean) &&
                    clean.absorption.overrideState)
                {
                    cleanAbsorption = clean.absorption.value;
                    cleanDensity = clean.density.overrideState ? clean.density.value : 1f;
                }
            // 水草生長（AQ-131）：遊戲中新種下的水草從小株開始，依燈具光照與養分長大；示範水草維持成株。
            var plantField = Object.FindAnyObjectByType<Aquarium.Plants.PlantField>();
            if (plantField != null)
            {
                plantField.NewPlantImmaturity = 0.65f;
                quality.AddComponent<Aquarium.Simulation.PlantGrowth>().Configure(plantField, waterQuality);
            }

            // 水族箱評分（AQ-129）：每秒依目前狀態重算，維護面板顯示。
            quality.AddComponent<Aquarium.Simulation.AquariumRatingMonitor>().Configure(SaveRatingProfile(), waterQuality);
            quality.AddComponent<UnityEngine.Rendering.Volume>();
            quality.AddComponent<Aquarium.Simulation.WaterAppearance>().Configure(waterQuality, dayCycle,
                Object.FindAnyObjectByType<Aquarium.Water.SuspendedParticles>(), cleanAbsorption, cleanDensity);

            // 設備（AQ-114）：過濾器、燈具、打氣石依庫存中已安裝的設備出現；新遊戲只附贈標準水族燈。
            Aquarium.Water.WaterFlowSource filterOutlet = null, airStone = null;
            foreach (var source in Object.FindObjectsByType<Aquarium.Water.WaterFlowSource>())
            {
                if (source.Kind == Aquarium.Water.WaterFlowSourceKind.FilterOutlet) filterOutlet = source;
                else airStone = source;
            }
            var equipment = root.AddComponent<EquipmentController>();
            equipment.Configure(game, waterQuality, dayCycle, filterOutlet, airStone);

            // 商店 UI：與造景 UI 共用 PanelSettings（同一個面板），排序在上面。
            var shop = new GameObject("ShopUI");
            shop.transform.SetParent(root.transform, false);
            var document = shop.AddComponent<UIDocument>();
            document.panelSettings = BuildAquascapeAssets.SavePanelSettings();
            document.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(VisualTreePath);
            document.sortingOrder = 10;
            shop.AddComponent<ShopUI>().Configure(game,
                AssetDatabase.LoadAssetAtPath<InputActionAsset>(BuildAquascapeAssets.InputActionsPath), document);

            // 耗材與維護（AQ-115）：飼料薄片與懸浮微粒共用材質；維護面板與商店共用同一份 UIDocument。
            var flakesObject = new GameObject("FoodFlakes");
            flakesObject.transform.SetParent(root.transform, false);
            flakesObject.SetActive(false);
            var flakes = flakesObject.AddComponent<Aquarium.Water.FoodFlakes>();
            flakes.Configure(AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Materials/Atmosphere_Particles.mat"),
                Object.FindAnyObjectByType<Aquarium.Tank.SubstrateHeightfield>());
            flakesObject.SetActive(true);
            // 進食（AQ-121）：魚群讀這份飼料，追到就吃掉。
            if (school != null) school.Food = flakes;
            var maintenance = root.AddComponent<MaintenanceActions>();
            maintenance.Configure(game, waterQuality, flakes);
            shop.AddComponent<MaintenanceUI>().Configure(game, maintenance,
                AssetDatabase.LoadAssetAtPath<InputActionAsset>(BuildAquascapeAssets.InputActionsPath), document);

            // 畫質與幀率設定（AQ-123）：燈具陰影與光柱依畫質調整；設定面板與商店共用同一份 UIDocument。
            var lamps = new System.Collections.Generic.List<Light>();
            foreach (var light in Object.FindObjectsByType<Light>())
                if (light.type == LightType.Spot && light.shadows != LightShadows.None) lamps.Add(light);
            lamps.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            var shafts = Object.FindAnyObjectByType<Aquarium.Water.LightShafts>();
            var graphicsObject = new GameObject("GraphicsSettings");
            graphicsObject.transform.SetParent(root.transform, false);
            var graphics = graphicsObject.AddComponent<Aquarium.Settings.PlayerGraphicsSettings>();
            graphics.Configure(lamps.ToArray(), shafts != null ? shafts.gameObject : null);
            // 聲景與音量（AQ-135）：設備聲跟著已安裝的設備淡入淡出，維護與按鈕有音效；音量設定存在 PlayerPrefs。
            var audioProfile = AssetDatabase.LoadAssetAtPath<Aquarium.Audio.AquariumAudioProfile>(BuildAudio.ProfilePath);
            if (audioProfile == null)
            {
                BuildAudio.Run();
                audioProfile = AssetDatabase.LoadAssetAtPath<Aquarium.Audio.AquariumAudioProfile>(BuildAudio.ProfilePath);
            }
            var audioSettings = graphicsObject.AddComponent<Aquarium.Settings.PlayerAudioSettings>();
            audioSettings.Configure(audioProfile.mixer);
            var soundscape = new GameObject("Soundscape");
            soundscape.transform.SetParent(root.transform, false);
            soundscape.AddComponent<Aquarium.Audio.AquariumSoundscape>().Configure(audioProfile, equipment, waterQuality,
                filterOutlet != null ? filterOutlet.transform : null, airStone != null ? airStone.transform : null, document);
            shop.AddComponent<Aquarium.Settings.GraphicsSettingsUI>().Configure(graphics, shop.GetComponent<MaintenanceUI>(),
                AssetDatabase.LoadAssetAtPath<InputActionAsset>(BuildAquascapeAssets.InputActionsPath), document, audioSettings);

            // 魚隻選取與個體資訊卡（AQ-127）：點魚選取（不敲玻璃），資訊卡可跟拍與切換同種魚。
            if (school != null)
            {
                var selection = school.gameObject.AddComponent<FishSelection>();
                selection.Configure(school);
                shop.AddComponent<FishInfoUI>().Configure(selection, game,
                    Object.FindAnyObjectByType<Aquarium.Viewing.AquariumCameraRig>(),
                    Object.FindAnyObjectByType<Aquarium.Viewing.FishShotController>(), document,
                    AssetDatabase.LoadAssetAtPath<InputActionAsset>(BuildAquascapeAssets.InputActionsPath));
            }

            // 攝影模式（AQ-132）：K 進入，暫停時間、隱藏 UI，調整視角、景深、曝光、時刻後拍照到 persistentDataPath/Photos。
            root.AddComponent<Aquarium.Viewing.PhotoMode>().Configure(
                Object.FindAnyObjectByType<Aquarium.Viewing.AquariumCameraRig>(), dayCycle,
                AssetDatabase.LoadAssetAtPath<InputActionAsset>(BuildAquascapeAssets.InputActionsPath), document.panelSettings);

            // 委託（AQ-128）：依評分、缸中數量與維護動作追蹤進度，完成後在左側面板領取獎勵。
            if (AssetDatabase.LoadAssetAtPath<CommissionCatalog>(BuildCommissions.CatalogPath) == null) BuildCommissions.Run();
            var board = root.AddComponent<CommissionBoard>();
            board.Configure(AssetDatabase.LoadAssetAtPath<CommissionCatalog>(BuildCommissions.CatalogPath), game, waterQuality,
                quality.GetComponent<Aquarium.Simulation.AquariumRatingMonitor>(), Object.FindAnyObjectByType<Aquarium.Plants.PlantField>());
            var commissionUI = shop.AddComponent<CommissionUI>();
            commissionUI.Configure(board, AssetDatabase.LoadAssetAtPath<InputActionAsset>(BuildAquascapeAssets.InputActionsPath), document);

            // 相簿與攝影挑戰（AQ-130）：攝影模式拍下的相片登記索引、檢查挑戰並發放一次性獎勵。
            var album = root.AddComponent<PhotoAlbum>();
            album.Configure(root.GetComponent<Aquarium.Viewing.PhotoMode>(), game, waterQuality,
                quality.GetComponent<Aquarium.Simulation.AquariumRatingMonitor>(), school,
                Object.FindAnyObjectByType<Aquarium.Viewing.FishShotController>());
            shop.AddComponent<PhotoAlbumUI>().Configure(album, commissionUI,
                AssetDatabase.LoadAssetAtPath<InputActionAsset>(BuildAquascapeAssets.InputActionsPath), document);

            // 生物圖鑑（AQ-136）：缸中出現、安裝或拍到時發現，統計飼養天數與拍攝次數。
            var encyclopedia = root.AddComponent<Encyclopedia>();
            encyclopedia.Configure(game, waterQuality, school, plantField, album);
            shop.AddComponent<EncyclopediaUI>().Configure(encyclopedia, shop.GetComponent<ShopUI>(),
                AssetDatabase.LoadAssetAtPath<InputActionAsset>(BuildAquascapeAssets.InputActionsPath), document);

            // 遊戲存讀檔（AQ-116）：造景一起存在遊戲存檔裡，關閉 Game 場景的造景存檔（layout.json 留給 Aquascape／Showcase）。
            var aquascapeSave = Object.FindAnyObjectByType<Aquarium.Aquascape.AquascapeSave>();
            if (aquascapeSave != null) aquascapeSave.enabled = false;
            var gameSave = root.AddComponent<GameSave>();
            gameSave.Configure(game, waterQuality, dayCycle, aquascape, operations,
                Object.FindAnyObjectByType<Aquarium.Aquascape.AquascapeHistory>());
            gameSave.SetCommissions(board);
            gameSave.SetAlbum(album);
            gameSave.SetEncyclopedia(encyclopedia);
            // 底床（AQ-159）：每座魚缸的底床素材與坡度一起存讀，照片重建的匯入以辨識目錄找底床素材。
            // 缸體尺寸（AQ-160）：每座魚缸的尺寸與水位一起存讀，承載量依容積縮放。
            var dimensions = Object.FindAnyObjectByType<Aquarium.Tank.TankDimensions>();
            gameSave.SetDimensions(dimensions);
            waterQuality.SetDimensions(dimensions);
            gameSave.SetSubstrate(Object.FindAnyObjectByType<Aquarium.Tank.SubstrateHeightfield>(),
                AssetDatabase.LoadAssetAtPath<Aquarium.Recognition.RecognitionCatalog>(Recognition.BuildRecognitionCatalog.CatalogPath));
            // Esc 暫停選單（AQ-142）：繼續、設定、存檔、離開遊戲；先關閉開著的面板。
            shop.AddComponent<PauseMenuUI>().Configure(gameSave, dayCycle,
                AssetDatabase.LoadAssetAtPath<InputActionAsset>(BuildAquascapeAssets.InputActionsPath), document);
            // 存檔槽（AQ-138）：G 開啟，載入、新增、重新命名、刪除。
            shop.AddComponent<SaveSlotUI>().Configure(gameSave, shop.GetComponent<ShopUI>(), shop.GetComponent<EncyclopediaUI>(),
                AssetDatabase.LoadAssetAtPath<InputActionAsset>(BuildAquascapeAssets.InputActionsPath), document);

            // 照片重建（AQ-164～170）：左上角「照片重建」，服務設定預設為 mock（不連網，回傳範例草稿）。
            shop.AddComponent<Aquarium.Reconstruction.UI.PhotoReconstructionUI>().Configure(gameSave, document.panelSettings, SaveReconstructionService(),
                AssetDatabase.LoadAssetAtPath<InputActionAsset>(BuildAquascapeAssets.InputActionsPath));
            // Fish Studio：左上角「新增魚種」，自訂魚在存檔載入前註冊到商店。
            AddFishStudio.Install(shop, document, game);
            // 缸櫃正面的定時燈具開關。
            AddLightSwitch.Install(shop.scene, dayCycle, Object.FindAnyObjectByType<Aquarium.Tank.TankDimensions>(), document.panelSettings);
            // 倒飼料的飼料罐：維護面板的「餵食」改為倒飼料動作，魚群會游過來吃。
            AddFoodPourer.Install(shop.scene, flakes, school, maintenance, Object.FindAnyObjectByType<Aquarium.Tank.TankDimensions>());

            Debug.Log("[AQ-110] 水質模型已加入（" + WaterQualityProfilePath + "）。");
            Debug.Log("[AQ-108] Build Game Scene：遊戲狀態與商店 UI 已建立；Play 後按 B 開啟商店。");
            return root;
        }

        internal const string ReconstructionServicePath = "Assets/_Project/Data/Reconstruction/ReconstructionService.asset";

        /// <summary>照片重建的服務設定：只在不存在時建立（網址與 mock 開關之後在 Inspector 調整，重建場景不覆蓋）。</summary>
        private static Aquarium.Reconstruction.ReconstructionServiceSettings SaveReconstructionService()
        {
            var settings = AssetDatabase.LoadAssetAtPath<Aquarium.Reconstruction.ReconstructionServiceSettings>(ReconstructionServicePath);
            if (settings != null) return settings;
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ReconstructionServicePath));
            settings = ScriptableObject.CreateInstance<Aquarium.Reconstruction.ReconstructionServiceSettings>();
            var serialized = new SerializedObject(settings);
            serialized.FindProperty("mockDraft").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/_Project/Data/SceneDescriptions/Examples/draft-example.json");
            serialized.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(settings, ReconstructionServicePath);
            return settings;
        }

        /// <summary>水質參數（AQ-110）：每次重設成程式中的預設值，重跑結果一致；自己調的數值請另存資產。</summary>
        internal static Aquarium.Simulation.WaterQualityProfile SaveWaterQualityProfile() =>
            SaveDefaults<Aquarium.Simulation.WaterQualityProfile>(WaterQualityProfilePath);

        /// <summary>評分參數（AQ-129）：每次重設成程式中的預設值；自己調的數值請另存資產。</summary>
        internal static Aquarium.Simulation.AquariumRatingProfile SaveRatingProfile() =>
            SaveDefaults<Aquarium.Simulation.AquariumRatingProfile>(RatingProfilePath);

        /// <summary>建立或覆寫參數資產為程式中的預設值，保留 GUID；重跑結果一致。</summary>
        private static T SaveDefaults<T>(string path) where T : ScriptableObject
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            var profile = AssetDatabase.LoadAssetAtPath<T>(path);
            var defaults = ScriptableObject.CreateInstance<T>();
            if (profile == null)
            {
                AssetDatabase.Refresh();
                AssetDatabase.CreateAsset(defaults, path);
                return defaults;
            }
            var name = profile.name;
            EditorUtility.CopySerialized(defaults, profile);
            profile.name = name;
            Object.DestroyImmediate(defaults);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }
    }
}

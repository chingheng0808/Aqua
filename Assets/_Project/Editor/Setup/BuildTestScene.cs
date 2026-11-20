using System.IO;
using Aquarium.Tank;
using Aquarium.Water;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 產生可重複重建的測試場景，作為後續所有視覺工作的基準。
    ///
    /// 尺寸一律以公尺為單位（1 unit = 1 公尺）。魚缸為 90×45×45 公分。
    /// 房間與缸架材質為 placeholder；水體、玻璃為階段 3，底砂（水草泥）為階段 5（AQ-55）。
    /// </summary>
    public static class BuildTestScene
    {
        private const string ScenePath = "Assets/_Project/Scenes/AquariumTest.unity";
        private const string MaterialFolder = "Assets/_Project/Art/Materials";
        private const string UrpLitShader = "Universal Render Pipeline/Lit";
        private const string UnderwaterLitShader = "Aquarium/UnderwaterLit";
        private const string SubstrateShader = "Aquarium/Substrate";
        private const string WaterSurfaceShader = "Aquarium/WaterSurface";
        private const string TankGlassShader = "Aquarium/TankGlass";
        private const string VolumeProfilePath = "Assets/_Project/Data/Rendering/Aquarium_VolumeProfile.asset";

        // --- 魚缸尺寸（公尺）---
        private const float TankWidth = 0.9f;
        private const float TankHeight = 0.45f;
        private const float TankDepth = 0.45f;
        private const float GlassThickness = 0.008f;

        /// <summary>缸架高度，讓攝影機能以自然視線平視缸體。</summary>
        private const float StandHeight = 0.7f;

        /// <summary>水位低於缸緣的距離。水體範圍由 WaterBody 提供給水中吸收 pass。</summary>
        private const float WaterSurfaceGap = 0.03f;

        /// <summary>燈具離缸緣的高度。</summary>
        private const float FixtureGap = 0.22f;

        /// <summary>攝影機距離前玻璃的距離。</summary>
        private const float CameraDistance = 1.25f;

        [MenuItem("Aquarium/Setup/Build Test Scene")]
        public static void Run() => Run(3, null);

        [MenuItem("Aquarium/Setup/Set Underwater Reflection View")]
        public static void SetUnderwaterReflectionView()
        {
            var camera = Camera.main;
            if (camera == null)
            {
                Debug.LogError("[Aquarium] 請先建立測試場景，才能切換水下反射視角。");
                return;
            }

            Undo.RecordObject(camera.transform, "Set Underwater Reflection View");
            Undo.RecordObject(camera, "Set Underwater Reflection View");
            camera.transform.position = new Vector3(0f, 0.84f, -0.62f);
            camera.transform.LookAt(new Vector3(0f, 1.08f, 0.1f));
            camera.fieldOfView = 45f;
            if (!EditorApplication.isPlaying) EditorSceneManager.MarkSceneDirty(camera.gameObject.scene);
            Debug.Log("[Aquarium] 已切換至水下反射驗收視角；可進入 Play 後擷取截圖。");
        }

        /// <param name="fishCount">魚數。</param>
        /// <param name="species">指定物種；留空則循環套用 FishProfile_Test_01～03。</param>
        /// <param name="scenePath">輸出路徑；留空為 AquariumTest.unity。</param>
        /// <param name="afterBuild">存檔前再加入的內容（例如階段 4 氛圍）。</param>
        internal static void Run(int fishCount, Aquarium.Fish.FishProfile species, bool includeObstacle = false,
            SwimObstacleShape shape = SwimObstacleShape.Sphere, string scenePath = null,
            System.Action<UnityEngine.SceneManagement.Scene> afterBuild = null)
        {
            scenePath ??= ScenePath;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再重建測試場景。");
                return;
            }

            // NewScene(Single) 會卸載沒被引用的資產，只被區域變數持有的物種會變成 fake null（AQ-51）；
            // 先記下資產路徑，開新場景後再重新載入。
            var speciesPath = species != null ? AssetDatabase.GetAssetPath(species) : null;
            if (species != null && string.IsNullOrEmpty(speciesPath))
            {
                Debug.LogError($"[Aquarium] Build Test Scene：物種 {species.name} 不是專案內的資產，無法重建場景。");
                return;
            }

            // 重建會覆蓋現有場景，先讓使用者決定要不要保存目前的修改。
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                Debug.Log("[Aquarium] Build Test Scene：使用者取消，未重建。");
                return;
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            if (speciesPath != null)
            {
                species = AssetDatabase.LoadAssetAtPath<Aquarium.Fish.FishProfile>(speciesPath);
                if (species == null)
                {
                    Debug.LogError($"[Aquarium] Build Test Scene：無法重新載入物種 {speciesPath}，未重建。");
                    return;
                }
            }

            var materials = CreateMaterials();

            BuildRoom(materials);
            var swimBounds = BuildTank(materials);
            BuildTestFish.Run(swimBounds, fishCount, species, includeObstacle, shape);
            BuildLighting(materials);
            BuildCamera();
            BindTankDimensions();
            BuildVolume();
            ConfigureEnvironment();
            var school = UnityEngine.Object.FindAnyObjectByType<Aquarium.Fish.FishSchool>();
            var inputActions = AssetDatabase.LoadAssetAtPath<UnityEngine.InputSystem.InputActionAsset>(BuildAquascapeAssets.InputActionsPath);
            school.gameObject.AddComponent<TankTapInput>().Configure(Camera.main, school, inputActions);

            afterBuild?.Invoke(scene);

            // 新物件的 fileID 每次都不同；內容相同時保留舊檔，避免無意義的 git diff（AQ-43）。
            AssetDatabase.SaveAssets();
            SceneFileStability.SaveKeepingEquivalent(scene, scenePath);

            Debug.Log(
                $"[Aquarium] Build Test Scene：完成\n" +
                $"場景：{scenePath}\n" +
                $"魚缸：{TankWidth * 100f:0}×{TankHeight * 100f:0}×{TankDepth * 100f:0} 公分，" +
                $"缸底離地 {StandHeight * 100f:0} 公分，水位 {WaterSurfaceGap * 100f:0} 公分低於缸緣\n" +
                $"魚：{fishCount} 條，物種 {(species != null ? species.name : "FishProfile_Test_01～03")}");
        }

        // ------------------------------------------------------------------
        // 建置
        // ------------------------------------------------------------------

        private static void BuildRoom(Materials materials)
        {
            var room = new GameObject("Room");

            CreateBox("Floor", room.transform,
                position: new Vector3(0f, -0.025f, 0f),
                size: new Vector3(6f, 0.05f, 6f),
                material: materials.Floor);

            CreateBox("BackWall", room.transform,
                position: new Vector3(0f, 1.3f, 1.6f),
                size: new Vector3(6f, 2.6f, 0.05f),
                material: materials.Wall);

            CreateBox("SideWall", room.transform,
                position: new Vector3(-2.2f, 1.3f, 0f),
                size: new Vector3(0.05f, 2.6f, 6f),
                material: materials.Wall);

            CreateBox("Stand", room.transform,
                position: new Vector3(0f, StandHeight * 0.5f, 0f),
                size: new Vector3(TankWidth + 0.06f, StandHeight, TankDepth + 0.04f),
                material: materials.Stand);
        }

        private static SwimBounds BuildTank(Materials materials)
        {
            var tank = new GameObject("Tank");
            tank.transform.position = new Vector3(0f, StandHeight, 0f);

            var glass = new GameObject("Glass");
            glass.transform.SetParent(tank.transform, false);

            var halfWidth = TankWidth * 0.5f;
            var halfDepth = TankDepth * 0.5f;
            var glassCenterOffset = halfDepth - GlassThickness * 0.5f;
            var sideCenterOffset = halfWidth - GlassThickness * 0.5f;

            var seams = new GameObject("SiliconeSeams").transform;
            seams.SetParent(tank.transform, false);
            foreach (var x in new[] { -1f, 1f })
                foreach (var z in new[] { -1f, 1f })
                {
                    var seam = CreateBox($"Seam_{x}_{z}", seams,
                        new Vector3(x * (halfWidth - GlassThickness), StandHeight + TankHeight * 0.5f, z * (halfDepth - GlassThickness)),
                        new Vector3(0.003f, TankHeight - GlassThickness, 0.003f), materials.Silicone);
                    Object.DestroyImmediate(seam.GetComponent<Collider>());
                    seam.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                }

            // 底面
            CreateBox("Bottom", glass.transform,
                position: new Vector3(0f, StandHeight + GlassThickness * 0.5f, 0f),
                size: new Vector3(TankWidth, GlassThickness, TankDepth),
                material: materials.Glass);

            // 前後兩片（前面朝向攝影機，也就是 -Z）
            CreateBox("Front", glass.transform,
                position: new Vector3(0f, StandHeight + TankHeight * 0.5f, -glassCenterOffset),
                size: new Vector3(TankWidth, TankHeight, GlassThickness),
                material: materials.Glass);

            CreateBox("Back", glass.transform,
                position: new Vector3(0f, StandHeight + TankHeight * 0.5f, glassCenterOffset),
                size: new Vector3(TankWidth, TankHeight, GlassThickness),
                material: materials.Glass);

            // 左右兩片
            CreateBox("Left", glass.transform,
                position: new Vector3(-sideCenterOffset, StandHeight + TankHeight * 0.5f, 0f),
                size: new Vector3(GlassThickness, TankHeight, TankDepth),
                material: materials.Glass);

            CreateBox("Right", glass.transform,
                position: new Vector3(sideCenterOffset, StandHeight + TankHeight * 0.5f, 0f),
                size: new Vector3(GlassThickness, TankHeight, TankDepth),
                material: materials.Glass);

            // 缸內可用空間
            var innerWidth = TankWidth - GlassThickness * 2f;
            var innerDepth = TankDepth - GlassThickness * 2f;
            var innerFloor = StandHeight + GlassThickness;

            // 底砂：前低後高的高度場（AQ-53）。坡度與起伏參數在 SubstrateHeightfield 的 Inspector 調整。
            var substrate = new GameObject("Substrate", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
            substrate.transform.SetParent(tank.transform, false);
            substrate.transform.position = new Vector3(0f, innerFloor, 0f);
            substrate.GetComponent<MeshRenderer>().sharedMaterial = materials.Substrate;
            var heightfield = substrate.AddComponent<SubstrateHeightfield>();
            heightfield.Configure(new Vector2(innerWidth, innerDepth));
            var substrateHeight = heightfield.MinHeight;

            // 水體：從底砂最低點到水位線；坡地較高處的底砂位於水體內，由深度遮擋。
            var waterBottom = innerFloor + substrateHeight;
            var waterTop = StandHeight + TankHeight - WaterSurfaceGap;
            var waterHeight = waterTop - waterBottom;

            // 水體只描述範圍、本身不渲染：水色由全螢幕的水中吸收 pass 依視線在水中的長度計算（AQ-27）。
            var water = new GameObject("WaterVolume");
            water.transform.SetParent(tank.transform, false);
            water.transform.position = new Vector3(0f, waterBottom + waterHeight * 0.5f, 0f);
            water.AddComponent<WaterBody>().Configure(Vector3.zero, new Vector3(innerWidth, waterHeight, innerDepth));

            // Plane 原始尺寸是 10×10 公尺，縮到水體內緣；雙面 shader 也能從水下看。
            var surface = GameObject.CreatePrimitive(PrimitiveType.Plane);
            surface.name = "WaterSurface";
            surface.transform.SetParent(tank.transform, false);
            surface.transform.position = new Vector3(0f, waterTop, 0f);
            surface.transform.localScale = new Vector3(innerWidth / 10f, 1f, innerDepth / 10f);
            surface.GetComponent<MeshRenderer>().sharedMaterial = materials.WaterSurface;
            surface.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            UnityEngine.Object.DestroyImmediate(surface.GetComponent<Collider>());

            var bounds = tank.AddComponent<SwimBounds>();
            // 魚的底部邊界暫時放在底砂最低點；跟隨高度場在 AQ-54 處理。
            bounds.Configure(new Vector3(TankWidth, TankHeight, TankDepth), GlassThickness, substrateHeight, WaterSurfaceGap);
            return bounds;
        }

        /// <summary>
        /// 缸體尺寸（AQ-160）：在 Tank 上加 TankDimensions 並接上依尺寸擺放的物件；不改變任何物件，
        /// 執行期換尺寸時以與這裡相同的公式重新擺放。
        /// </summary>
        private static void BindTankDimensions()
        {
            var tank = GameObject.Find("Tank");
            var glass = tank.transform.Find("Glass");
            var seams = tank.transform.Find("SiliconeSeams");
            var seamBoxes = new Transform[seams.childCount];
            for (var i = 0; i < seamBoxes.Length; i++) seamBoxes[i] = seams.GetChild(i);
            var lighting = GameObject.Find("Lighting").transform;
            var dimensions = tank.AddComponent<TankDimensions>();
            dimensions.Bind(new Vector3(TankWidth, TankHeight, TankDepth), GlassThickness, WaterSurfaceGap, FixtureGap,
                GameObject.Find("Room").transform.Find("Stand"),
                glass.Find("Bottom"), glass.Find("Front"), glass.Find("Back"), glass.Find("Left"), glass.Find("Right"), seamBoxes,
                tank.GetComponentInChildren<SubstrateHeightfield>(), tank.GetComponentInChildren<Aquarium.Water.WaterBody>(),
                tank.transform.Find("WaterSurface"), tank.GetComponent<SwimBounds>(),
                lighting.Find("Fixture"), new[] { lighting.Find("KeyLight_L"), lighting.Find("KeyLight_R") });
            dimensions.AddFramed(Camera.main != null ? Camera.main.transform : null);
        }

        private static void BuildLighting(Materials materials)
        {
            var lighting = new GameObject("Lighting");

            var tankTop = StandHeight + TankHeight;
            var fixtureY = tankTop + FixtureGap;

            // 燈具外殼：看起來像水族燈的細長方體，本身不發光只是 emissive 材質。
            CreateBox("Fixture", lighting.transform,
                position: new Vector3(0f, fixtureY, 0f),
                size: new Vector3(TankWidth - 0.1f, 0.04f, 0.09f),
                material: materials.FixtureEmissive);

            // URP 的 Rectangle Area Light 只支援 Baked，無法即時照亮會游動的魚。
            // 因此用兩盞往下照的 Spot Light 模擬矩形光源，沿缸寬方向配置讓光照均勻。
            CreateSpotLight("KeyLight_L", lighting.transform,
                new Vector3(-TankWidth * 0.25f, fixtureY - 0.03f, 0f));

            CreateSpotLight("KeyLight_R", lighting.transform,
                new Vector3(TankWidth * 0.25f, fixtureY - 0.03f, 0f));

            // 只在 Play 啟動時擷取一次六面 cubemap，不為每幀反射增加攝影機成本。
            var reflectionGo = new GameObject("Tank Reflection Probe");
            reflectionGo.transform.SetParent(lighting.transform, false);
            reflectionGo.transform.position = new Vector3(0f, StandHeight + TankHeight * 0.5f, 0f);
            var probe = reflectionGo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            probe.resolution = 128;
            probe.boxProjection = true;
            probe.size = new Vector3(2.5f, 2f, 2.5f);
        }

        private static void BuildCamera()
        {
            var go = new GameObject("Main Camera");
            go.tag = "MainCamera";

            // 缸體中心高度，正前方 1.25 公尺處平視。
            // 0.8 公尺會讓 90 公分寬的缸佔滿約 87% 畫面寬度，看不到缸體輪廓與周圍房間。
            var tankCenterY = StandHeight + TankHeight * 0.5f;
            var frontGlassZ = -TankDepth * 0.5f;
            go.transform.position = new Vector3(0f, tankCenterY, frontGlassZ - CameraDistance);
            go.transform.rotation = Quaternion.identity;

            var camera = go.AddComponent<Camera>();
            camera.fieldOfView = 40f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 50f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.02f, 0.02f, 0.03f);
        }

        /// <summary>
        /// 全域 Volume，承載水中光學參數。profile 是獨立資產：只在不存在時建立並寫入預設值，
        /// 重建場景不會覆蓋在 Inspector 調好的數值。
        /// </summary>
        private static void BuildVolume()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            if (profile == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(VolumeProfilePath));
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, VolumeProfilePath);
            }

            if (!profile.Has<UnderwaterVolume>())
            {
                var underwater = profile.Add<UnderwaterVolume>(overrides: true);
                underwater.enable.value = true;
                underwater.name = nameof(UnderwaterVolume);
                AssetDatabase.AddObjectToAsset(underwater, profile);
                EditorUtility.SetDirty(profile);
            }

            var go = new GameObject("Global Volume");
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;
        }

        /// <summary>壓低環境光，讓缸內成為畫面中最亮的地方。</summary>
        private static void ConfigureEnvironment()
        {
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.04f, 0.045f, 0.055f);
            // URP 間接光讀取 SH 探針，須與環境色同步並轉為線性空間。
            var probe = new SphericalHarmonicsL2();
            probe.AddAmbientLight(RenderSettings.ambientLight.linear);
            RenderSettings.ambientProbe = probe;
            RenderSettings.fog = false;
        }

        // ------------------------------------------------------------------
        // 輔助
        // ------------------------------------------------------------------

        private static GameObject CreateBox(string name, Transform parent, Vector3 position, Vector3 size, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            if (parent != null && parent.name == "Glass")
            {
                go.AddComponent<TankGlass>();
                go.GetComponent<Collider>().isTrigger = true;
            }
            return go;
        }

        private static void CreateSpotLight(string name, Transform parent, Vector3 position)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f); // 垂直往下照

            var light = go.AddComponent<Light>();
            light.type = LightType.Spot;
            light.color = new Color(0.95f, 0.98f, 1f); // 水族燈偏冷白
            // 單位是 Candela。URP Lit 的透明材質會保留全強度高光（preserve specular），
            // 過亮會讓堆疊的玻璃與水面高光累加爆白，因此強度要壓得比直覺低。
            light.intensity = 3f;
            light.range = 2.5f;
            light.spotAngle = 110f;
            light.innerSpotAngle = 45f;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.8f;
        }

        // ------------------------------------------------------------------
        // 材質
        // ------------------------------------------------------------------

        private sealed class Materials
        {
            public Material Floor;
            public Material Wall;
            public Material Stand;
            public Material Glass;
            public Material Silicone;
            public Material Substrate;
            public Material WaterSurface;
            public Material FixtureEmissive;
        }

        private static Materials CreateMaterials()
        {
            if (!AssetDatabase.IsValidFolder(MaterialFolder))
            {
                Directory.CreateDirectory(MaterialFolder);
                AssetDatabase.Refresh();
            }

            return new Materials
            {
                Floor = SaveMaterial("TestScene_Floor", new Color(0.18f, 0.17f, 0.16f), smoothness: 0.25f),
                // 真玻璃會透出背後的房間；補極弱自發光，避免無燈照的牆面變成黑洞。
                // _EmissionColor 是 HDR 屬性，寫進材質的值不做 sRGB→線性轉換，這裡直接給線性值（AQ-101）。
                // 原本寫 (0.11, 0.13, 0.14) 會以線性值渲染，比 Showcase 白天（日夜週期曾以 SetColor 轉換後寫入）亮約 7 倍。
                Wall = SaveMaterial("TestScene_Wall", new Color(0.26f, 0.26f, 0.27f), smoothness: 0.1f,
                    emission: new Color(0.11f, 0.13f, 0.14f).linear),
                Stand = SaveMaterial("TestScene_Stand", new Color(0.12f, 0.1f, 0.09f), smoothness: 0.35f),
                // 底砂在水中，用帶焦散的水下 shader（AQ-28）。
                // 水草泥（AQ-55）：顆粒大小、色差等參數保留在材質上，重建只重設底色與光滑度。
                // 光滑度要低：鏡頭以低掠射角看底砂，菲涅耳高光會把深色顆粒洗成淺灰。
                Substrate = SaveMaterial("TestScene_Substrate", new Color(0.1f, 0.075f, 0.055f), smoothness: 0.08f,
                    shaderName: SubstrateShader),
                WaterSurface = SaveWaterSurfaceMaterial(),
                Glass = SaveTankGlassMaterial(),
                Silicone = SaveMaterial("TestScene_Silicone", new Color(0.22f, 0.25f, 0.24f, 0.45f),
                    smoothness: 0.6f, shaderName: "Aquarium/TankSilicone"),
                FixtureEmissive = SaveMaterial("TestScene_Fixture", new Color(0.9f, 0.95f, 1f), smoothness: 0.5f,
                    emission: new Color(0.9f, 0.96f, 1f) * 1.5f),
            };
        }

        private static Material SaveWaterSurfaceMaterial()
        {
            var path = $"{MaterialFolder}/TestScene_WaterSurface.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = Shader.Find(WaterSurfaceShader);
            if (shader == null) throw new System.InvalidOperationException($"找不到 shader：{WaterSurfaceShader}");

            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            else if (material.shader != shader)
            {
                material.shader = shader;
                EditorUtility.SetDirty(material);
            }

            // 清晰優先的專案預設；其餘水面參數維持作者值。
            ClearViewDefaults.ConfigureMaterial(material);
            return material;
        }

        private static Material SaveTankGlassMaterial()
        {
            var path = $"{MaterialFolder}/TestScene_Glass.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = Shader.Find(TankGlassShader);
            if (shader == null) throw new System.InvalidOperationException($"找不到 shader：{TankGlassShader}");

            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            else if (material.shader != shader)
            {
                material.shader = shader;
                EditorUtility.SetDirty(material);
            }

            ClearViewDefaults.ConfigureMaterial(material);
            return material;
        }

        private static Material SaveMaterial(
            string name,
            Color color,
            float smoothness,
            bool transparent = false,
            Color? emission = null,
            string shaderName = UrpLitShader)
        {
            var path = $"{MaterialFolder}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = Shader.Find(shaderName);

            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            else if (material.shader != shader)
            {
                material.shader = shader;
            }

            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_Metallic", 0f);

            if (transparent)
            {
                // 只設定意圖（透明 + 一般 alpha 混合）。
                // 實際的 _SrcBlend / _DstBlend / _ZWrite / 關鍵字 / renderQueue 由 URP 的
                // MaterialPostprocessor 在 import 時依這兩個值重算，手動寫入會被覆蓋且沒有必要。
                material.SetFloat("_Surface", 1f); // SurfaceType.Transparent
                material.SetFloat("_Blend", 0f);   // BlendMode.Alpha
            }

            if (emission.HasValue)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", emission.Value);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }

            EditorUtility.SetDirty(material);
            return material;
        }
    }
}

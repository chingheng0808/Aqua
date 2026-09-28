using System.Collections.Generic;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 階段 5 的驗收場景（AQ-60）：以 Build Atmosphere Scene 的流程（流場、氣泡、微粒、光柱）為基礎，
    /// 加入固定種子擺放的示範水草。後景苦草、中景紅蝴蝶群、前景牛毛氈草皮。
    /// 內容與既有檔案只差 fileID 時保留原檔。石頭與沉木（AQ-64）先擺，水草再避開它們。
    /// </summary>
    public static class BuildAquascapeScene
    {
        internal const string ScenePath = "Assets/_Project/Scenes/AquariumAquascape.unity";
        private const string RootName = "Aquascape";
        internal const string FishPushShaderPath = "Assets/_Project/Shaders/FishPush.compute";
        private const int FishCount = 14;

        /// <summary>水草撒點的空間格：邊長要大於最大的間距。</summary>
        private const float CellSize = 0.03f;

        /// <summary>
        /// 示範造景的間距倍率（AQ-103）：乘在 PlantProfile.MinSpacing 上，株數約與倍率平方成反比，
        /// 1.12 倍約少 20%，讓石頭、沉木與底砂多露出一些。只影響示範造景，玩家的水草筆刷仍用原本的間距。
        /// 撒點是填滿式的 dart throwing，減少嘗試次數不會等比減少株數，所以改間距。
        /// 間距乘上倍率後不可超過 CellSize，鄰居查詢只看 3×3 格。
        /// </summary>
        private const float DemoSpacingScale = 1.12f;

        [MenuItem("Aquarium/Setup/Build Aquascape Scene")]
        public static void Run()
        {
            var tetra = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_NeonTetra.asset");
            BuildTestScene.Run(FishCount, tetra, scenePath: ScenePath, afterBuild: scene =>
            {
                if (SetupStage4Atmosphere.Build(scene) != null) SetupLightShafts.Build(scene);
                Build(scene);
            });
        }

        /// <summary>在場景中建立 Aquascape 根物件與示範水草。</summary>
        internal static GameObject Build(Scene scene)
        {
            if (AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.JavaMossPath) == null) BuildPlantSpecies.Run();
            var rotala = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.RotalaPath);
            var vallisneria = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.VallisneriaPath);
            var eleocharis = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.EleocharisPath);
            var moss = AssetDatabase.LoadAssetAtPath<PlantProfile>(BuildPlantSpecies.JavaMossPath);
            var substrate = Object.FindAnyObjectByType<SubstrateHeightfield>();
            if (substrate == null)
            {
                Debug.LogError("[Aquarium] Build Aquascape Scene：場景中沒有 SubstrateHeightfield。");
                return null;
            }

            var root = new GameObject(RootName);
            SceneManager.MoveGameObjectToScene(root, scene);
            var hardscape = BuildHardscape(root.transform);
            var plantsObject = new GameObject("Plants");
            plantsObject.transform.SetParent(root.transform, false);
            var field = plantsObject.AddComponent<PlantField>();

            var half = substrate.Size * 0.5f;
            var keepOut = CollectKeepOut();
            foreach (var item in hardscape)
            {
                var p = item.transform.position;
                keepOut.Add(new Vector3(p.x, item.FootprintRadius * 1.15f, p.z));
            }
            var layout = new Layout(field, substrate, keepOut);

            // 後景：苦草沿後玻璃成帶，兩側較密、中央較疏，營造景深。
            layout.Scatter(vallisneria, 700, 5801, new Rect(-half.x + 0.02f, 0.1f, half.x * 2f - 0.04f, half.y - 0.12f),
                p => Mathf.Lerp(0.45f, 1f, Mathf.Abs(p.x) / half.x));
            // 中景：三群紅蝴蝶，中間偏左留一塊空地給之後的石頭。
            layout.Cluster(rotala, 5701, new Vector2(-0.26f, 0.03f), 0.085f, 45);
            layout.Cluster(rotala, 5702, new Vector2(0.2f, 0.05f), 0.1f, 60);
            layout.Cluster(rotala, 5703, new Vector2(0.34f, -0.02f), 0.06f, 25);
            // 前景：牛毛氈草皮，後緣以低頻起伏收邊，不是一條直線。
            layout.Scatter(eleocharis, 9000, 5901, new Rect(-half.x + 0.01f, -half.y + 0.01f, half.x * 2f - 0.02f, 0.17f),
                p => Mathf.Clamp01((-0.05f + 0.035f * Mathf.Sin(p.x * 11f + 1.3f) - p.y) / 0.03f));

            // 附生（AQ-75）：兩根杜鵑根的上緣長一層莫絲。
            foreach (var item in hardscape)
                if (item.Profile != null && item.Profile.Kind == HardscapeKind.Wood) MossOn(field, moss, item, 6100 + item.Id, 1500);

            // 魚游過時推開水草；茂密水草對魚群是軟障礙（AQ-74）。
            var school = Object.FindAnyObjectByType<FishSchool>();
            plantsObject.AddComponent<PlantFishPush>().Configure(AssetDatabase.LoadAssetAtPath<ComputeShader>(FishPushShaderPath), school);
            if (school != null) school.SetPlants(field);

            BuildModeUI(root.transform, hardscape.Count > 0 ? hardscape[0].transform.parent : root.transform, field);

            Debug.Log($"[Aquarium] Build Aquascape Scene：造景物 {hardscape.Count} 個；示範水草 {field.Count} 株（紅蝴蝶 {Count(field, rotala)}、" +
                      $"苦草 {Count(field, vallisneria)}、牛毛氈 {Count(field, eleocharis)}、莫絲 {Count(field, moss)}）");
            return root;
        }

        /// <summary>
        /// 示範造景（固定參數）：中間偏左的主石與兩顆配石成一組，兩根杜鵑根靠後景左右，
        /// 最後一顆小石頭以射線落在右側沉木的根部，示範疊放。
        /// </summary>
        private static List<HardscapeObject> BuildHardscape(Transform root)
        {
            if (AssetDatabase.LoadAssetAtPath<AquascapeCatalog>(BuildAquascapeAssets.CatalogPath) == null) BuildAquascapeAssets.Run();
            var school = Object.FindAnyObjectByType<FishSchool>();
            var parent = new GameObject("Hardscape").transform;
            parent.SetParent(root, false);
            var placed = new List<HardscapeObject>();
            Physics.SyncTransforms();
            void Place(string path, Vector2 xz, float yaw, Vector2 tilt, float scale)
            {
                var profile = AssetDatabase.LoadAssetAtPath<HardscapeProfile>(path);
                var item = HardscapeObject.Create(profile, school, parent);
                var ray = new Ray(new Vector3(xz.x, 2f, xz.y), Vector3.down);
                if (!HardscapeObject.Raycast(ray, 3f, item, out var hit, out var onSubstrate, out _))
                {
                    Debug.LogError($"[Aquarium] Build Aquascape Scene：{profile.name} 在 {xz} 找不到可放置的表面");
                    return;
                }
                item.Place(hit.point, onSubstrate, yaw, tilt, scale);
                placed.Add(item);
            }
            Place(BuildAquascapeAssets.RockProfilePath(2), new Vector2(-0.09f, 0.02f), 20f, new Vector2(6f, -10f), 1.3f);
            Place(BuildAquascapeAssets.RockProfilePath(3), new Vector2(0.01f, -0.03f), 110f, new Vector2(0f, 8f), 0.9f);
            Place(BuildAquascapeAssets.RockProfilePath(0), new Vector2(-0.18f, -0.05f), 250f, Vector2.zero, 0.8f);
            Place(BuildAquascapeAssets.WoodProfilePath(2), new Vector2(0.33f, 0.13f), 200f, new Vector2(-8f, 12f), 1f);
            Place(BuildAquascapeAssets.WoodProfilePath(1), new Vector2(-0.24f, 0.14f), 40f, new Vector2(10f, -6f), 0.9f);
            Place(BuildAquascapeAssets.RockProfilePath(1), new Vector2(0.335f, 0.12f), 75f, new Vector2(10f, 0f), 0.6f);
            return placed;
        }

        /// <summary>
        /// 在造景物朝上的表面撒莫絲（AQ-75）：佔地範圍內隨機取點由上往下投射，只接受打到這個物件、
        /// 表面朝上（法線 y ≥ 0.25）且與已種下的莫絲保持最小間距（三維）的點。固定種子，重跑結果一致。
        /// </summary>
        private static void MossOn(PlantField field, PlantProfile moss, HardscapeObject item, int seed, int attempts)
        {
            if (moss == null) return;
            var random = new System.Random(seed);
            var center = item.transform.position;
            var radius = item.FootprintRadius;
            var placed = new List<Vector3>();
            for (var i = 0; i < attempts; i++)
            {
                var angle = (float)random.NextDouble() * Mathf.PI * 2f;
                var distance = radius * Mathf.Sqrt((float)random.NextDouble());
                var variant = random.Next(moss.VariantCount);
                var yaw = (float)random.NextDouble() * 360f;
                var scale = Mathf.Lerp(moss.ScaleRange.x, moss.ScaleRange.y, (float)random.NextDouble());
                var tint = (float)random.NextDouble();
                var origin = new Vector3(center.x + Mathf.Cos(angle) * distance, center.y + 2f, center.z + Mathf.Sin(angle) * distance);
                if (!HardscapeObject.Raycast(new Ray(origin, Vector3.down), 3f, null, out var hit, out _, out var hitObject) ||
                    hitObject != item || hit.normal.y < 0.25f) continue;
                var tooClose = false;
                var spacing = moss.MinSpacing * DemoSpacingScale;
                foreach (var other in placed)
                    if ((other - hit.point).sqrMagnitude < spacing * spacing) { tooClose = true; break; }
                if (tooClose) continue;
                placed.Add(hit.point);
                var host = item.transform;
                field.AddAttached(moss, variant, item.Id, host.localToWorldMatrix, host.InverseTransformPoint(hit.point),
                    host.InverseTransformDirection(hit.normal), yaw, scale, tint);
            }
        }

        /// <summary>造景模式（AQ-66）：UIDocument（模式按鈕、調色盤、狀態列）與 AquascapeMode。</summary>
        private static void BuildModeUI(Transform root, Transform hardscapeRoot, PlantField plants)
        {
            var go = new GameObject("AquascapeMode");
            go.transform.SetParent(root, false);
            var document = go.AddComponent<UnityEngine.UIElements.UIDocument>();
            document.panelSettings = BuildAquascapeAssets.SavePanelSettings();
            document.visualTreeAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.VisualTreeAsset>(BuildAquascapeAssets.VisualTreePath);
            var mode = go.AddComponent<AquascapeMode>();
            mode.Configure(
                AssetDatabase.LoadAssetAtPath<UnityEngine.InputSystem.InputActionAsset>(BuildAquascapeAssets.InputActionsPath),
                AssetDatabase.LoadAssetAtPath<AquascapeCatalog>(BuildAquascapeAssets.CatalogPath),
                document);
            // 造景攝影機（AQ-67）：掛在主攝影機上，只在造景模式作用。
            var camera = Camera.main;
            if (camera != null) camera.gameObject.AddComponent<AquascapeCamera>().Configure(mode, Object.FindAnyObjectByType<SwimBounds>());
            // 造景操作與擺放工具（AQ-68）。
            var operations = go.AddComponent<AquascapeOperations>();
            operations.Configure(Object.FindAnyObjectByType<FishSchool>(), hardscapeRoot, plants);
            var ringMaterial = BuildAquascapeAssets.SaveSelectionRingMaterial();
            go.AddComponent<AquascapePlacementTool>().Configure(mode, operations, camera, ringMaterial);
            // 水草筆刷（AQ-69）。
            go.AddComponent<AquascapePlantBrush>().Configure(mode, operations, camera, ringMaterial);
            // 復原與重做（AQ-70）：Cmd／Ctrl＋Z、Cmd／Ctrl＋Shift＋Z。
            var history = go.AddComponent<AquascapeHistory>();
            history.Configure(mode, operations);
            // 自動存讀檔（AQ-72）：Play 時有存檔就取代示範造景。
            go.AddComponent<AquascapeSave>().Configure(mode, operations, history);
        }

        private static int Count(PlantField field, PlantProfile profile)
        {
            for (var i = 0; i < field.Species.Count; i++) if (field.Species[i] == profile) return field.CountOf(i);
            return 0;
        }

        /// <summary>打氣石與過濾器出水管附近不種植物（XZ 圓形範圍）。</summary>
        private static List<Vector3> CollectKeepOut()
        {
            var result = new List<Vector3>();
            foreach (var name in new[] { "Stage4_Atmosphere/AirStone", "Stage4_Atmosphere/FilterOutlet" })
            {
                var target = GameObject.Find(name);
                if (target != null) result.Add(new Vector3(target.transform.position.x, 0.035f, target.transform.position.z));
            }
            return result;
        }

        /// <summary>
        /// 以 dart throwing 撒點：每株與已種下的水草保持兩者間距的平均值以上。
        /// 固定種子、固定嘗試次數，重跑結果一致。
        /// </summary>
        private sealed class Layout
        {
            private readonly PlantField field;
            private readonly SubstrateHeightfield substrate;
            private readonly List<Vector3> keepOut; // xz = 中心、y = 半徑
            private readonly Dictionary<Vector2Int, List<(Vector2 position, float spacing)>> grid =
                new Dictionary<Vector2Int, List<(Vector2, float)>>();

            public Layout(PlantField field, SubstrateHeightfield substrate, List<Vector3> keepOut)
            {
                this.field = field;
                this.substrate = substrate;
                this.keepOut = keepOut;
            }

            /// <summary>在矩形內嘗試 attempts 次；density(p) 為 0～1 的接受機率。</summary>
            public void Scatter(PlantProfile profile, int attempts, int seed, Rect area, System.Func<Vector2, float> density)
            {
                var random = new System.Random(seed);
                for (var i = 0; i < attempts; i++)
                {
                    var p = new Vector2(area.xMin + (float)random.NextDouble() * area.width, area.yMin + (float)random.NextDouble() * area.height);
                    var accept = (float)random.NextDouble();
                    if (accept > density(p)) continue;
                    TryPlace(profile, p, random);
                }
            }

            /// <summary>以中心為圓心的一群，越靠近中心越密。</summary>
            public void Cluster(PlantProfile profile, int seed, Vector2 center, float radius, int attempts)
            {
                var random = new System.Random(seed);
                for (var i = 0; i < attempts * 4; i++)
                {
                    var angle = (float)random.NextDouble() * Mathf.PI * 2f;
                    var distance = radius * Mathf.Sqrt((float)random.NextDouble());
                    var p = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
                    TryPlace(profile, p, random);
                }
            }

            private void TryPlace(PlantProfile profile, Vector2 p, System.Random random)
            {
                // 亂數先全部取出，無論是否種下都消耗相同數量，版面只由種子決定。
                var variant = random.Next(profile.VariantCount);
                var yaw = (float)random.NextDouble() * 360f;
                var scale = Mathf.Lerp(profile.ScaleRange.x, profile.ScaleRange.y, (float)random.NextDouble());
                var tint = (float)random.NextDouble();

                var half = substrate.Size * 0.5f;
                var origin = substrate.transform.position;
                if (Mathf.Abs(p.x - origin.x) > half.x - 0.01f || Mathf.Abs(p.y - origin.z) > half.y - 0.01f) return;
                foreach (var zone in keepOut)
                    if ((p - new Vector2(zone.x, zone.z)).sqrMagnitude < zone.y * zone.y) return;
                var spacing = profile.MinSpacing * DemoSpacingScale;
                var cell = new Vector2Int(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.y / CellSize));
                for (var dz = -1; dz <= 1; dz++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (!grid.TryGetValue(cell + new Vector2Int(dx, dz), out var list)) continue;
                    foreach (var (other, otherSpacing) in list)
                    {
                        var required = (spacing + otherSpacing) * 0.5f;
                        if ((other - p).sqrMagnitude < required * required) return;
                    }
                }
                if (!grid.TryGetValue(cell, out var bucket)) grid[cell] = bucket = new List<(Vector2, float)>();
                bucket.Add((p, spacing));

                var position = new Vector3(p.x, 0f, p.y);
                position.y = substrate.SampleSurfaceY(position);
                field.Add(profile, variant, position, yaw, scale, tint);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Reflection;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 造景物的固定步長驗證（AQ-64，之後的造景 issue 會再加檢查項）。
    /// 在遠離實際魚缸的位置建立暫時的底砂與魚群，不更動場景與資產：
    /// ① 每種造景物：縮放與傾斜夾制、貼合與埋入深度、不浮空也不整顆陷入、避障盒涵蓋網格、註冊與取消註冊
    /// ② 疊放：射線打到沉木時放在沉木上，只沉一點點
    /// ③ 魚群在石頭與沉木之間游 60 秒：魚中心不進入任何避障盒、零硬夾回
    /// </summary>
    public static class ValidateAquascape
    {
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly Vector3 Origin = new Vector3(200f, 50f, 200f);

        [MenuItem("Aquarium/Validation/Validate Aquascape")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行造景驗證。");
                return;
            }
            var randomState = UnityEngine.Random.state;
            GameObject root = null;
            FishSchool school = null;
            try
            {
                var catalog = AssetDatabase.LoadAssetAtPath<AquascapeCatalog>(BuildAquascapeAssets.CatalogPath);
                Require(catalog != null && catalog.Hardscape.Count > 0, "請先執行 Build Aquascape Assets");
                root = new GameObject("__AquascapeValidation") { hideFlags = HideFlags.HideAndDontSave };
                root.transform.position = Origin;
                var substrate = CreateSubstrate(root.transform);
                var bounds = root.AddComponent<SwimBounds>();
                bounds.Configure(new Vector3(0.9f, 0.45f, 0.45f), 0.008f, substrate.MinHeight, 0.03f);
                school = root.AddComponent<FishSchool>();
                school.Configure(bounds, substrate);
                Physics.SyncTransforms();

                var report = ValidatePlacement(catalog, school, root.transform);
                var stack = ValidateStacking(catalog, school, root.transform);
                var fish = ValidateFishAvoidance(catalog, school, root.transform, bounds);
                var camera = ValidateCamera(root.transform, bounds);
                var tool = ValidatePlacementTool(catalog, school, root.transform);
                var brush = ValidateBrush(catalog, school, root.transform);
                var epiphyte = ValidateEpiphytes(catalog, school, root.transform);
                var stock = ValidateStock(catalog, school, root.transform);
                Debug.Log($"[AQ-64] 造景驗證通過：{report}；{stack}；{fish}；{camera}；{tool}；{brush}；{epiphyte}");
                Debug.Log($"[AQ-109] 造景庫存驗證通過：{stock}");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                if (school != null) school.ReleaseBuffers();
                if (root != null) Object.DestroyImmediate(root);
                Physics.SyncTransforms();
                UnityEngine.Random.state = randomState;
            }
        }

        private static SubstrateHeightfield CreateSubstrate(Transform parent)
        {
            var go = new GameObject("Substrate", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider)) { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0.008f, 0f);
            var substrate = go.AddComponent<SubstrateHeightfield>();
            substrate.Configure(new Vector2(0.884f, 0.434f));
            return substrate;
        }

        private static string ValidatePlacement(AquascapeCatalog catalog, FishSchool school, Transform parent)
        {
            var maxBuryError = 0f;
            var minCoverage = 1f;
            for (var i = 0; i < catalog.Hardscape.Count; i++)
            {
                var profile = catalog.Hardscape[i];
                var item = HardscapeObject.Create(profile, school, parent);
                item.gameObject.hideFlags = HideFlags.HideAndDontSave;
                var xz = new Vector2(Origin.x - 0.3f + i * 0.1f, Origin.z + (i % 2 == 0 ? 0.08f : -0.06f));
                Require(HardscapeObject.Raycast(new Ray(new Vector3(xz.x, Origin.y + 2f, xz.y), Vector3.down), 3f, item,
                    out var hit, out var onSubstrate, out _), $"{profile.name}：射線沒有打到底砂");
                Require(onSubstrate, $"{profile.name}：射線應該先打到底砂");

                // 夾制：縮放 0.5～2、傾斜 ≤ 最大傾斜角。
                Require(Mathf.Approximately(item.Place(hit.point, true, 30f, Vector2.zero, 5f), profile.ScaleRange.y), "縮放沒有夾在上限");
                Require(Mathf.Approximately(item.Place(hit.point, true, 30f, Vector2.zero, 0.1f), profile.ScaleRange.x), "縮放沒有夾在下限");
                item.Place(hit.point, true, 30f, new Vector2(60f, 0f), 1f);
                Require(Mathf.Abs(item.Tilt.magnitude - profile.MaxTilt) < 1e-3f, "傾斜沒有夾在上限");

                var scale = item.Place(hit.point, true, 17f + i * 40f, new Vector2(8f, -5f), 1.2f);
                var height = item.MeshHeight * scale;
                var expectedY = hit.point.y - profile.BuryFraction * height;
                maxBuryError = Mathf.Max(maxBuryError, Mathf.Abs(item.transform.position.y - expectedY));
                Require(Mathf.Abs(item.transform.position.y - expectedY) < 1e-4f, $"{profile.name}：埋入深度錯誤");

                // 不浮空（有一部分在底砂下）、不整顆陷入（頂部高出底砂超過一半高度）。
                var vertices = profile.Mesh.vertices;
                float below = float.PositiveInfinity, above = float.NegativeInfinity;
                var world = new Vector3[vertices.Length];
                for (var v = 0; v < vertices.Length; v++)
                {
                    world[v] = item.transform.TransformPoint(vertices[v]);
                    var gap = world[v].y - substrate(world[v]);
                    below = Mathf.Min(below, gap);
                    above = Mathf.Max(above, gap);
                }
                Require(below < 0f, $"{profile.name}：浮在底砂上（最低點高出 {below * 1000f:F1} mm）");
                Require(above > height * 0.5f, $"{profile.name}：整顆陷入底砂");

                // 避障盒涵蓋網格：頂點落在任一盒子（放寬 2 mm）內的比例。
                var obstacles = item.GetComponentsInChildren<SwimObstacle>();
                Require(obstacles.Length == profile.ObstacleBoxes.Length, $"{profile.name}：避障代理數量與 Profile 不符");
                var data = new List<FishObstacleData>();
                foreach (var obstacle in obstacles) data.Add(obstacle.Bake());
                var inside = 0;
                foreach (var point in world)
                {
                    foreach (var box in data)
                    {
                        if (box.Distance(point, out _) > 0.002f + 0.25f * Mathf.Min(box.HalfSize.x, box.HalfSize.y)) continue;
                        inside++;
                        break;
                    }
                }
                var coverage = inside / (float)world.Length;
                minCoverage = Mathf.Min(minCoverage, coverage);
                Require(coverage > 0.97f, $"{profile.name}：避障盒只涵蓋 {coverage:P1} 的網格頂點");
                foreach (var obstacle in obstacles) Require(obstacle.School == school, $"{profile.name}：避障代理沒有註冊到魚群");
            }

            // 取消註冊：刪除一個物件後，魚群清單中仍然存在的代理少了它的數量（已刪除的會在烘焙時移出）。
            var before = LiveObstacles(school);
            var last = parent.GetComponentsInChildren<HardscapeObject>()[0];
            var removed = last.GetComponentsInChildren<SwimObstacle>().Length;
            Object.DestroyImmediate(last.gameObject);
            var after = LiveObstacles(school);
            Require(before - after == removed, $"刪除造景物後魚群的避障代理數量不對（{before} → {after}，應減少 {removed}）");
            return $"{catalog.Hardscape.Count} 種造景物貼合誤差 {maxBuryError * 1000f:F3} mm、避障盒最少涵蓋 {minCoverage:P1} 的頂點、夾制與註冊正常";

            float substrate(Vector3 p) => SubstrateHeightfield.Find(p).SampleSurfaceY(p);
        }

        private static int LiveObstacles(FishSchool school)
        {
            var count = (int)typeof(FishSchool).GetField("obstacleCount", Flags).GetValue(school);
            var list = (SwimObstacle[])typeof(FishSchool).GetField("obstacles", Flags).GetValue(school);
            var live = 0;
            for (var i = 0; i < count; i++) if (list[i] != null) live++;
            return live;
        }

        private static string ValidateStacking(AquascapeCatalog catalog, FishSchool school, Transform parent)
        {
            HardscapeProfile wood = null, rock = null;
            foreach (var profile in catalog.Hardscape)
            {
                if (profile.Kind == HardscapeKind.Wood && wood == null) wood = profile;
                if (profile.Kind == HardscapeKind.Rock && rock == null) rock = profile;
            }
            var center = new Vector2(Origin.x + 0.2f, Origin.z);
            var woodObject = HardscapeObject.Create(wood, school, parent);
            HardscapeObject.Raycast(new Ray(new Vector3(center.x, Origin.y + 2f, center.y), Vector3.down), 3f, woodObject, out var ground, out _, out _);
            woodObject.Place(ground.point, true, 0f, Vector2.zero, 1f);

            // 在沉木附近找一條會先打到沉木的垂直射線。
            for (var dz = -0.04f; dz <= 0.04f; dz += 0.004f)
            for (var dx = -0.04f; dx <= 0.04f; dx += 0.004f)
            {
                var ray = new Ray(new Vector3(center.x + dx, Origin.y + 2f, center.y + dz), Vector3.down);
                if (!HardscapeObject.Raycast(ray, 3f, null, out var hit, out var onSubstrate, out var hitObject) || hitObject != woodObject) continue;
                var stone = HardscapeObject.Create(rock, school, parent);
                var scale = stone.Place(hit.point, onSubstrate, 0f, Vector2.zero, 0.5f);
                var expected = hit.point.y - HardscapeObject.StackedBuryFraction * stone.MeshHeight * scale;
                Require(!onSubstrate, "打到沉木時被當成底砂");
                Require(Mathf.Abs(stone.transform.position.y - expected) < 1e-4f, "疊放高度錯誤");
                Require(stone.transform.position.y > ground.point.y, "疊放的石頭沒有在沉木上方");
                // 疊放的石頭本身不應成為射線命中的干擾：忽略自己後仍打到沉木。
                Require(HardscapeObject.Raycast(ray, 3f, stone, out _, out _, out var again) && again == woodObject, "忽略自己的射線沒有打到下面的沉木");
                return $"疊放：石頭落在沉木上（高出底砂 {(stone.transform.position.y - ground.point.y) * 100f:F1} cm）";
            }
            throw new InvalidOperationException("[AQ-64] 找不到會打到沉木的射線");
        }

        private static string ValidateFishAvoidance(AquascapeCatalog catalog, FishSchool school, Transform parent, SwimBounds bounds)
        {
            // 在缸中央放一顆大石頭與一根沉木，讓魚必須繞行。
            HardscapeProfile wood = null, rock = null;
            foreach (var profile in catalog.Hardscape)
            {
                if (profile.Kind == HardscapeKind.Wood) wood = profile;
                if (profile.Kind == HardscapeKind.Rock) rock = profile;
            }
            foreach (var (profile, x, scale) in new[] { (rock, -0.08f, 1.6f), (wood, 0.1f, 1.2f) })
            {
                var item = HardscapeObject.Create(profile, school, parent);
                HardscapeObject.Raycast(new Ray(new Vector3(Origin.x + x, Origin.y + 2f, Origin.z), Vector3.down), 3f, item, out var hit, out var onSubstrate, out _);
                item.Place(hit.point, onSubstrate, 35f, Vector2.zero, scale);
            }
            var obstacles = parent.GetComponentsInChildren<SwimObstacle>();

            UnityEngine.Random.InitState(6464);
            var material = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
            var profiles = new List<FishProfile>();
            var motors = new List<FishMotor>();
            for (var i = 0; i < 6; i++)
            {
                var profile = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FishProfile>($"Assets/_Project/Data/FishProfile_Test_{i % 3 + 1:00}.asset"));
                profiles.Add(profile);
                var fish = new GameObject("Probe" + i) { hideFlags = HideFlags.HideAndDontSave };
                fish.transform.SetParent(parent);
                fish.transform.position = bounds.WorldBounds.center + new Vector3((i - 2.5f) * 0.12f, 0.08f, (i % 2 - 0.5f) * 0.12f);
                fish.transform.rotation = Quaternion.Euler(0f, 40f + i * 83f, 0f);
                fish.AddComponent<MeshRenderer>().sharedMaterial = material;
                var motor = fish.AddComponent<FishMotor>();
                typeof(FishMotor).GetField("profile", Flags).SetValue(motor, profile);
                typeof(FishMotor).GetField("currentResponse", Flags).SetValue(motor, 0f);
                var agent = fish.AddComponent<FishAgent>();
                agent.Configure(school, 700 + i * 31);
                typeof(FishMotor).GetMethod("Awake", Flags).Invoke(motor, null);
                school.Register(agent);
                motors.Add(motor);
            }
            try
            {
                var clampsBefore = school.HardClampCount;
                var closest = float.PositiveInfinity;
                for (var frame = 0; frame < 60 * 60; frame++)
                {
                    school.Simulate(1f / 60f);
                    foreach (var motor in motors)
                    foreach (var obstacle in obstacles)
                    {
                        var distance = obstacle.Bake().Distance(motor.transform.position, out _);
                        closest = Mathf.Min(closest, distance);
                        Require(distance > 0f, $"魚中心進入造景物的避障盒（第 {frame} 幀，深入 {-distance * 1000f:F1} mm）");
                    }
                }
                Require(school.HardClampCount == clampsBefore, "魚群在造景物之間游動時觸發硬夾回");
                return $"魚群 6 條 60 秒：魚中心與避障盒最近 {closest * 1000f:F1} mm、零硬夾回";
            }
            finally
            {
                foreach (var profile in profiles) Object.DestroyImmediate(profile);
            }
        }

        /// <summary>
        /// 造景攝影機（AQ-67）：夾制、隨機操作 600 步都停在前玻璃外與底砂以上、yaw 不超過限制，
        /// 離開造景模式後回到原本的觀賞視角。
        /// </summary>
        private static string ValidateCamera(Transform parent, SwimBounds bounds)
        {
            var go = new GameObject("__AquascapeCamera", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(parent, false);
            var water = bounds.WorldBounds;
            var viewPosition = new Vector3(water.center.x, water.center.y, water.min.z - 1.25f);
            go.transform.SetPositionAndRotation(viewPosition, Quaternion.identity);
            var camera = go.AddComponent<AquascapeCamera>();
            camera.Configure(null, bounds);
            camera.Begin();

            camera.Orbit(new Vector2(500f, 0f));
            camera.Orbit(new Vector2(0f, 500f));
            camera.Zoom(50f);
            camera.Pan(new Vector2(10f, -10f));
            for (var i = 0; i < 300; i++) camera.Step(1f / 60f);
            Require(water.Contains(camera.Target + (water.center - camera.Target) * 1e-4f), "平移後目標跑出缸外");

            var random = new System.Random(67);
            float R(float a, float b) => a + (float)random.NextDouble() * (b - a);
            var frontLimit = water.min.z - 0.06f + 1e-4f;
            var maxYaw = 0f;
            for (var i = 0; i < 600; i++)
            {
                switch (random.Next(3))
                {
                    case 0: camera.Orbit(new Vector2(R(-40f, 40f), R(-30f, 30f))); break;
                    case 1: camera.Zoom(R(-1.5f, 1.5f)); break;
                    default: camera.Pan(new Vector2(R(-0.08f, 0.08f), R(-0.08f, 0.08f))); break;
                }
                camera.Step(1f / 60f);
                var position = go.transform.position;
                Require(position.z <= frontLimit, $"攝影機穿過前玻璃（z = {position.z:F3}）");
                Require(position.y >= water.min.y + 0.01f - 1e-4f, "攝影機低於底砂");
                var flat = Vector3.ProjectOnPlane(go.transform.forward, Vector3.up);
                var yaw = Vector3.SignedAngle(Vector3.forward, flat, Vector3.up);
                maxYaw = Mathf.Max(maxYaw, Mathf.Abs(yaw));
                Require(Mathf.Abs(yaw) <= 70.5f, $"攝影機轉到側面或背面（yaw {yaw:F1}°）");
            }

            camera.End();
            var steps = 0;
            while (camera.IsReturning && steps++ < 1200) camera.Step(1f / 60f);
            Require(!camera.IsReturning, "離開造景模式後沒有回到觀賞視角");
            Require((go.transform.position - viewPosition).magnitude < 1e-4f && Quaternion.Angle(go.transform.rotation, Quaternion.identity) < 0.05f,
                "回到的觀賞視角與原本不同");
            return $"攝影機隨機操作 600 步都在前玻璃外與底砂以上（最大 yaw {maxYaw:F1}°），離開後 {steps} 步回到觀賞視角";
        }

        /// <summary>
        /// 擺放工具與造景操作（AQ-68）：以合成輸入驅動 Tick，依序測試預覽放置、點選、拖曳移動（一次手勢一筆紀錄）、
        /// 滾輪旋轉、Alt＋滾輪縮放、Shift 拖曳傾斜（夾在上限）、疊放、Delete 刪除，以及魚的避障代理跟著移動。
        /// </summary>
        private static string ValidatePlacementTool(AquascapeCatalog catalog, FishSchool school, Transform parent)
        {
            var go = new GameObject("__AquascapeTool") { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(parent, false);
            var hardscapeRoot = new GameObject("Hardscape") { hideFlags = HideFlags.HideAndDontSave }.transform;
            hardscapeRoot.SetParent(parent, false);
            var mode = go.AddComponent<AquascapeMode>();
            var operations = go.AddComponent<AquascapeOperations>();
            operations.Configure(school, hardscapeRoot);
            var tool = go.AddComponent<AquascapePlacementTool>();
            tool.Configure(mode, operations, null, null);
            tool.Bind();
            var records = new List<AquascapeOperation>();
            operations.Performed += records.Add;
            mode.SetActive(true);

            HardscapeProfile rock = null, wood = null;
            foreach (var profile in catalog.Hardscape)
            {
                if (profile.Kind == HardscapeKind.Rock && rock == null) rock = profile;
                if (profile.Kind == HardscapeKind.Wood && wood == null) wood = profile;
            }
            Ray Down(float x, float z) => new Ray(new Vector3(Origin.x + x, Origin.y + 2f, Origin.z + z), Vector3.down);
            void Tick(PlacementInput input) { tool.Tick(input); Physics.SyncTransforms(); }

            // 預覽與放置：選取沉木 → 預覽跟著游標 → 左鍵放下。
            mode.Select(wood);
            Require(tool.Preview != null, "選取沉木後沒有出現預覽");
            Tick(new PlacementInput { Ray = Down(-0.2f, 0.05f) });
            Require(tool.Preview.gameObject.activeSelf, "預覽沒有顯示在游標位置");
            Tick(new PlacementInput { Ray = Down(-0.2f, 0.05f), PrimaryDown = true, PrimaryHeld = true });
            Require(records.Count == 1 && records[0].Kind == AquascapeOperationKind.PlaceHardscape, "左鍵沒有放置造景物");
            var woodObject = records[0].Target;
            Require(woodObject.OnSubstrate, "沉木應放在底砂上");
            // 疊放：預覽換成石頭，射線打在沉木上時放在沉木上。
            mode.Select(rock);
            HardscapeObject stacked = null;
            for (var dz = -0.04f; dz <= 0.04f && stacked == null; dz += 0.004f)
            for (var dx = -0.04f; dx <= 0.04f && stacked == null; dx += 0.004f)
            {
                if (!HardscapeObject.Raycast(Down(-0.2f + dx, 0.05f + dz), 3f, null, out _, out _, out var hitObject) || hitObject != woodObject) continue;
                Tick(new PlacementInput { Ray = Down(-0.2f + dx, 0.05f + dz), PrimaryDown = true, PrimaryHeld = true });
                stacked = records[records.Count - 1].Target;
            }
            Require(stacked != null && !stacked.OnSubstrate, "石頭沒有疊在沉木上");
            mode.Select(null);
            Require(tool.Preview == null, "取消選取後預覽沒有移除");

            // 放一顆石頭在空地，再點選、拖曳移動。
            mode.Select(rock);
            Tick(new PlacementInput { Ray = Down(0.15f, -0.15f), PrimaryDown = true, PrimaryHeld = true });
            var stone = records[records.Count - 1].Target;
            mode.Select(null);
            var count = records.Count;
            Tick(new PlacementInput { Ray = new Ray(stone.GetComponent<MeshRenderer>().bounds.center + Vector3.up, Vector3.down), PrimaryDown = true, PrimaryHeld = true });
            Require(tool.Selected == stone, "點擊沒有選取造景物");
            var obstacleBefore = stone.GetComponentInChildren<SwimObstacle>().Bake().Center;
            for (var i = 1; i <= 10; i++) Tick(new PlacementInput { Ray = Down(0.15f + i * 0.01f, -0.15f), PrimaryHeld = true });
            Tick(new PlacementInput { Ray = Down(0.25f, -0.15f), PrimaryUp = true });
            Require(records.Count == count + 1 && records[count].Kind == AquascapeOperationKind.ReposeHardscape, $"一次拖曳應只記錄一筆操作（{records.Count - count} 筆）");
            Require(Mathf.Abs(stone.ContactPoint.x - (Origin.x + 0.25f)) < 1e-3f, "拖曳後沒有移到游標位置");
            Require(stone.OnSubstrate, "拖曳到空地時應貼合底砂");
            var expectedY = stone.ContactPoint.y - stone.Profile.BuryFraction * stone.MeshHeight * stone.Scale;
            Require(Mathf.Abs(stone.transform.position.y - expectedY) < 1e-4f, "移動後沒有重新貼合底砂");
            Require(((Vector3)(stone.GetComponentInChildren<SwimObstacle>().Bake().Center - obstacleBefore)).magnitude > 0.05f, "魚的避障代理沒有跟著移動");

            // 滾輪旋轉、Alt＋滾輪縮放、Shift 拖曳傾斜。
            var yaw = stone.Yaw;
            Tick(new PlacementInput { Ray = Down(0.25f, -0.15f), Scroll = 1f });
            Require(Mathf.Abs(stone.Yaw - yaw - 15f) < 1e-3f, "滾輪沒有轉動 15°");
            var scale = stone.Scale;
            Tick(new PlacementInput { Ray = Down(0.25f, -0.15f), Scroll = 2f, Alt = true });
            Require(Mathf.Abs(stone.Scale - Mathf.Clamp(scale * 1.05f * 1.05f, 0.5f, 2f)) < 1e-4f, "Alt＋滾輪沒有縮放");
            for (var i = 0; i < 30; i++) Tick(new PlacementInput { Ray = Down(0.25f, -0.15f), Scroll = 3f, Alt = true });
            Require(Mathf.Abs(stone.Scale - 2f) < 1e-4f, "縮放沒有夾在上限 2 倍");
            Tick(new PlacementInput { Ray = new Ray(stone.GetComponent<MeshRenderer>().bounds.center + Vector3.up, Vector3.down), PrimaryDown = true, PrimaryHeld = true });
            for (var i = 0; i < 20; i++) Tick(new PlacementInput { Ray = Down(0.25f, -0.15f), PrimaryHeld = true, Shift = true, Look = new Vector2(0f, -40f) });
            Tick(new PlacementInput { Ray = Down(0.25f, -0.15f), PrimaryUp = true });
            Require(stone.Tilt.magnitude > 30f && stone.Tilt.magnitude <= stone.Profile.MaxTilt + 1e-3f, $"Shift 拖曳傾斜不正確（{stone.Tilt.magnitude:F1}°）");

            // Delete 刪除。
            Tick(new PlacementInput { Ray = Down(0.25f, -0.15f), Delete = true });
            Require(records[records.Count - 1].Kind == AquascapeOperationKind.DeleteHardscape && stone == null, "Delete 沒有刪除選取的造景物");
            Require(tool.Selected == null, "刪除後仍保留選取");
            mode.SetActive(false);
            return $"擺放工具：預覽放置、疊放、點選、拖曳（一次手勢一筆紀錄）、旋轉、縮放（夾在 2 倍）、傾斜（{35f:F0}° 上限）、刪除共 {records.Count} 筆操作";
        }

        /// <summary>
        /// 水草筆刷與覆蓋刪除（AQ-69）：一筆刷只記一筆、同種與混種的最小間距成立、
        /// 橡皮擦只擦同種（Shift 擦全部）、放下石頭時刪除被蓋住的水草並記在同一筆操作、刷過石頭時不種在它的佔地範圍內。
        /// </summary>
        private static string ValidateBrush(AquascapeCatalog catalog, FishSchool school, Transform parent)
        {
            var go = new GameObject("__AquascapeBrush") { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(parent, false);
            var fieldObject = new GameObject("Plants") { hideFlags = HideFlags.HideAndDontSave };
            fieldObject.transform.SetParent(parent, false);
            var field = fieldObject.AddComponent<PlantField>();
            var hardscapeRoot = new GameObject("BrushHardscape") { hideFlags = HideFlags.HideAndDontSave }.transform;
            hardscapeRoot.SetParent(parent, false);
            var mode = go.AddComponent<AquascapeMode>();
            var operations = go.AddComponent<AquascapeOperations>();
            operations.Configure(school, hardscapeRoot, field);
            var brush = go.AddComponent<AquascapePlantBrush>();
            brush.Configure(mode, operations, null, null);
            var records = new List<AquascapeOperation>();
            operations.Performed += records.Add;
            var history = go.AddComponent<AquascapeHistory>();
            history.Configure(mode, operations);
            history.Bind();
            var initial = Snapshot(field, hardscapeRoot);
            mode.SetActive(true);

            PlantProfile carpet = null, stem = null;
            foreach (var plant in catalog.Plants)
            {
                if (plant.Kind == PlantKind.Carpet) carpet = plant;
                if (plant.Kind == PlantKind.Stem) stem = plant;
            }
            HardscapeProfile rock = null;
            foreach (var profile in catalog.Hardscape) if (profile.Kind == HardscapeKind.Rock) { rock = profile; break; }
            Ray Down(float x, float z) => new Ray(new Vector3(Origin.x + x, Origin.y + 2f, Origin.z + z), Vector3.down);
            void Stroke(float x0, float x1, float z, bool ctrl = false, bool shift = false)
            {
                brush.Tick(new PlacementInput { Ray = Down(x0, z), PrimaryDown = true, PrimaryHeld = true, Ctrl = ctrl, Shift = shift });
                for (var i = 1; i <= 12; i++) brush.Tick(new PlacementInput { Ray = Down(Mathf.Lerp(x0, x1, i / 12f), z), PrimaryHeld = true, Ctrl = ctrl, Shift = shift });
                brush.Tick(new PlacementInput { Ray = Down(x1, z), PrimaryUp = true, Ctrl = ctrl, Shift = shift });
            }

            // 一筆草皮：只記一筆操作，數量與清單一致。
            mode.Select(carpet);
            mode.SetBrush(0.05f, 1f);
            Stroke(-0.36f, -0.12f, -0.17f);
            Require(records.Count == 1 && records[0].Kind == AquascapeOperationKind.PaintPlants, $"一筆刷應只記錄一筆操作（{records.Count} 筆）");
            var carpetCount = field.Count;
            Require(carpetCount > 20 && records[0].AddedPlants.Length == carpetCount, $"筆刷沒有種下足夠的草皮（{carpetCount} 叢）");

            // 混種：在同一區刷紅蝴蝶，兩種之間保持平均間距。
            mode.Select(stem);
            Stroke(-0.36f, -0.12f, -0.17f);
            var stemCount = field.Count - carpetCount;
            Require(stemCount > 0, "混種時沒有種下第二種水草");
            var minRatio = MinSpacingRatio(field);
            Require(minRatio >= 0.999f, $"水草間距小於最小間距（最小比例 {minRatio:F3}）");

            // 橡皮擦：以一株紅蝴蝶為中心，Ctrl 只擦同種；再以一叢草皮為中心，Ctrl＋Shift 擦全部。
            var before = records.Count;
            mode.SetBrush(0.03f, 1f);
            var stemCenter = FirstOf(field, stem) - new Vector3(Origin.x, 0f, Origin.z);
            Stroke(stemCenter.x - 0.005f, stemCenter.x + 0.005f, stemCenter.z, ctrl: true);
            Require(records.Count == before + 1 && records[before].Kind == AquascapeOperationKind.ErasePlants, "橡皮擦應只記錄一筆操作");
            foreach (var removed in records[before].RemovedPlants)
                Require(field.Species[removed.species] == stem, "Ctrl 橡皮擦擦到了其他物種");
            var query = new List<int>();
            var eraseCenter = new Vector3(Origin.x + stemCenter.x, 0f, Origin.z + stemCenter.z);
            Require(field.QueryRadius(eraseCenter, 0.02f, query, stem) == 0, "橡皮擦範圍內仍有紅蝴蝶");
            var carpetCenter = FirstOf(field, carpet) - new Vector3(Origin.x, 0f, Origin.z);
            Stroke(carpetCenter.x - 0.005f, carpetCenter.x + 0.005f, carpetCenter.z, ctrl: true, shift: true);
            Require(field.QueryRadius(new Vector3(Origin.x + carpetCenter.x, 0f, Origin.z + carpetCenter.z), 0.02f, query) == 0, "Ctrl＋Shift 橡皮擦範圍內仍有水草");

            // 覆蓋刪除：石頭放在草皮上，被蓋住的水草刪除並記在同一筆操作。
            HardscapeObject.Raycast(Down(-0.18f, -0.17f), 3f, null, out var ground, out var onSubstrate, out _);
            var stone = operations.PlaceHardscape(rock, ground.point, onSubstrate, 0f, Vector2.zero, 0.8f);
            Physics.SyncTransforms();
            var place = records[records.Count - 1];
            Require(place.Kind == AquascapeOperationKind.PlaceHardscape && place.RemovedPlants.Length > 0, "放下石頭時沒有刪除被蓋住的水草");
            Require(field.QueryRadius(stone.transform.position, stone.FootprintRadius, query) == 0, "石頭佔地範圍內仍有水草");

            // 刷過石頭：不種在石頭佔地範圍內。
            mode.Select(carpet);
            mode.SetBrush(0.06f, 1f);
            Stroke(-0.24f, -0.12f, -0.17f);
            Require(field.QueryRadius(stone.transform.position, stone.FootprintRadius, query) == 0, "筆刷把水草種在石頭底下");

            // 庫存限制下的筆刷（AQ-140）：只剩 4 株時，一筆密度很高的筆刷回傳 4，缸中也只多 4 株。
            int CountOf(PlantProfile profile)
            {
                var n = 0;
                for (var i = 0; i < field.Count; i++) if (field.Species[field[i].species] == profile) n++;
                return n;
            }
            var stemBefore = CountOf(stem);
            operations.Stock = new LimitedStock(() => stemBefore + 4 - CountOf(stem));
            HardscapeObject.Raycast(Down(0.2f, 0.12f), 3f, null, out var open, out _, out _);
            operations.BeginStroke();
            var limited = brush.Paint(stem, open.point, 0.08f, 1f);
            operations.EndStroke();
            operations.Stock = null;
            Require(limited == 4 && CountOf(stem) == stemBefore + 4, $"庫存剩 4 株時筆刷應回傳 4（回傳 {limited}、實際多 {CountOf(stem) - stemBefore} 株）");
            mode.SetActive(false);
            var undoReport = ValidateHistory(history, operations, field, hardscapeRoot, stone, rock, initial);
            // 存讀檔會重建所有造景物，放在復原驗證之後。
            var saveReport = ValidateSaveLoad(catalog, school, operations, field, hardscapeRoot);
            return $"{saveReport}；筆刷：草皮 {carpetCount} 叢（一筆一紀錄）、混種紅蝴蝶 {stemCount} 叢、最小間距比例 {minRatio:F2}、" +
                   $"橡皮擦同種／全部、放石頭刪除 {place.RemovedPlants.Length} 株被蓋住的水草、刷過石頭不種在底下、庫存剩 4 株時一筆只種 4 株；{undoReport}";
        }

        /// <summary>只限制剩餘數量的測試用庫存（AQ-140）。</summary>
        private sealed class LimitedStock : IAquascapeStock
        {
            private readonly System.Func<int> remaining;
            public LimitedStock(System.Func<int> remainingCount) => remaining = remainingCount;
            public bool Owns(ScriptableObject profile) => true;
            public int Available(ScriptableObject profile) => Mathf.Max(0, remaining());
            public void Grant(ScriptableObject profile, int amount) { }
            public event System.Action Changed { add { } remove { } }
        }

        /// <summary>
        /// 復原與重做（AQ-70）：接在筆刷驗證之後，再移動、刪除石頭，然後全部復原應回到初始狀態、全部重做應回到最終狀態；
        /// 新的操作清除重做；超過 50 步時丟掉最舊的。
        /// </summary>
        private static string ValidateHistory(AquascapeHistory history, AquascapeOperations operations, PlantField field,
            Transform hardscapeRoot, HardscapeObject stone, HardscapeProfile rock, string initial)
        {
            // 移動石頭到另一片草皮上（蓋掉水草），再刪除。
            var pose = stone.Pose;
            pose.Contact += new Vector3(0.1f, 0f, 0f);
            pose.Yaw += 30f;
            operations.Repose(stone, pose);
            Physics.SyncTransforms();
            operations.Delete(stone);
            Physics.SyncTransforms();
            var final = Snapshot(field, hardscapeRoot);
            var steps = history.UndoCount;
            Require(steps >= 7, $"歷史紀錄數量不對（{steps} 筆）");

            while (history.Undo()) { }
            Require(history.UndoCount == 0 && history.RedoCount == steps, "全部復原後堆疊數量不對");
            var undone = Snapshot(field, hardscapeRoot);
            Require(undone == initial, $"全部復原後沒有回到初始狀態：\n{undone}\n應為\n{initial}");
            while (history.Redo()) { }
            var redone = Snapshot(field, hardscapeRoot);
            Require(redone == final, $"全部重做後沒有回到最終狀態：\n{redone}\n應為\n{final}");

            // 復原兩步後做新操作：重做堆疊清空。
            history.Undo();
            history.Undo();
            Require(history.RedoCount == 2, "復原兩步後重做堆疊應有 2 筆");
            HardscapeObject.Raycast(new Ray(new Vector3(Origin.x + 0.2f, Origin.y + 2f, Origin.z - 0.1f), Vector3.down), 3f, null,
                out var ground, out var onSubstrate, out _);
            var item = operations.PlaceHardscape(rock, ground.point, onSubstrate, 0f, Vector2.zero, 0.6f);
            Require(history.RedoCount == 0, "新的操作沒有清除重做堆疊");

            // 上限：再做 55 次旋轉，只保留最近 50 步；全部復原後停在第 5 次旋轉之後。
            var yaws = new List<float>();
            for (var i = 0; i < 55; i++)
            {
                var p = item.Pose;
                p.Yaw = i + 1f;
                operations.Repose(item, p);
                yaws.Add(item.Pose.Yaw);
            }
            Require(history.UndoCount == AquascapeHistory.DefaultCapacity, $"歷史上限應為 50 步（{history.UndoCount}）");
            while (history.Undo()) { }
            Require(Mathf.Abs(Mathf.DeltaAngle(item.Pose.Yaw, yaws[4])) < 1e-3f, $"超過上限後復原停在錯誤的狀態（yaw {item.Pose.Yaw:F1}）");
            return $"復原／重做：{steps} 步全部復原回到初始、全部重做回到最終，新操作清除重做，上限 50 步";
        }

        /// <summary>
        /// 存讀檔（AQ-72）：把筆刷驗證後的造景寫到暫存目錄，清空後讀回，所有造景物與水草逐項一致（快照比對）；
        /// 缺少的 Profile 略過並記 Warning、不中斷；版本比程式新的存檔不載入。不動到使用者的存檔。
        /// </summary>
        private static string ValidateSaveLoad(AquascapeCatalog catalog, FishSchool school, AquascapeOperations operations,
            PlantField field, Transform hardscapeRoot)
        {
            var path = System.IO.Path.Combine(Application.temporaryCachePath, "AquascapeValidation", "layout.json");
            var expected = Snapshot(field, hardscapeRoot);
            var layout = AquascapeLayout.Capture(hardscapeRoot, field);
            Require(layout.hardscape.Count > 0 && layout.plants.Count > 0, "存檔內容是空的");
            AquascapeSave.Write(path, layout);
            AquascapeSave.Write(path, layout);  // 第二次走「替換既有檔」的路徑
            Require(!System.IO.File.Exists(path + ".tmp"), "寫入後留下暫存檔");
            var bytes = new System.IO.FileInfo(path).Length;

            // 清空後讀回。
            new AquascapeLayout().Apply(catalog, school, hardscapeRoot, field);
            Require(field.Count == 0 && hardscapeRoot.childCount == 0, "清空造景失敗");
            var loaded = AquascapeSave.Read(path);
            Require(loaded != null && loaded.Apply(catalog, school, hardscapeRoot, field) == 0, "讀檔時略過了項目");
            var actual = Snapshot(field, hardscapeRoot);
            Require(actual == expected, $"讀檔後與存檔前不一致：\n{actual}\n應為\n{expected}");

            // 缺少的 Profile：略過並回報，其餘照常載入。
            var broken = AquascapeSave.Read(path);
            broken.hardscape.Add(new AquascapeLayout.HardscapeEntry { profile = "__Missing", pose = broken.hardscape[0].pose });
            broken.plantSpecies.Add("__MissingPlant");
            broken.plants.Add(new AquascapeLayout.PlantEntry { species = broken.plantSpecies.Count - 1, scale = 1f });
            // 預期的 Warning 不輸出到 Console。
            var logEnabled = Debug.unityLogger.logEnabled;
            Debug.unityLogger.logEnabled = false;
            int skipped;
            try { skipped = broken.Apply(catalog, school, hardscapeRoot, field); }
            finally { Debug.unityLogger.logEnabled = logEnabled; }
            Require(skipped == 2 && Snapshot(field, hardscapeRoot) == expected, $"缺少 Profile 時應略過 2 項（{skipped}）且其餘一致");

            // 版本比程式新：不載入。
            var future = AquascapeSave.Read(path);
            future.version = AquascapeLayout.CurrentVersion + 1;
            AquascapeSave.Write(path, future);
            Debug.unityLogger.logEnabled = false;
            AquascapeLayout rejected;
            try { rejected = AquascapeSave.Read(path); }
            finally { Debug.unityLogger.logEnabled = logEnabled; }
            Require(rejected == null, "版本較新的存檔不應載入");
            System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(path), true);
            return $"存讀檔：{layout.hardscape.Count} 件造景物、{layout.plants.Count} 株水草（{bytes / 1024f:F0} KB）讀回逐項一致，缺少 Profile 略過、較新版本不載入";
        }

        /// <summary>
        /// 附生水草（AQ-75）：莫絲刷在沉木上（刷在底砂上不種），附著資料正確；移動、旋轉、縮放沉木時莫絲跟著移動、不被當成
        /// 蓋住的水草刪除；刪除沉木時莫絲記在同一筆操作，復原後回到新的沉木上、重做再刪除；存讀檔保留附著關係。
        /// </summary>
        private static string ValidateEpiphytes(AquascapeCatalog catalog, FishSchool school, Transform parent)
        {
            var go = new GameObject("__AquascapeEpiphyte") { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(parent, false);
            var field = new GameObject("EpiphytePlants") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<PlantField>();
            field.transform.SetParent(parent, false);
            var hardscapeRoot = new GameObject("EpiphyteHardscape") { hideFlags = HideFlags.HideAndDontSave }.transform;
            hardscapeRoot.SetParent(parent, false);
            var mode = go.AddComponent<AquascapeMode>();
            var operations = go.AddComponent<AquascapeOperations>();
            operations.Configure(school, hardscapeRoot, field);
            var brush = go.AddComponent<AquascapePlantBrush>();
            brush.Configure(mode, operations, null, null);
            var records = new List<AquascapeOperation>();
            operations.Performed += records.Add;
            var history = go.AddComponent<AquascapeHistory>();
            history.Configure(mode, operations);
            history.Bind();
            mode.SetActive(true);

            PlantProfile moss = null;
            foreach (var plant in catalog.Plants) if (plant != null && plant.Epiphyte) { moss = plant; break; }
            Require(moss != null, "造景目錄中沒有附生水草（請執行 Build Aquascape Assets）");
            HardscapeProfile wood = null;
            foreach (var profile in catalog.Hardscape) if (profile.Kind == HardscapeKind.Wood) { wood = profile; break; }
            Ray Down(float x, float z) => new Ray(new Vector3(Origin.x + x, Origin.y + 2f, Origin.z + z), Vector3.down);
            HardscapeObject.Raycast(Down(0.1f, 0f), 3f, null, out var ground, out var onSubstrate, out _);
            var log = operations.PlaceHardscape(wood, ground.point, onSubstrate, 30f, Vector2.zero, 1f);
            Physics.SyncTransforms();

            // 找一條由上往下會打到沉木的射線，當作筆刷位置。
            Ray? onWood = null;
            for (var i = 0; i < 400 && onWood == null; i++)
            {
                var x = 0.1f + (i % 20 - 10) * 0.01f;
                var z = (i / 20 - 10) * 0.01f;
                if (HardscapeObject.Raycast(Down(x, z), 3f, null, out _, out _, out var hitObject) && hitObject == log) onWood = Down(x, z);
            }
            Require(onWood != null, "找不到會打到沉木的射線");
            void Dab(Ray ray)
            {
                brush.Tick(new PlacementInput { Ray = ray, PrimaryDown = true, PrimaryHeld = true });
                brush.Tick(new PlacementInput { Ray = ray, PrimaryUp = true });
            }

            mode.Select(moss);
            mode.SetBrush(0.04f, 1f);
            Dab(Down(-0.3f, -0.15f));
            Require(field.Count == 0, $"附生水草不應種在底砂上（種下 {field.Count} 株）");
            Dab(onWood.Value);
            var count = field.Count;
            Require(count >= 3, $"莫絲沒有刷在沉木上（{count} 株）");
            float MaxAttachError()
            {
                var error = 0f;
                for (var i = 0; i < field.Count; i++)
                {
                    var plant = field[i];
                    var host = FindHost(hardscapeRoot, plant.host);
                    if (host == null) return float.PositiveInfinity;
                    error = Mathf.Max(error, (host.transform.TransformPoint(plant.localPosition) - plant.position).magnitude,
                        (host.transform.TransformDirection(plant.localNormal) - plant.normal).magnitude);
                }
                return error;
            }
            for (var i = 0; i < count; i++) Require(field[i].host == log.Id, "莫絲的附著對象不是刷到的沉木");
            Require(MaxAttachError() < 1e-4f, "莫絲的世界座標與附著位置不一致");
            var painted = Snapshot(field, hardscapeRoot);

            // 移動、旋轉、縮放沉木：莫絲跟著走，不被當成蓋住的水草刪除。
            var start = field[0].position;
            var pose = log.Pose;
            pose.Contact += new Vector3(-0.12f, 0f, 0.03f);
            pose.Yaw += 50f;
            pose.Scale *= 1.2f;
            HardscapeObject.Raycast(new Ray(pose.Contact + Vector3.up * 2f, Vector3.down), 3f, log, out var moved, out var movedOnSubstrate, out _);
            pose.Contact = moved.point;
            pose.OnSubstrate = movedOnSubstrate;
            operations.Repose(log, pose);
            Physics.SyncTransforms();
            Require(field.Count == count, $"移動沉木後莫絲數量改變（{field.Count} / {count}）");
            Require((field[0].position - start).magnitude > 0.05f && MaxAttachError() < 1e-4f, "移動沉木時莫絲沒有跟著移動");
            var reposed = Snapshot(field, hardscapeRoot);

            // 刪除沉木：莫絲一起刪除，記在同一筆操作。
            operations.Delete(log);
            Physics.SyncTransforms();
            var delete = records[records.Count - 1];
            Require(field.Count == 0 && delete.Kind == AquascapeOperationKind.DeleteHardscape && delete.RemovedPlants.Length == count,
                $"刪除沉木時莫絲沒有一起刪除（剩 {field.Count} 株、紀錄 {delete.RemovedPlants.Length} 株）");

            // 復原刪除：沉木重建、莫絲回到新沉木上；再復原移動：回到刷完時的狀態。
            history.Undo();
            Require(field.Count == count && MaxAttachError() < 1e-4f && Snapshot(field, hardscapeRoot) == reposed, "復原刪除後莫絲沒有回到沉木上");
            history.Undo();
            Require(Snapshot(field, hardscapeRoot) == painted, "復原移動後莫絲沒有回到原位");
            history.Undo();
            Require(field.Count == 0, "復原筆刷後莫絲沒有移除");
            while (history.Redo()) { }
            Require(field.Count == 0 && hardscapeRoot.childCount == 0, "全部重做後沉木與莫絲應已刪除");
            history.Undo();
            Require(Snapshot(field, hardscapeRoot) == reposed, "重做後再復原刪除，莫絲沒有回到沉木上");

            // 存讀檔：附著關係與位置逐項一致。
            var expected = Snapshot(field, hardscapeRoot);
            var layout = AquascapeLayout.Capture(hardscapeRoot, field);
            new AquascapeLayout().Apply(catalog, school, hardscapeRoot, field);
            Require(field.Count == 0, "清空造景失敗");
            var skipped = layout.Apply(catalog, school, hardscapeRoot, field);
            var loaded = Snapshot(field, hardscapeRoot);
            Require(skipped == 0 && loaded == expected, $"讀檔後附生水草不一致：\n{loaded}\n應為\n{expected}");
            mode.SetActive(false);
            return $"附生水草：莫絲只種在沉木上（{count} 株），移動／旋轉／縮放時跟著沉木、刪除時一起刪除並可復原，存讀檔保留附著關係";
        }

        private static HardscapeObject FindHost(Transform hardscapeRoot, int id)
        {
            foreach (Transform child in hardscapeRoot)
            {
                var item = child.GetComponent<HardscapeObject>();
                if (item != null && item.Id == id && child.gameObject.activeSelf) return item;
            }
            return null;
        }

        /// <summary>水草與造景物的排序快照，用於比對復原與重做的結果。</summary>
        /// <summary>
        /// 造景庫存（AQ-109）：沒買時調色盤是空的、不能放；買 2 件青龍石後調色盤只有青龍石的造形、剩 2；
        /// 放 2 件後第三件被拒（只通知一次）、刪除一件又能放、復原與重做後剩餘數量跟著缸中的實際數量；
        /// 水草一份 10 株，種滿後拒絕、擦掉後可再種；缸中原有的造景計入擁有數；拿掉庫存後回到全部可用。
        /// </summary>
        private static string ValidateStock(AquascapeCatalog catalog, FishSchool school, Transform parent)
        {
            var shopCatalog = AssetDatabase.LoadAssetAtPath<Aquarium.Shop.ShopCatalog>(BuildShopCatalog.CatalogPath);
            var economy = AssetDatabase.LoadAssetAtPath<Aquarium.Shop.EconomySettings>(BuildShopCatalog.EconomyPath);
            Require(shopCatalog != null && economy != null, "請先執行 Build Shop Catalog");
            shopCatalog.TryGet("hardscape.seiryu_stone", out var stone);
            shopCatalog.TryGet("hardscape.spider_wood", out var wood);
            shopCatalog.TryGet("plant.rotala", out var rotala);
            Require(stone != null && wood != null && rotala != null, "商店目錄缺少青龍石、杜鵑根或紅蝴蝶");

            var go = new GameObject("__AquascapeStock") { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(parent, false);
            var fieldObject = new GameObject("Plants") { hideFlags = HideFlags.HideAndDontSave };
            fieldObject.transform.SetParent(parent, false);
            var field = fieldObject.AddComponent<PlantField>();
            var hardscapeRoot = new GameObject("StockHardscape") { hideFlags = HideFlags.HideAndDontSave }.transform;
            hardscapeRoot.SetParent(parent, false);
            var mode = go.AddComponent<AquascapeMode>();
            mode.Configure(null, catalog, null);
            var operations = go.AddComponent<AquascapeOperations>();
            operations.Configure(school, hardscapeRoot, field);
            var history = go.AddComponent<AquascapeHistory>();
            history.Configure(mode, operations);
            history.Bind();
            var depleted = new List<ScriptableObject>();
            operations.StockDepleted += depleted.Add;
            var fullPalette = mode.PaletteProfiles().Count;

            // 缸中原有一件杜鵑根（例如示範造景）：接上庫存後計入擁有數。
            var existing = operations.PlaceHardscape(wood.HardscapeVariants[0], Origin + new Vector3(0.3f, 0f, 0.1f), true, 0f, Vector2.zero, 1f);
            var game = go.AddComponent<Aquarium.Shop.AquariumGame>();
            game.Configure(shopCatalog, economy);
            var stock = go.AddComponent<Aquarium.Shop.AquascapeStock>();
            stock.Configure(game, mode, operations);
            stock.Bind();
            stock.SyncPlaced();
            Require(game.Inventory.Count(wood.Id) == 1 && stock.Available(wood.HardscapeVariants[0]) == 0, "缸中原有的杜鵑根沒有計入擁有數");
            var palette = mode.PaletteProfiles();
            Require(palette.Count == wood.HardscapeVariants.Length && palette.TrueForAll(p => p is HardscapeProfile h && h.Kind == HardscapeKind.Wood),
                $"只擁有杜鵑根時調色盤應只有杜鵑根的造形（{palette.Count} 項）");
            operations.Delete(existing);
            history.Clear();

            // 還沒買青龍石：不能放。
            var rock = stone.HardscapeVariants[0];
            Require(operations.PlaceHardscape(rock, Origin, true, 0f, Vector2.zero, 1f) == null, "沒買青龍石卻能放置");

            // 買 2 件：調色盤出現青龍石的所有造形、剩 2（造形共用數量）。
            for (var i = 0; i < 2; i++) Require(game.Purchase(stone).Succeeded, "青龍石購買失敗");
            palette = mode.PaletteProfiles();
            Require(palette.Contains(rock) && palette.Contains(stone.HardscapeVariants[stone.HardscapeVariants.Length - 1]), "買了青龍石，調色盤卻沒有青龍石");
            Require(stock.Available(rock) == 2 && stock.Available(stone.HardscapeVariants[1]) == 2, "青龍石的造形應共用 2 件");

            // 放 2 件後第三件被拒，只通知一次。
            var a = operations.PlaceHardscape(rock, Origin + new Vector3(-0.25f, 0f, -0.1f), true, 0f, Vector2.zero, 1f);
            var b = operations.PlaceHardscape(stone.HardscapeVariants[1], Origin + new Vector3(0f, 0f, 0.1f), true, 0f, Vector2.zero, 1f);
            Require(a != null && b != null && stock.Available(rock) == 0, "兩件青龍石應都能放，放完剩 0");
            depleted.Clear();
            Require(operations.PlaceHardscape(rock, Origin + new Vector3(0.25f, 0f, -0.1f), true, 0f, Vector2.zero, 1f) == null, "用完後仍能放置");
            Require(operations.PlaceHardscape(rock, Origin + new Vector3(0.25f, 0f, -0.1f), true, 0f, Vector2.zero, 1f) == null, "用完後仍能放置");
            Require(depleted.Count == 1 && depleted[0] == rock, $"用完的通知應只有一次（{depleted.Count} 次）");

            // 刪除一件又能放；復原刪除後剩 0，重做後又剩 1。
            operations.Delete(a);
            Require(stock.Available(rock) == 1, "刪除後應歸還一件");
            Require(history.Undo() && stock.Available(rock) == 0, "復原刪除後應剩 0");
            Require(history.Redo() && stock.Available(rock) == 1, "重做刪除後應剩 1");
            var c = operations.PlaceHardscape(rock, Origin + new Vector3(0.25f, 0f, -0.1f), true, 0f, Vector2.zero, 1f);
            Require(c != null && stock.Available(rock) == 0, "歸還後應能再放一件");

            // 水草：一份 10 株，第 11 株被拒；擦掉 3 株後可再種 3 株。
            Require(game.Purchase(rotala).Succeeded, "紅蝴蝶購買失敗");
            Require(mode.PaletteProfiles().Contains(rotala.Plant), "買了紅蝴蝶，調色盤卻沒有");
            var planted = new List<int>();
            for (var i = 0; i < 14; i++)
            {
                var index = operations.AddPlant(rotala.Plant, 0, Origin + new Vector3(-0.35f + i * 0.03f, 0f, -0.18f), 0f, 1f, 0f);
                if (index >= 0) planted.Add(index);
            }
            Require(planted.Count == rotala.QuantityPerPurchase && stock.Available(rotala.Plant) == 0, $"一份紅蝴蝶應種 {rotala.QuantityPerPurchase} 株（實際 {planted.Count}）");
            operations.RemovePlants(new List<int> { 0, 1, 2 });
            Require(stock.Available(rotala.Plant) == 3, "擦掉 3 株後應可再種 3 株");

            // 拿掉庫存：回到全部可用（驗收場景）。
            stock.enabled = false;
            mode.SetStock(null);
            operations.Stock = null;
            Require(mode.PaletteProfiles().Count == fullPalette, "拿掉庫存後調色盤應回到全部項目");
            Require(operations.PlaceHardscape(rock, Origin + new Vector3(0.35f, 0f, 0.15f), true, 0f, Vector2.zero, 1f) != null, "拿掉庫存後應不受限制");

            for (var i = hardscapeRoot.childCount - 1; i >= 0; i--) Object.DestroyImmediate(hardscapeRoot.GetChild(i).gameObject);
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(fieldObject);
            Object.DestroyImmediate(hardscapeRoot.gameObject);
            return $"沒買時不能放、調色盤只列擁有的項目；青龍石 {stone.HardscapeVariants.Length} 種造形共用 2 件，第三件被拒（通知一次），刪除、復原、重做後剩餘數量正確；" +
                   $"紅蝴蝶一份 {rotala.QuantityPerPurchase} 株、擦掉後可再種；缸中原有的杜鵑根計入擁有數；拿掉庫存後回到全部 {fullPalette} 項可用";
        }

        private static string Snapshot(PlantField field, Transform hardscapeRoot)
        {
            var lines = new List<string>();
            for (var i = 0; i < field.Count; i++)
            {
                var plant = field[i];
                lines.Add($"P {plant.species} {plant.variant} {plant.position.x:F5} {plant.position.y:F5} {plant.position.z:F5} {plant.yaw:F3} {plant.scale:F4} {plant.tint:F4}" +
                          $" {plant.host} {plant.localPosition.x:F5} {plant.localPosition.y:F5} {plant.localPosition.z:F5} {plant.normal.x:F3} {plant.normal.y:F3} {plant.normal.z:F3}");
            }
            foreach (Transform child in hardscapeRoot)
            {
                var item = child.GetComponent<HardscapeObject>();
                if (item == null) continue;
                var pose = item.Pose;
                lines.Add($"H {item.Id} {item.Profile.name} {pose.Contact.x:F5} {pose.Contact.y:F5} {pose.Contact.z:F5} {pose.OnSubstrate} {pose.Yaw:F3} {pose.Tilt.x:F3} {pose.Tilt.y:F3} {pose.Scale:F4} " +
                          $"{child.position.x:F5} {child.position.y:F5} {child.position.z:F5}");
            }
            lines.Sort(string.CompareOrdinal);
            return string.Join("\n", lines);
        }

        private static Vector3 FirstOf(PlantField field, PlantProfile profile)
        {
            for (var i = 0; i < field.Count; i++)
                if (field.Species[field[i].species] == profile) return field[i].position;
            throw new InvalidOperationException("[AQ-69] 找不到指定物種的水草");
        }

        /// <summary>所有水草兩兩距離除以要求間距（兩者最小間距的平均）的最小值。</summary>
        private static float MinSpacingRatio(PlantField field)
        {
            var min = float.PositiveInfinity;
            for (var i = 0; i < field.Count; i++)
            for (var j = i + 1; j < field.Count; j++)
            {
                var a = field[i];
                var b = field[j];
                var required = (field.Species[a.species].MinSpacing + field.Species[b.species].MinSpacing) * 0.5f;
                var dx = a.position.x - b.position.x;
                var dz = a.position.z - b.position.z;
                min = Mathf.Min(min, Mathf.Sqrt(dx * dx + dz * dz) / required);
            }
            return min;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-64] " + message);
        }
    }
}

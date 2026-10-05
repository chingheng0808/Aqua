using System.Collections.Generic;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Recognition;
using Aquarium.Shop;
using Aquarium.Tank;
using UnityEngine;

namespace Aquarium.Reconstruction
{
    /// <summary>一條魚的起始位置（世界座標）。</summary>
    public struct SceneFishSpawn
    {
        public FishProfile Profile;
        public string CatalogId;
        public Vector3 Position;
        public Quaternion Rotation;
        public int Seed;
    }

    /// <summary>
    /// 建構結果（AQ-157）：純資料，不修改場景。造景與水草是可直接交給 <see cref="AquascapeLayout.Apply"/> 的佈局，
    /// 魚是 FishSpawner 的起始位置清單，底床是高度場參數；AQ-159 的預覽與套用使用這份結果。
    /// </summary>
    public sealed class SceneBuildResult
    {
        public AquariumSceneDescription Description;
        /// <summary>缸底玻璃上緣的中心（世界座標），所有位置以此為原點。</summary>
        public Vector3 BottomCenter;
        public Vector3 InnerSizeM;
        public SubstrateProfile Substrate;
        public float SubstrateFront;
        public float SubstrateBack;
        /// <summary>場景描述的底床是線性坡（指數 1、沒有起伏）。</summary>
        public const float SubstrateExponent = 1f;
        public AquascapeLayout Layout;
        /// <summary>與 Layout.hardscape 對應的素材（水質的沉木量等使用）。</summary>
        public List<HardscapeProfile> HardscapeProfiles = new List<HardscapeProfile>();
        public List<SceneFishSpawn> Fish = new List<SceneFishSpawn>();
        public SceneValidationReport Report;

        /// <summary>底床表面的世界高度。</summary>
        public float SurfaceY(Vector3 world) =>
            BottomCenter.y + SubstrateHeightfield.SurfaceHeight(SubstrateFront, SubstrateBack, SubstrateExponent, Z01(world.z));

        public float Z01(float worldZ) => (worldZ - BottomCenter.z) / InnerSizeM.z + 0.5f;
    }

    /// <summary>
    /// 場景描述的確定性建構（AQ-157）：正規化座標換算成世界座標、造景與水草貼合底床（附生水草貼合宿主）、
    /// 越界推回、造景物的碰撞分離、魚在活動區域內以 seed 決定起始位置。同一份描述（含 seed）與原點一定產生相同結果。
    ///
    /// 只做會改變位置的建構規則，數值合理性由 <see cref="SceneDescriptionValidator"/> 先檢查；
    /// 建構時的調整（推回、分離、數量上限）以警告附加到同一份報告。
    /// </summary>
    public static class SceneBuilder
    {
        // 建構時的警告代碼
        public const string PushedBack = "PUSHED_BACK";
        public const string Separated = "SEPARATED";
        public const string PlantsMoved = "PLANTS_MOVED";
        public const string FishLimited = "FISH_LIMITED";

        /// <summary>造景物與玻璃之間保留的距離（公尺）。</summary>
        public const float WallMargin = 0.005f;
        /// <summary>造景物可以互相交疊的比例（以較小者的水平尺寸計）：石組常常互相靠著，完全不重疊反而不自然。</summary>
        public const float AllowedOverlap = 0.2f;
        private const int SeparationIterations = 16;
        private const float MovedReportThreshold = 0.001f;

        private struct Footprint
        {
            public int Index;
            public Vector2 Center;   // 世界 XZ
            public Vector2 Half;     // 旋轉後的軸對齊半寬
            public Vector2 Offset;   // 網格中心相對接觸點的位移（旋轉、縮放後）
        }

        public static SceneBuildResult Build(AquariumSceneDescription scene, RecognitionCatalog catalog, ShopCatalog shop,
            Vector3 bottomCenter, SceneValidationReport report = null)
        {
            report ??= new SceneValidationReport();
            var size = scene.tank.innerSizeM;
            var result = new SceneBuildResult
            {
                Description = scene,
                BottomCenter = bottomCenter,
                InnerSizeM = size,
                Substrate = catalog.ResolveProfile<SubstrateProfile>(scene.substrate.catalogId),
                SubstrateFront = scene.substrate.frontDepthM,
                SubstrateBack = scene.substrate.backDepthM,
                Layout = new AquascapeLayout(),
                Report = report,
            };

            var hosts = BuildHardscape(scene, catalog, result, report);
            BuildPlants(scene, catalog, result, hosts, report);
            BuildFish(scene, catalog, shop, result, hosts, report);
            return result;
        }

        /// <summary>正規化座標 → 世界座標（y 為缸內高度比例）。</summary>
        public static Vector3 ToWorld(SceneBuildResult result, Vector3 p01)
        {
            var size = result.InnerSizeM;
            return result.BottomCenter + new Vector3((p01.x - 0.5f) * size.x, p01.y * size.y, (p01.z - 0.5f) * size.z);
        }

        // ------------------------------------------------------------------
        // 造景物
        // ------------------------------------------------------------------

        private sealed class PlacedHost
        {
            public int Id;
            public HardscapeProfile Profile;
            public HardscapePose Pose;
            public Footprint Footprint;
            public Matrix4x4 LocalToWorld;
        }

        private static Dictionary<int, PlacedHost> BuildHardscape(AquariumSceneDescription scene, RecognitionCatalog catalog,
            SceneBuildResult result, SceneValidationReport report)
        {
            var size = result.InnerSizeM;
            var placed = new List<PlacedHost>();
            var requested = new List<Vector2>();
            for (var i = 0; i < scene.hardscape.Count; i++)
            {
                var item = scene.hardscape[i];
                if (!catalog.TryResolve(item.catalogId, out var entry, out _) || entry.profiles.Length == 0) continue;
                var profile = entry.profiles[scene.HardscapeVariantIndex(item, entry.profiles.Length)] as HardscapeProfile;
                if (profile == null || profile.Mesh == null) continue;
                var scale = Mathf.Clamp(item.sizeScale, profile.ScaleRange.x, profile.ScaleRange.y);
                var tilt = new Vector2(Mathf.Clamp(item.rotationDeg.x, -profile.MaxTilt, profile.MaxTilt), Mathf.Clamp(item.rotationDeg.z, -profile.MaxTilt, profile.MaxTilt));
                var rotation = Quaternion.Euler(tilt.x, item.rotationDeg.y, tilt.y);
                var world = ToWorld(result, new Vector3(item.position01.x, 0f, item.position01.z));
                var footprint = MeasureFootprint(profile.Mesh.bounds, rotation, scale);
                footprint.Index = i;
                footprint.Center = new Vector2(world.x, world.z) + footprint.Offset;
                placed.Add(new PlacedHost
                {
                    Id = item.id,
                    Profile = profile,
                    Pose = new HardscapePose(Vector3.zero, true, item.rotationDeg.y, tilt, scale),
                    Footprint = footprint,
                });
                requested.Add(footprint.Center);
            }

            // 先推回缸內，再依 id 順序做碰撞分離（每輪之後再推回，分離不會把物件推出缸外）。
            placed.Sort((a, b) => a.Id.CompareTo(b.Id));
            for (var i = 0; i < placed.Count; i++) placed[i].Footprint = ClampInside(placed[i].Footprint, result);
            var separation = scene.CreateRandom(157);
            for (var iteration = 0; iteration < SeparationIterations; iteration++)
            {
                var moved = false;
                for (var a = 0; a < placed.Count; a++)
                for (var b = a + 1; b < placed.Count; b++)
                {
                    var fa = placed[a].Footprint;
                    var fb = placed[b].Footprint;
                    var delta = fb.Center - fa.Center;
                    var overlap = fa.Half + fb.Half - new Vector2(Mathf.Abs(delta.x), Mathf.Abs(delta.y));
                    var allowed = AllowedOverlap * 2f * Mathf.Min(Mathf.Min(fa.Half.x, fa.Half.y), Mathf.Min(fb.Half.x, fb.Half.y));
                    if (overlap.x <= allowed || overlap.y <= allowed) continue;
                    // 沿穿透較淺的軸分開，id 較大的物件移動（較早的物件是照片中的主體，位置較可信）。
                    var push = Vector2.zero;
                    if (overlap.x - allowed < overlap.y - allowed)
                        push.x = (overlap.x - allowed) * Sign(delta.x, separation);
                    else
                        push.y = (overlap.y - allowed) * Sign(delta.y, separation);
                    fb.Center += push;
                    placed[b].Footprint = ClampInside(fb, result);
                    // 推回缸內後仍重疊（被牆擋住）時，換移動另一個。
                    if ((placed[b].Footprint.Center - fb.Center).sqrMagnitude > 1e-10f)
                    {
                        fa.Center -= push;
                        placed[a].Footprint = ClampInside(fa, result);
                    }
                    moved = true;
                }
                if (!moved) break;
            }

            var hosts = new Dictionary<int, PlacedHost>();
            foreach (var host in placed)
            {
                var item = scene.hardscape[host.Footprint.Index];
                var path = $"hardscape[{host.Footprint.Index}]";
                var start = requested[placed.IndexOf(host)];
                var clampedStart = ClampInside(new Footprint { Center = start, Half = host.Footprint.Half }, result).Center;
                if ((clampedStart - start).magnitude > MovedReportThreshold)
                    report.Warning(PushedBack, path, $"超出缸內，已往內移動 {(clampedStart - start).magnitude * 100f:F1} cm");
                if ((host.Footprint.Center - clampedStart).magnitude > MovedReportThreshold)
                    report.Warning(Separated, path, $"與其他造景物重疊，已移開 {(host.Footprint.Center - clampedStart).magnitude * 100f:F1} cm");

                var contactXZ = host.Footprint.Center - host.Footprint.Offset;
                var contact = new Vector3(contactXZ.x, 0f, contactXZ.y);
                contact.y = result.SurfaceY(contact);
                host.Pose = new HardscapePose(contact, true, host.Pose.Yaw, host.Pose.Tilt, host.Pose.Scale);
                // 與 HardscapeObject.Place 相同：底部中心對齊接觸點後沉入埋入比例。
                var height = host.Profile.Mesh.bounds.size.y * host.Pose.Scale;
                var position = contact - Vector3.up * (host.Profile.BuryFraction * height);
                host.LocalToWorld = Matrix4x4.TRS(position, Quaternion.Euler(host.Pose.Tilt.x, host.Pose.Yaw, host.Pose.Tilt.y), Vector3.one * host.Pose.Scale);
                result.Layout.hardscape.Add(new AquascapeLayout.HardscapeEntry { profile = host.Profile.name, pose = host.Pose, id = item.id });
                result.HardscapeProfiles.Add(host.Profile);
                hosts[item.id] = host;
            }
            return hosts;
        }

        private static float Sign(float value, System.Random random) =>
            Mathf.Abs(value) > 1e-6f ? Mathf.Sign(value) : (random.Next(2) == 0 ? -1f : 1f);

        /// <summary>旋轉、縮放後的網格包圍盒投影到 XZ 的軸對齊範圍。</summary>
        private static Footprint MeasureFootprint(Bounds bounds, Quaternion rotation, float scale)
        {
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            for (var corner = 0; corner < 8; corner++)
            {
                var local = bounds.center + Vector3.Scale(bounds.extents, new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                var world = rotation * (local * scale);
                min = Vector2.Min(min, new Vector2(world.x, world.z));
                max = Vector2.Max(max, new Vector2(world.x, world.z));
            }
            return new Footprint { Half = (max - min) * 0.5f, Offset = (max + min) * 0.5f };
        }

        private static Footprint ClampInside(Footprint footprint, SceneBuildResult result)
        {
            var size = result.InnerSizeM;
            var min = new Vector2(result.BottomCenter.x - size.x * 0.5f, result.BottomCenter.z - size.z * 0.5f) + Vector2.one * WallMargin + footprint.Half;
            var max = new Vector2(result.BottomCenter.x + size.x * 0.5f, result.BottomCenter.z + size.z * 0.5f) - Vector2.one * WallMargin - footprint.Half;
            var center = footprint.Center;
            center.x = min.x <= max.x ? Mathf.Clamp(center.x, min.x, max.x) : result.BottomCenter.x;
            center.y = min.y <= max.y ? Mathf.Clamp(center.y, min.y, max.y) : result.BottomCenter.z;
            footprint.Center = center;
            return footprint;
        }

        // ------------------------------------------------------------------
        // 水草
        // ------------------------------------------------------------------

        private static void BuildPlants(AquariumSceneDescription scene, RecognitionCatalog catalog, SceneBuildResult result,
            Dictionary<int, PlacedHost> hosts, SceneValidationReport report)
        {
            var layout = result.Layout;
            var speciesIndex = new Dictionary<string, int>();
            var movedOutOf = new Dictionary<int, int>();
            var size = result.InnerSizeM;
            for (var i = 0; i < scene.plants.Count; i++)
            {
                var item = scene.plants[i];
                if (!catalog.TryResolve(item.catalogId, out var entry, out _) || entry.profiles.Length == 0) continue;
                if (!(entry.profiles[0] is PlantProfile profile)) continue;
                if (!speciesIndex.TryGetValue(profile.name, out var species))
                {
                    species = layout.plantSpecies.Count;
                    speciesIndex[profile.name] = species;
                    layout.plantSpecies.Add(profile.name);
                }
                var random = scene.CreateRandom(10007 + i);
                var plant = new AquascapeLayout.PlantEntry
                {
                    species = species,
                    variant = profile.VariantCount > 0 ? item.variant % profile.VariantCount : 0,
                    yaw = item.yawDeg,
                    scale = Mathf.Clamp(item.scale, profile.ScaleRange.x * 0.5f, profile.ScaleRange.y * 1.5f),
                    tint = (float)random.NextDouble(),
                };
                var requested = ToWorld(result, item.position01);

                if (item.hostId.HasValue && hosts.TryGetValue(item.hostId.Value, out var host))
                {
                    // 附生：貼在宿主網格上離指定位置最近的點（宿主的網格空間）。
                    var local = host.LocalToWorld.inverse.MultiplyPoint3x4(requested);
                    ClosestPointOnMesh(host.Profile.Mesh, local, out var point, out var normal);
                    plant.host = item.hostId.Value;
                    plant.localPosition = point;
                    plant.localNormal = normal;
                    plant.position = host.LocalToWorld.MultiplyPoint3x4(point);
                    layout.plants.Add(plant);
                    continue;
                }

                // 種在底床：推回缸內，並移出造景物的範圍。
                var margin = Mathf.Max(WallMargin, profile.MinSpacing * 0.5f);
                var xz = new Vector2(requested.x, requested.z);
                var clamped = new Vector2(
                    Mathf.Clamp(xz.x, result.BottomCenter.x - size.x * 0.5f + margin, result.BottomCenter.x + size.x * 0.5f - margin),
                    Mathf.Clamp(xz.y, result.BottomCenter.z - size.z * 0.5f + margin, result.BottomCenter.z + size.z * 0.5f - margin));
                if ((clamped - xz).magnitude > MovedReportThreshold)
                    report.Warning(PushedBack, $"plants[{i}]", $"超出缸內，已往內移動 {(clamped - xz).magnitude * 100f:F1} cm");
                foreach (var pair in hosts)
                {
                    var f = pair.Value.Footprint;
                    // 造景物底部（包圍盒範圍內縮）不能種草；邊緣保留一些，讓草叢自然地靠著石頭。
                    var half = f.Half * 0.8f;
                    var d = clamped - f.Center;
                    if (Mathf.Abs(d.x) >= half.x || Mathf.Abs(d.y) >= half.y) continue;
                    var px = half.x - Mathf.Abs(d.x);
                    var pz = half.y - Mathf.Abs(d.y);
                    if (px < pz) clamped.x = f.Center.x + (d.x >= 0f ? half.x : -half.x);
                    else clamped.y = f.Center.y + (d.y >= 0f ? half.y : -half.y);
                    movedOutOf.TryGetValue(pair.Key, out var count);
                    movedOutOf[pair.Key] = count + 1;
                }
                var position = new Vector3(clamped.x, 0f, clamped.y);
                position.y = result.SurfaceY(position);
                plant.position = position;
                layout.plants.Add(plant);
            }
            foreach (var pair in movedOutOf)
                report.Warning(PlantsMoved, $"hardscape(id {pair.Key})", $"{pair.Value} 株水草在造景物底下，已移到旁邊");
        }

        /// <summary>網格上離 point 最近的點與該三角形的法線（網格空間）；法線朝下時改用朝上的方向，水草不會長在物件底面。</summary>
        private static void ClosestPointOnMesh(Mesh mesh, Vector3 point, out Vector3 closest, out Vector3 normal)
        {
            var vertices = mesh.vertices;
            var triangles = mesh.triangles;
            var best = float.MaxValue;
            closest = point;
            normal = Vector3.up;
            for (var t = 0; t < triangles.Length; t += 3)
            {
                var a = vertices[triangles[t]];
                var b = vertices[triangles[t + 1]];
                var c = vertices[triangles[t + 2]];
                var n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < 1e-14f) continue;
                n.Normalize();
                // 只考慮朝上或朝側面的面（水草不長在底面）。
                if (n.y < -0.2f) continue;
                var q = ClosestPointOnTriangle(point, a, b, c);
                var distance = (q - point).sqrMagnitude;
                if (distance < best)
                {
                    best = distance;
                    closest = q;
                    normal = n;
                }
            }
        }

        private static Vector3 ClosestPointOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            // Ericson, Real-Time Collision Detection 5.1.5
            var ab = b - a;
            var ac = c - a;
            var ap = p - a;
            var d1 = Vector3.Dot(ab, ap);
            var d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return a;
            var bp = p - b;
            var d3 = Vector3.Dot(ab, bp);
            var d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return b;
            var vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + ab * (d1 / (d1 - d3));
            var cp = p - c;
            var d5 = Vector3.Dot(ab, cp);
            var d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return c;
            var vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + ac * (d2 / (d2 - d6));
            var va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
            var denominator = 1f / (va + vb + vc);
            return a + ab * (vb * denominator) + ac * (vc * denominator);
        }

        // ------------------------------------------------------------------
        // 魚
        // ------------------------------------------------------------------

        private static void BuildFish(AquariumSceneDescription scene, RecognitionCatalog catalog, ShopCatalog shop,
            SceneBuildResult result, Dictionary<int, PlacedHost> hosts, SceneValidationReport report)
        {
            var size = result.InnerSizeM;
            var totals = new Dictionary<FishProfile, int>();
            for (var g = 0; g < scene.fish.Count; g++)
            {
                var group = scene.fish[g];
                if (!catalog.TryResolve(group.catalogId, out var entry, out _) || entry.profiles.Length == 0) continue;
                if (!(entry.profiles[0] is FishProfile profile)) continue;
                var count = Mathf.Max(0, group.count);
                totals.TryGetValue(profile, out var already);
                if (shop != null && shop.TryGet(entry.catalogId, out var product) && product.MaxOwned > 0 && already + count > product.MaxOwned)
                {
                    var allowed = Mathf.Max(0, product.MaxOwned - already);
                    report.Warning(FishLimited, $"fish[{g}].count", $"只放入 {allowed} 條（遊戲上限 {product.MaxOwned}）");
                    count = allowed;
                }
                totals[profile] = already + count;

                var random = scene.CreateRandom(20011 + g);
                var waterTop = size.y * scene.tank.waterLevel01;
                var bodyMargin = Mathf.Max(0.01f, profile.BodyLength);
                for (var i = 0; i < count; i++)
                {
                    var position = Vector3.zero;
                    for (var attempt = 0; attempt < 24; attempt++)
                    {
                        var p01 = group.spawnCenter01 + Vector3.Scale(group.spawnSize01,
                            new Vector3((float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f));
                        position = ToWorld(result, new Vector3(Mathf.Clamp01(p01.x), Mathf.Clamp01(p01.y), Mathf.Clamp01(p01.z)));
                        // 水平：離玻璃至少一個體長；垂直：底床之上、水面之下。
                        position.x = Mathf.Clamp(position.x, result.BottomCenter.x - size.x * 0.5f + bodyMargin, result.BottomCenter.x + size.x * 0.5f - bodyMargin);
                        position.z = Mathf.Clamp(position.z, result.BottomCenter.z - size.z * 0.5f + bodyMargin, result.BottomCenter.z + size.z * 0.5f - bodyMargin);
                        var floor = result.SurfaceY(position) + bodyMargin * 0.5f;
                        var ceiling = result.BottomCenter.y + waterTop - bodyMargin;
                        position.y = Mathf.Clamp(position.y, floor, Mathf.Max(floor, ceiling));
                        if (!InsideHardscape(position, hosts)) break;
                    }
                    result.Fish.Add(new SceneFishSpawn
                    {
                        Profile = profile,
                        CatalogId = entry.catalogId,
                        Position = position,
                        Rotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f),
                        Seed = random.Next(1, int.MaxValue),
                    });
                }
            }
        }

        private static bool InsideHardscape(Vector3 position, Dictionary<int, PlacedHost> hosts)
        {
            foreach (var host in hosts.Values)
            {
                var local = host.LocalToWorld.inverse.MultiplyPoint3x4(position);
                var bounds = host.Profile.Mesh.bounds;
                bounds.Expand(0.01f / Mathf.Max(0.1f, host.Pose.Scale));
                if (bounds.Contains(local)) return true;
            }
            return false;
        }
    }
}

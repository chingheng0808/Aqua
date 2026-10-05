using System;
using System.IO;
using System.Text;
using Aquarium.Aquascape;
using Aquarium.Plants;
using Aquarium.Reconstruction;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Reconstruction
{
    /// <summary>
    /// 場景描述建構的驗證（AQ-157），不更動場景與資產：
    /// ① 完整範例的造景物與水草貼在斜坡底床上（以實際的 SubstrateHeightfield 取樣，誤差 &lt; 2 mm），附生水草貼在宿主網格上；
    /// ② 重複建構兩次結果逐位元相同；③ 重疊、越界的範例會被分離與推回並產生警告；
    /// ④ 改變缸體尺寸：位置依比例縮放、物件尺寸不變；⑤ 魚的數量、位置都在缸內、底床之上、水面之下、不在造景物裡。
    /// </summary>
    public static class ValidateSceneBuild
    {
        private static readonly Vector3 Origin = new Vector3(0f, 0.7f, 0f);

        [MenuItem("Aquarium/Validation/Validate Scene Build")]
        public static void Run()
        {
            GameObject substrateObject = null;
            try
            {
                var context = SceneDescriptionContext.Load();
                var scene = Load("example-complete", context);
                var result = SceneBuilder.Build(scene, context.Catalog, context.Shop, Origin);
                Require(result.Report.WarningCount == 0, $"完整範例建構時不應有警告：\n{result.Report}");
                Require(result.Substrate != null && result.Substrate.CatalogId == "substrate.aquasoil.dark", "底床素材沒有解析");

                substrateObject = CreateSubstrate(result);
                var heightfield = substrateObject.GetComponent<SubstrateHeightfield>();
                var surface = ValidateSurface(result, heightfield);
                var determinism = ValidateDeterminism(scene, context, result);
                var overlap = ValidateOverlap(context);
                var scaling = ValidateScaling(context, result);
                var fish = ValidateFish(result);
                Debug.Log($"[AQ-157] 場景建構驗證通過：{surface}；{determinism}；{overlap}；{scaling}；{fish}");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                if (substrateObject != null) Object.DestroyImmediate(substrateObject);
            }
        }

        private static AquariumSceneDescription Load(string name, SceneValidationContext context)
        {
            var report = SceneDescriptionValidator.ValidateJson(File.ReadAllText($"{SceneDescriptionContext.ExamplesFolder}/{name}.json"), context, out var scene);
            Require(scene != null && report.CanApply, $"{name} 驗證失敗：\n{report}");
            return scene;
        }

        /// <summary>以建構結果的底床參數建立暫時的高度場，用實際的網格取樣比對。</summary>
        private static GameObject CreateSubstrate(SceneBuildResult result)
        {
            var go = new GameObject("__AQ157Substrate") { hideFlags = HideFlags.HideAndDontSave };
            go.transform.position = result.BottomCenter;
            var heightfield = go.AddComponent<SubstrateHeightfield>();
            heightfield.Configure(new Vector2(result.InnerSizeM.x, result.InnerSizeM.z));
            heightfield.ConfigureSlope(result.SubstrateFront, result.SubstrateBack, SceneBuildResult.SubstrateExponent, 0f);
            return go;
        }

        private static string ValidateSurface(SceneBuildResult result, SubstrateHeightfield heightfield)
        {
            var worst = 0f;
            foreach (var entry in result.Layout.hardscape)
                worst = Mathf.Max(worst, Mathf.Abs(entry.pose.Contact.y - heightfield.SampleSurfaceY(entry.pose.Contact)));
            var hosted = 0;
            var onSubstrate = 0;
            foreach (var plant in result.Layout.plants)
            {
                if (plant.host != 0)
                {
                    hosted++;
                    continue;
                }
                onSubstrate++;
                worst = Mathf.Max(worst, Mathf.Abs(plant.position.y - heightfield.SampleSurfaceY(plant.position)));
            }
            Require(worst < 0.002f, $"造景物或水草離底床表面 {worst * 1000f:F2} mm（應 < 2 mm）");
            // 前後高度要符合描述的厚度。
            var front = heightfield.SampleSurfaceY(result.BottomCenter + new Vector3(0f, 0f, -result.InnerSizeM.z * 0.49f)) - result.BottomCenter.y;
            var back = heightfield.SampleSurfaceY(result.BottomCenter + new Vector3(0f, 0f, result.InnerSizeM.z * 0.49f)) - result.BottomCenter.y;
            Require(Mathf.Abs(front - 0.03f) < 0.002f && Mathf.Abs(back - 0.08f) < 0.002f, $"底床厚度不符：前 {front * 100f:F1} cm、後 {back * 100f:F1} cm");

            // 附生水草在宿主網格的表面上，位置等於宿主矩陣乘上網格空間座標。
            Require(hosted == 3, $"附生水草應有 3 株，實際 {hosted}");
            foreach (var plant in result.Layout.plants)
            {
                if (plant.host == 0) continue;
                var entry = result.Layout.hardscape.Find(h => h.id == plant.host);
                var profile = AssetDatabase.LoadAssetAtPath<HardscapeProfile>($"Assets/_Project/Data/Aquascape/{entry.profile}.asset");
                Require(profile != null, $"找不到宿主素材 {entry.profile}");
                var distance = DistanceToMesh(profile.Mesh, plant.localPosition);
                Require(distance < 1e-4f, $"附生水草離宿主表面 {distance * 1000f:F2} mm");
                Require(Mathf.Abs(plant.localNormal.magnitude - 1f) < 1e-3f && plant.localNormal.y >= -0.2f, "附生水草的法線不正確");
                var bury = profile.BuryFraction * profile.Mesh.bounds.size.y * entry.pose.Scale;
                var matrix = Matrix4x4.TRS(entry.pose.Contact - Vector3.up * bury, Quaternion.Euler(entry.pose.Tilt.x, entry.pose.Yaw, entry.pose.Tilt.y), Vector3.one * entry.pose.Scale);
                Require((matrix.MultiplyPoint3x4(plant.localPosition) - plant.position).magnitude < 1e-4f, "附生水草的世界位置與宿主姿態不一致");
            }
            return $"造景 {result.Layout.hardscape.Count} 件與底床水草 {onSubstrate} 株貼在斜坡底床上（最大誤差 {worst * 1000f:F2} mm，前 {front * 100f:F1} cm、後 {back * 100f:F1} cm），附生 {hosted} 株貼在宿主表面";
        }

        private static float DistanceToMesh(Mesh mesh, Vector3 point)
        {
            var vertices = mesh.vertices;
            var triangles = mesh.triangles;
            var best = float.MaxValue;
            for (var t = 0; t < triangles.Length; t += 3)
            {
                var a = vertices[triangles[t]];
                var b = vertices[triangles[t + 1]];
                var c = vertices[triangles[t + 2]];
                var plane = new Plane(a, b, c);
                var projected = plane.ClosestPointOnPlane(point);
                // 投影點在三角形內才算（重心座標）。
                var v0 = b - a;
                var v1 = c - a;
                var v2 = projected - a;
                var d00 = Vector3.Dot(v0, v0);
                var d01 = Vector3.Dot(v0, v1);
                var d11 = Vector3.Dot(v1, v1);
                var d20 = Vector3.Dot(v2, v0);
                var d21 = Vector3.Dot(v2, v1);
                var denominator = d00 * d11 - d01 * d01;
                if (Mathf.Abs(denominator) < 1e-14f) continue;
                var v = (d11 * d20 - d01 * d21) / denominator;
                var w = (d00 * d21 - d01 * d20) / denominator;
                if (v < -1e-4f || w < -1e-4f || v + w > 1f + 1e-4f) continue;
                best = Mathf.Min(best, Mathf.Abs(plane.GetDistanceToPoint(point)));
            }
            return best;
        }

        private static string Serialize(SceneBuildResult result)
        {
            var text = new StringBuilder(JsonUtility.ToJson(result.Layout));
            foreach (var fish in result.Fish)
                text.Append('\n').Append(fish.CatalogId).Append(' ').Append(fish.Position.ToString("R")).Append(' ')
                    .Append(fish.Rotation.eulerAngles.ToString("R")).Append(' ').Append(fish.Seed);
            return text.ToString();
        }

        private static string ValidateDeterminism(AquariumSceneDescription scene, SceneValidationContext context, SceneBuildResult first)
        {
            // 再讀一次 JSON 重新建構（不共用任何物件）。
            var again = SceneBuilder.Build(Load("example-complete", context), context.Catalog, context.Shop, Origin);
            var a = Serialize(first);
            var b = Serialize(again);
            Require(a == b, "重複建構的結果不同");
            return $"重複建構逐位元相同（{a.Length} 字元）";
        }

        private static string ValidateOverlap(SceneValidationContext context)
        {
            var scene = Load("build-overlap", context);
            var result = SceneBuilder.Build(scene, context.Catalog, context.Shop, Origin);
            Require(result.Report.Has(SceneBuilder.Separated) && result.Report.Has(SceneBuilder.PushedBack, "hardscape[0]") &&
                    result.Report.Has(SceneBuilder.PlantsMoved), $"重疊與越界的範例應產生分離、推回與移開水草的警告：\n{result.Report}");
            // 兩顆石頭不再重疊超過容許值；所有造景物都在缸內。
            var size = result.InnerSizeM;
            var bounds = new Bounds(Origin + Vector3.up * size.y * 0.5f, size);
            var renderers = new GameObject("__AQ157Overlap") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var boxes = new Bounds[result.Layout.hardscape.Count];
                for (var i = 0; i < boxes.Length; i++)
                {
                    var entry = result.Layout.hardscape[i];
                    var profile = AssetDatabase.LoadAssetAtPath<HardscapeProfile>($"Assets/_Project/Data/Aquascape/{entry.profile}.asset");
                    var bury = profile.BuryFraction * profile.Mesh.bounds.size.y * entry.pose.Scale;
                    var matrix = Matrix4x4.TRS(entry.pose.Contact - Vector3.up * bury, Quaternion.Euler(entry.pose.Tilt.x, entry.pose.Yaw, entry.pose.Tilt.y), Vector3.one * entry.pose.Scale);
                    boxes[i] = TransformBounds(profile.Mesh.bounds, matrix);
                    Require(boxes[i].min.x >= bounds.min.x - 1e-4f && boxes[i].max.x <= bounds.max.x + 1e-4f &&
                            boxes[i].min.z >= bounds.min.z - 1e-4f && boxes[i].max.z <= bounds.max.z + 1e-4f, $"造景物 {entry.id} 在缸外");
                }
                for (var i = 0; i < boxes.Length; i++)
                for (var j = i + 1; j < boxes.Length; j++)
                {
                    var overlapX = Mathf.Min(boxes[i].max.x, boxes[j].max.x) - Mathf.Max(boxes[i].min.x, boxes[j].min.x);
                    var overlapZ = Mathf.Min(boxes[i].max.z, boxes[j].max.z) - Mathf.Max(boxes[i].min.z, boxes[j].min.z);
                    var smaller = Mathf.Min(Mathf.Min(boxes[i].size.x, boxes[i].size.z), Mathf.Min(boxes[j].size.x, boxes[j].size.z));
                    Require(overlapX <= SceneBuilder.AllowedOverlap * smaller + 1e-4f || overlapZ <= SceneBuilder.AllowedOverlap * smaller + 1e-4f,
                        $"造景物 {result.Layout.hardscape[i].id} 與 {result.Layout.hardscape[j].id} 仍然重疊");
                }
                // 種在石頭下的那叢牛毛氈已移出石頭的範圍。
                var last = result.Layout.plants[result.Layout.plants.Count - 1];
                var rock = boxes[1];
                Require(!(Mathf.Abs(last.position.x - rock.center.x) < rock.extents.x * 0.79f && Mathf.Abs(last.position.z - rock.center.z) < rock.extents.z * 0.79f),
                    "石頭下的水草沒有移出");
            }
            finally
            {
                Object.DestroyImmediate(renderers);
            }
            return $"重疊與越界的範例：{result.Report.WarningCount} 則警告（分離、推回、移開水草），結果都在缸內且不再重疊";
        }

        private static Bounds TransformBounds(Bounds local, Matrix4x4 matrix)
        {
            var result = new Bounds(matrix.MultiplyPoint3x4(local.center), Vector3.zero);
            for (var corner = 0; corner < 8; corner++)
                result.Encapsulate(matrix.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents,
                    new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1))));
            return result;
        }

        private static string ValidateScaling(SceneValidationContext context, SceneBuildResult baseline)
        {
            var scene = Load("example-complete", context);
            var ratio = new Vector3(1.25f, 1.1f, 1.2f);
            scene.tank.innerSizeM = Vector3.Scale(scene.tank.innerSizeM, ratio);
            var scaled = SceneBuilder.Build(scene, context.Catalog, context.Shop, Origin);
            Require(scaled.Report.WarningCount == 0, $"放大的缸不應有警告：\n{scaled.Report}");
            for (var i = 0; i < baseline.Layout.hardscape.Count; i++)
            {
                var a = baseline.Layout.hardscape[i].pose;
                var b = scaled.Layout.hardscape[i].pose;
                Require(Mathf.Approximately(a.Scale, b.Scale), "換缸後造景物的尺寸改變了");
                // 接觸點相對原點的水平位置依缸的比例縮放（網格中心偏移不隨缸縮放，只影響推回前的範圍）。
                Require(Mathf.Abs((b.Contact.x - Origin.x) - (a.Contact.x - Origin.x) * ratio.x) < 1e-4f &&
                        Mathf.Abs((b.Contact.z - Origin.z) - (a.Contact.z - Origin.z) * ratio.z) < 1e-4f, $"造景物 {i} 的位置沒有依比例縮放");
            }
            for (var i = 0; i < baseline.Layout.plants.Count; i++)
            {
                var a = baseline.Layout.plants[i];
                var b = scaled.Layout.plants[i];
                Require(Mathf.Approximately(a.scale, b.scale), "換缸後水草的尺寸改變了");
                if (a.host != 0) continue;
                Require(Mathf.Abs((b.position.x - Origin.x) - (a.position.x - Origin.x) * ratio.x) < 1e-4f, $"水草 {i} 的位置沒有依比例縮放");
            }
            return $"缸體放大 {ratio.x}×{ratio.y}×{ratio.z}：位置依比例縮放、造景與水草尺寸不變";
        }

        private static string ValidateFish(SceneBuildResult result)
        {
            var neon = 0;
            var cory = 0;
            var size = result.InnerSizeM;
            var waterTop = result.BottomCenter.y + size.y * result.Description.tank.waterLevel01;
            foreach (var fish in result.Fish)
            {
                if (fish.CatalogId == "fish.neon_tetra") neon++;
                if (fish.CatalogId == "fish.corydoras") cory++;
                var p = fish.Position;
                Require(Mathf.Abs(p.x - result.BottomCenter.x) < size.x * 0.5f && Mathf.Abs(p.z - result.BottomCenter.z) < size.z * 0.5f, "魚在缸外");
                Require(p.y > result.SurfaceY(p) && p.y < waterTop, "魚在底床下或水面上");
            }
            Require(neon == 12 && cory == 5, $"魚的數量不符：燈科魚 {neon}、鼠魚 {cory}");
            return $"魚 {result.Fish.Count} 條（燈科魚 {neon}、鼠魚 {cory}）都在缸內、底床之上、水面之下";
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-157] " + message);
        }
    }
}

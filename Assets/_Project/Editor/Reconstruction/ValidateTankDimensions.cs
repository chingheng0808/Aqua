using System;
using System.Collections.Generic;
using System.Reflection;
using Aquarium.Editor.Setup;
using Aquarium.Fish;
using Aquarium.Shop;
using Aquarium.Simulation;
using Aquarium.Tank;
using Aquarium.Water;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Reconstruction
{
    /// <summary>
    /// 可變缸體尺寸的驗證（AQ-160），在暫時的缸體上進行，不更動場景與資產：
    /// ① 原本的 90×45×45 cm 以 Build Test Scene 的公式擺放（換到其他尺寸再換回來完全相同）；
    /// ② 60×30×36、90×45×45、120×50×50：玻璃、矽利康、底床、水體、水面、游動範圍、燈具的範圍正確，依比例移動的物件與攝影機跟著缸；
    /// ③ 每種尺寸 12 條燈科魚與 4 條鼠魚游 30 秒零硬夾回、都留在缸內；④ 承載量依容積縮放（原本的缸不變）；⑤ 存檔版本 10 的缸體欄位往返。
    /// </summary>
    public static class ValidateTankDimensions
    {
        private const float Glass = 0.008f;
        private const float Stand = 0.7f;
        // 離開場景中的缸，但座標不能太大：float 在 2000 附近的精度只有約 0.2 mm。
        private static readonly Vector3 Origin = new Vector3(50f, Stand, 50f);
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;

        private sealed class Rig : IDisposable
        {
            public readonly GameObject Root;
            public readonly TankDimensions Dimensions;
            public readonly Transform Front, Left, Bottom, Fixture, KeyLeft, KeyRight, Anchor, Camera, Panel, Surface, Stand;
            public readonly Transform[] Seams = new Transform[4];
            public readonly SubstrateHeightfield Substrate;
            public readonly WaterBody Water;
            public readonly SwimBounds Swim;

            public Rig()
            {
                Root = new GameObject("__AQ160Tank") { hideFlags = HideFlags.HideAndDontSave };
                Root.transform.position = Origin;
                Transform Child(string name) => new GameObject(name).transform.Also(t => t.SetParent(Root.transform, false));
                Stand = Child("Stand");
                Bottom = Child("Bottom");
                Front = Child("Front");
                var back = Child("Back");
                Left = Child("Left");
                var right = Child("Right");
                for (var i = 0; i < 4; i++) Seams[i] = Child("Seam" + i);
                var substrateObject = new GameObject("Substrate");
                substrateObject.transform.SetParent(Root.transform, false);
                substrateObject.AddComponent<MeshRenderer>();
                Substrate = substrateObject.AddComponent<SubstrateHeightfield>();
                Water = Child("Water").gameObject.AddComponent<WaterBody>();
                Surface = Child("Surface");
                Swim = Root.AddComponent<SwimBounds>();
                Fixture = Child("Fixture");
                Fixture.localScale = new Vector3(0.8f, 0.04f, 0.09f);
                KeyLeft = Child("KeyLight_L");
                KeyRight = Child("KeyLight_R");
                // 依比例移動的物件：出水口（左上後）、攝影機（正前方 1.25 m）、背板。
                Anchor = Child("Outlet");
                Camera = Child("Camera");
                Panel = Child("Backdrop");
                Dimensions = Root.AddComponent<TankDimensions>();
                Dimensions.Bind(TankDimensions.ReferenceOuterSize, Glass, 0.03f, 0.22f, Stand, Bottom, Front, back, Left, right, Seams,
                    Substrate, Water, Surface, Swim, Fixture, new[] { KeyLeft, KeyRight });
                Dimensions.AddAnchored(Anchor);
                Dimensions.AddFramed(Camera);
                Dimensions.AddPanel(Panel);
            }

            public void Dispose() => Object.DestroyImmediate(Root);
        }

        [MenuItem("Aquarium/Validation/Validate Tank Dimensions")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行缸體尺寸驗證。");
                return;
            }
            Rig rig = null;
            try
            {
                rig = new Rig();
                // 先換到別的尺寸再換回原本的缸：所有物件以公式擺好。
                rig.Dimensions.Resize(new Vector3(0.6f, 0.3f, 0.36f));
                rig.Dimensions.Resize(TankDimensions.ReferenceOuterSize);
                var reference = ValidateReference(rig);
                var sizes = new List<string>();
                foreach (var outer in new[] { new Vector3(0.6f, 0.3f, 0.36f), TankDimensions.ReferenceOuterSize, new Vector3(1.2f, 0.5f, 0.5f) })
                    sizes.Add(ValidateSize(rig, outer));
                var save = ValidateSave();
                Debug.Log($"[AQ-160] 缸體尺寸驗證通過：{reference}；{string.Join("；", sizes)}；{save}");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message + "\n" + exception.StackTrace);
            }
            finally
            {
                rig?.Dispose();
            }
        }

        private static string ValidateReference(Rig rig)
        {
            // 與 Build Test Scene 相同的公式（90×45×45、玻璃 8 mm、缸架 70 cm、水面低於缸緣 3 cm、燈具高 22 cm）。
            Near(rig.Front.position, Origin + new Vector3(0f, 0.225f, -(0.225f - Glass * 0.5f)), "前玻璃位置");
            Near(rig.Front.localScale, new Vector3(0.9f, 0.45f, Glass), "前玻璃尺寸");
            Near(rig.Left.position, Origin + new Vector3(-(0.45f - Glass * 0.5f), 0.225f, 0f), "左玻璃位置");
            Near(rig.Bottom.position, Origin + new Vector3(0f, Glass * 0.5f, 0f), "底玻璃位置");
            Near(rig.Seams[0].position, Origin + new Vector3(-(0.45f - Glass), 0.225f, -(0.225f - Glass)), "矽利康位置");
            Near(rig.Stand.localScale, new Vector3(0.96f, Stand, 0.49f), "缸架尺寸");
            Near(rig.Substrate.transform.position, Origin + new Vector3(0f, Glass, 0f), "底床原點");
            Require(Mathf.Abs(rig.Substrate.Size.x - 0.884f) < 1e-5f && Mathf.Abs(rig.Substrate.Size.y - 0.434f) < 1e-5f, "底床範圍");
            Require(Mathf.Abs(rig.Surface.position.y - (Origin.y + 0.45f - 0.03f)) < 1e-5f, "水面高度");
            Near(rig.Fixture.position, Origin + new Vector3(0f, 0.45f + 0.22f, 0f), "燈具位置");
            Require(Mathf.Abs(rig.KeyLeft.position.x - (Origin.x - 0.225f)) < 1e-5f && Mathf.Abs(rig.KeyRight.position.x - (Origin.x + 0.225f)) < 1e-5f, "燈的位置");
            // SwimBounds 與 Build Test Scene 的 Configure 相同。
            var expected = new GameObject("__AQ160Swim") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                expected.transform.position = Origin;
                var swim = expected.AddComponent<SwimBounds>();
                swim.Configure(TankDimensions.ReferenceOuterSize, Glass, rig.Substrate.MinHeight, 0.03f);
                Require(swim.WorldBounds == rig.Swim.WorldBounds, "游動範圍與 Build Test Scene 不同");
            }
            finally
            {
                Object.DestroyImmediate(expected);
            }
            Require(rig.Dimensions.CapacityScale == 1f, "原本的缸承載量倍率應為 1");
            return "90×45×45 換到其他尺寸再換回來，玻璃、矽利康、缸架、底床、水面、燈具、游動範圍都與 Build Test Scene 的公式相同";
        }

        private static string ValidateSize(Rig rig, Vector3 outer)
        {
            var before = rig.Dimensions.OuterSize;
            var anchor = rig.Anchor.position;
            var camera = rig.Camera.position;
            var oldCenter = Origin + Vector3.up * before.y * 0.5f;
            rig.Dimensions.Resize(outer, 0.92f);
            var inner = rig.Dimensions.InnerSize;
            var center = Origin + Vector3.up * outer.y * 0.5f;

            // 玻璃內面圍住底床與水體。
            Require(Mathf.Abs(rig.Front.position.z + rig.Front.localScale.z * 0.5f - (Origin.z - inner.z * 0.5f)) < 1e-5f, "前玻璃內面不在缸內邊界");
            Require(Mathf.Abs(rig.Left.position.x + rig.Left.localScale.x * 0.5f - (Origin.x - inner.x * 0.5f)) < 1e-5f, "左玻璃內面不在缸內邊界");
            Require(Mathf.Abs(rig.Substrate.Size.x - inner.x) < 1e-5f && Mathf.Abs(rig.Substrate.Size.y - inner.z) < 1e-5f, "底床範圍不符");
            var water = rig.Water.WorldBounds;
            Require(Mathf.Abs(water.size.x - inner.x) < 1e-5f && Mathf.Abs(water.size.z - inner.z) < 1e-5f, "水體範圍不符");
            var waterTop = Origin.y + Glass + inner.y * 0.92f;
            Require(Mathf.Abs(water.max.y - waterTop) < 1e-4f && Mathf.Abs(rig.Surface.position.y - waterTop) < 1e-4f && Mathf.Abs(rig.Dimensions.WaterLevel01 - 0.92f) < 1e-4f,
                $"水位不符（水體頂 {water.max.y - Origin.y:F4}、應為 {waterTop - Origin.y:F4}）");
            var swim = rig.Swim.WorldBounds;
            Require(swim.min.x >= water.min.x - 1e-5f && swim.max.x <= water.max.x + 1e-5f && swim.min.z >= water.min.z - 1e-5f &&
                    swim.max.z <= water.max.z + 1e-5f && swim.max.y <= water.max.y + 1e-5f, "游動範圍超出水體");
            Require(rig.Fixture.position.y > Origin.y + outer.y && Mathf.Abs(rig.KeyRight.position.x - (Origin.x + outer.x * 0.25f)) < 1e-5f, "燈具或燈沒有跟著缸");
            // 依比例移動的物件與攝影機。
            var ratio = new Vector3(outer.x / before.x, outer.y / before.y, outer.z / before.z);
            Near(rig.Anchor.position, center + Vector3.Scale(anchor - oldCenter, ratio), "出水口沒有依比例移動");
            Near(rig.Camera.position, center + (camera - oldCenter) * Mathf.Max(ratio.x, ratio.y), "攝影機沒有依比例移動");
            var capacity = outer.x * outer.y * outer.z / (0.9f * 0.45f * 0.45f);
            Require(outer == TankDimensions.ReferenceOuterSize ? rig.Dimensions.CapacityScale == 1f : Mathf.Abs(rig.Dimensions.CapacityScale - capacity) < 1e-4f, "承載量倍率不符");

            var quality = rig.Root.AddComponent<WaterQuality>();
            var profile = ScriptableObject.CreateInstance<WaterQualityProfile>();
            try
            {
                quality.Configure(profile, null, null, null, null, null);
                quality.SetDimensions(rig.Dimensions);
                Require(Mathf.Abs(quality.Capacity - profile.capacity * rig.Dimensions.CapacityScale) < 1e-4f, "WaterQuality 的承載量沒有依容積縮放");
            }
            finally
            {
                Object.DestroyImmediate(quality);
                Object.DestroyImmediate(profile);
            }

            var swimResult = Swim(rig);
            return $"{outer.x * 100f:F0}×{outer.y * 100f:F0}×{outer.z * 100f:F0}：玻璃與底床、水體（水位 92%）、游動範圍、燈具正確，承載量 ×{rig.Dimensions.CapacityScale:F2}，{swimResult}";
        }

        /// <summary>12 條燈科魚與 4 條鼠魚在這個尺寸的缸游 30 秒（30 fps）：零硬夾回、都留在游動範圍內。</summary>
        private static string Swim(Rig rig)
        {
            var neon = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_NeonTetra.asset");
            var cory = AssetDatabase.LoadAssetAtPath<FishProfile>("Assets/_Project/Data/FishProfile_Corydoras.asset");
            Require(neon != null && cory != null, "找不到燈科魚或鼠魚的 Profile");
            UnityEngine.Random.InitState(160);
            var holder = new GameObject("Fish") { hideFlags = HideFlags.HideAndDontSave };
            holder.transform.SetParent(rig.Root.transform, false);
            var school = holder.AddComponent<FishSchool>();
            school.Configure(rig.Swim);
            var material = AssetDatabase.LoadAssetAtPath<Material>(SetupFishMotorTest.MaterialPath);
            try
            {
                var bounds = rig.Swim.WorldBounds;
                var count = 0;
                foreach (var (profile, n) in new[] { (neon, 12), (cory, 4) })
                    for (var i = 0; i < n; i++)
                    {
                        var fish = new GameObject(profile.name + i);
                        fish.transform.SetParent(holder.transform, false);
                        var t = (count + 0.5f) / 16f;
                        fish.transform.position = new Vector3(Mathf.Lerp(bounds.min.x, bounds.max.x, 0.15f + 0.7f * t), bounds.center.y,
                            Mathf.Lerp(bounds.min.z, bounds.max.z, 0.3f + 0.4f * (count % 2)));
                        fish.transform.rotation = Quaternion.Euler(0f, count * 47f, 0f);
                        fish.AddComponent<MeshRenderer>().sharedMaterial = material;
                        var motor = fish.AddComponent<FishMotor>();
                        typeof(FishMotor).GetField("profile", Flags).SetValue(motor, profile);
                        var agent = fish.AddComponent<FishAgent>();
                        agent.Configure(school, 16000 + count * 31);
                        typeof(FishMotor).GetMethod("Awake", Flags).Invoke(motor, null);
                        school.Register(agent);
                        count++;
                    }
                var step = typeof(FishSchool).GetMethod("Simulate", Flags);
                var args = new object[] { 1f / 30f };
                var tolerance = 0.02f;
                for (var frame = 0; frame < 30 * 30; frame++)
                {
                    step.Invoke(school, args);
                    Require(school.HardClampCount == 0, $"第 {frame} 幀有硬夾回");
                }
                var water = rig.Water.WorldBounds;
                for (var i = 0; i < school.Count; i++)
                {
                    var p = school.FishAt(i).position;
                    Require(p.x > water.min.x - tolerance && p.x < water.max.x + tolerance && p.z > water.min.z - tolerance && p.z < water.max.z + tolerance &&
                            p.y < water.max.y + tolerance && p.y > Origin.y, "魚游出缸外");
                }
                return $"魚 {school.Count} 條 30 秒零硬夾回";
            }
            finally
            {
                school.ReleaseBuffers();
                Object.DestroyImmediate(holder);
            }
        }

        private static string ValidateSave()
        {
            var data = new GameSaveData { tankSize = new Vector3(1.2f, 0.5f, 0.5f), waterLevel = 0.92f };
            var tank = data.ExtractTank();
            Require(tank.tankSize == data.tankSize && Mathf.Approximately(tank.waterLevel, 0.92f), "取出魚缸時尺寸遺失");
            var other = new GameSaveData();
            other.InjectTank(tank);
            Require(other.tankSize == data.tankSize && GameSaveData.CurrentVersion == 10, "放回魚缸時尺寸遺失");
            var legacy = JsonUtility.FromJson<GameSaveData>("{\"version\":9,\"money\":1}");
            Require(legacy.tankSize == Vector3.zero, "舊存檔的尺寸應為零（使用場景原本的缸）");
            return "存檔版本 10 的缸體尺寸與水位在取出、放回後正確，舊存檔為場景原本的缸";
        }

        private static void Near(Vector3 actual, Vector3 expected, string what)
        {
            if ((actual - expected).magnitude > 1e-4f) throw new InvalidOperationException($"[AQ-160] {what}：{actual:F4} ≠ {expected:F4}");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-160] " + message);
        }
    }

    internal static class TransformExtensions
    {
        public static Transform Also(this Transform transform, Action<Transform> action)
        {
            action(transform);
            return transform;
        }
    }
}

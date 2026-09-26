using System;
using Aquarium.Fish;
using Aquarium.Water;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>固定步長驗證正式運算，不需新增測試套件，不更動已開啟的魚缸。</summary>
    public static class ValidateAtmosphere
    {
        private const float MaxPitch = 7f * Mathf.Deg2Rad;
        private const float MaxRoll = 8f * Mathf.Deg2Rad;

        [MenuItem("Aquarium/Validation/Validate Atmosphere")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請停止 Play 再執行氛圍固定步長驗證。"); return;
            }
            var root = new GameObject("__AtmosphereValidation") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                // 遠離實際魚缸，驗證共用 API 不會選到既有場景流場。
                root.transform.position = new Vector3(100f, 100f, 100f);
                var water = root.AddComponent<WaterBody>();
                water.Configure(Vector3.zero, new Vector3(0.9f, 0.45f, 0.45f));
                var sourceObject = new GameObject("Source") { hideFlags = HideFlags.HideAndDontSave };
                sourceObject.transform.SetParent(root.transform, false);
                sourceObject.transform.localPosition = new Vector3(-0.38f, 0f, 0f);
                sourceObject.transform.rotation = Quaternion.LookRotation(Vector3.right);
                var source = sourceObject.AddComponent<WaterFlowSource>();
                source.Configure(WaterFlowSourceKind.FilterOutlet, 0.16f, 0.065f, 0.8f);
                var field = root.AddComponent<WaterFlowField>();
                field.Configure(water, new[] { source });
                Require(field.CellCount == 2880, "網格解析度錯誤");
                var p = root.transform.position + Vector3.left * 0.2f;
                Require(field.SampleVelocity(p).x > 0.03f, "出水口前方應有正向射流");
                Require((WaterFlowField.GetVelocity(p) - field.SampleVelocity(p)).sqrMagnitude < 1e-10f, "共用 API 未選到位置所在流場");
                Require(field.SampleVelocity(water.WorldBounds.max + Vector3.one) == Vector3.zero, "缸外不是零流速");
                var boundary = p; boundary.x = water.WorldBounds.min.x;
                Require(Mathf.Abs(field.SampleVelocity(boundary).x) < 1e-6f, "側壁存在穿牆流速");
                Require((field.SampleVelocity(p + Vector3.right * 0.0001f) - field.SampleVelocity(p)).magnitude < 0.001f, "網格取樣不連續");
                ValidateFishMotorCurrent(root.transform, p);
                source.enabled = false; field.RebuildImmediate();
                Require(field.SampleVelocity(p) == Vector3.zero, "停用來源後仍有流速");
                source.enabled = true;
                sourceObject.transform.localPosition = new Vector3(0f, -0.2f, 0f);
                source.Configure(WaterFlowSourceKind.AirStone, 0.1f, 0.06f, 0.5f); field.RebuildImmediate();
                Require(field.SampleVelocity(root.transform.position).y > 0.025f, "打氣石未產生上升流");
                field.enabled = false;
                Require(WaterFlowField.GetVelocity(root.transform.position) == Vector3.zero, "停用流場仍可由靜態 API 取得");
                field.enabled = true;
                // 暖機後驗證任意位置的頻繁取樣不產生 GC。
                field.SampleVelocity(p);
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 10000; i++) field.SampleVelocity(p);
                Require(GC.GetAllocatedBytesForCurrentThread() == allocated, "流場取樣產生 GC");
                foreach (var fps in new[] { 30, 60, 120 }) ValidateDynamics(fps);
                Debug.Log("[Aquarium] Atmosphere 驗證通過：2880 節點、射流／氣升流、缸外／壁面、來源與流場開關、連續取樣、10000 次取樣 0 B GC、FishMotor 逆流姿態與步長無關；30/60/120 fps 大小浮速、平流、擺動、水面破裂、池回收、微粒邊界與逆流／順流／側流／停流回正。");
            }
            finally { Object.DestroyImmediate(root); }
        }

        /// <summary>
        /// 透過正式的 FishMotor 入口驗證逆流姿態：頭朝出水口放在射流中，
        /// 以兩種步長推進同樣的總時間，結果應一致（姿態只依傳入的 dt，不依 Time.frameCount）。
        /// </summary>
        private static void ValidateFishMotorCurrent(Transform parent, Vector3 position)
        {
            FishMotor Create(string name)
            {
                var fish = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
                fish.transform.SetParent(parent, false);
                fish.transform.SetPositionAndRotation(position, Quaternion.LookRotation(Vector3.left));
                fish.AddComponent<MeshRenderer>();
                return fish.AddComponent<FishMotor>();
            }
            var coarse = Create("CoarseFish");
            var fine = Create("FineFish");
            for (var i = 0; i < 60; i++) coarse.TickCurrent(1f / 60f);
            for (var i = 0; i < 120; i++) fine.TickCurrent(1f / 120f);
            Require(coarse.CurrentEffort > 0.9f, "FishMotor 在射流中逆流卻未出力");
            Require(Mathf.Abs(coarse.CurrentEffort - fine.CurrentEffort) < 1e-4f, "FishMotor 姿態與步長耦合");
            Require(coarse.transform.position == position, "水流姿態不應移動導航 Transform");
            coarse.PushToShader(0f, 0.006f, 0f);
            var block = new MaterialPropertyBlock();
            coarse.GetComponent<MeshRenderer>().GetPropertyBlock(block);
            Require(block.GetFloat("_Amplitude") > 0.006f * 1.3f, "逆流未增加擺尾振幅");
            Require(block.GetVector("_CurrentPose").x < 0f, "逆流未抬頭");
        }

        private static void ValidateDynamics(int fps)
        {
            var dt = 1f / fps;
            var tuning = new BubbleEmitter.Tuning
            {
                PopDuration = 0.14f, MaxLifetime = 20f, WallMargin = 0.012f,
                WobbleStartDiameter = 0.0025f, WobbleFullDiameter = 0.006f, WobbleAmplitude = 0.008f,
            };
            var bounds = new Bounds(Vector3.zero, Vector3.one);
            var small = new BubbleEmitter.Bubble { Alive = true, Diameter = 0.0015f, Position = Vector3.down * 0.4f };
            var large = new BubbleEmitter.Bubble { Alive = true, Diameter = 0.006f, Position = small.Position };
            for (var i = 0; i < fps; i++)
            {
                BubbleEmitter.Advance(ref small, Vector3.right * 0.04f, bounds, dt, tuning);
                BubbleEmitter.Advance(ref large, Vector3.right * 0.04f, bounds, dt, tuning);
            }
            Require(large.Position.y > small.Position.y + 0.04f, "大泡未比小泡快");
            Require(Mathf.Abs(small.Position.x - 0.04f) < 1e-5f, "氣泡未受水流平流");
            Require(BubbleEmitter.Wobble(0.0015f, 0.3f, 0f, tuning) == Vector3.zero &&
                    BubbleEmitter.Wobble(0.006f, 0.3f, 0f, tuning).sqrMagnitude > 1e-6f, "大小泡擺動未區別");
            var popped = false;
            for (var i = 0; i < fps * 10; i++) popped |= BubbleEmitter.Advance(ref large, Vector3.zero, bounds, dt, tuning);
            Require(popped && !large.Alive && Mathf.Abs(large.Position.y - 0.5005f) < 1e-5f, "水面破裂或回收失敗");
            Require(bounds.Contains(SuspendedParticles.Wrap(new Vector3(-2.1f, 7.2f, 1.8f), bounds)), "微粒越界循環失敗");
            var upstream = FishCurrentResponse.Target(Vector3.back * 0.08f, 0.08f, MaxPitch, MaxRoll);
            Require(upstream.x == 1f && upstream.y < 0f, "逆流未出力或抬頭");
            Require(FishCurrentResponse.Target(Vector3.forward * 0.08f, 0.08f, MaxPitch, MaxRoll) == Vector3.zero, "順流誤判為逆流");
            Require(FishCurrentResponse.Target(Vector3.right, 0.08f, MaxPitch, MaxRoll).z > 0f &&
                    FishCurrentResponse.Target(Vector3.left, 0.08f, MaxPitch, MaxRoll).z < 0f, "側流姿態方向錯誤");
            var pose = Vector3.zero;
            for (var i = 0; i < fps; i++) pose = FishCurrentResponse.Smooth(pose, upstream, 5f, dt);
            Require(Mathf.Abs(pose.x - (1f - Mathf.Exp(-5f))) < 1e-5f, "姿態平滑與幀率耦合");
            for (var i = 0; i < fps * 2; i++) pose = FishCurrentResponse.Smooth(pose, Vector3.zero, 5f, dt);
            Require(pose.magnitude < 0.0001f, "停流未回正");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[Atmosphere] " + message);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Reflection;
using Aquarium.Aquascape;
using Aquarium.Tank;
using Aquarium.Viewing;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 觀賞攝影機的固定步長驗證（AQ-77）：在開啟中的 AquariumShowcase 執行，Brain 暫時改成 ManualUpdate 逐幀推進。
    /// ① 每個模式切換後，過渡中途位於兩台相機之間，過渡結束時主攝影機與該模式的相機一致，且在前玻璃外。
    /// ② C 依序循環四個模式。
    /// ③ 造景模式：進入時切回正面並暫停 Brain；離開後造景攝影機回到正面觀賞位置，才交還 Brain，交接不跳鏡。
    /// 結束後還原攝影機、模式與 Brain 設定，不更動場景檔。
    /// </summary>
    public static class ValidateCameraModes
    {
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
        private const float Step = 1f / 60f;

        [MenuItem("Aquarium/Validation/Validate Camera Modes")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行攝影機驗證。");
                return;
            }
            var rig = Object.FindAnyObjectByType<AquariumCameraRig>();
            var swim = Object.FindAnyObjectByType<SwimBounds>();
            if (rig == null || rig.Brain == null || swim == null)
            {
                Debug.LogWarning("[Aquarium] 目前場景沒有 AquariumCameraRig，請先執行 Aquarium/Setup/Build Showcase Scene 並開啟 AquariumShowcase。");
                return;
            }
            var brain = rig.Brain;
            var cameraTransform = brain.transform;
            var savedPosition = cameraTransform.position;
            var savedRotation = cameraTransform.rotation;
            var savedMode = rig.Mode;
            var savedUpdate = brain.UpdateMethod;
            var savedBlendUpdate = brain.BlendUpdateMethod;
            var aquascape = Object.FindAnyObjectByType<AquascapeMode>();
            var frame = Time.frameCount * 10;
            // 編輯模式下 Brain 的 deltaTime 會被改成「直接切換」；驗證期間固定成步長，過渡才會照 Play 的方式推進。
            var savedDeltaOverride = CinemachineCore.UniformDeltaTimeOverride;
            try
            {
                CinemachineCore.UniformDeltaTimeOverride = Step;
                brain.UpdateMethod = CinemachineBrain.UpdateMethods.ManualUpdate;
                brain.BlendUpdateMethod = CinemachineBrain.BrainUpdateMethods.LateUpdate;
                void Advance(float seconds)
                {
                    for (var t = 0f; t < seconds; t += Step) brain.ManualUpdate(++frame, Step);
                }
                var frontGlassZ = swim.WorldBounds.min.z;
                var reports = new List<string>();

                rig.SetMode(ViewMode.Front);
                Advance(3f);
                foreach (var mode in new[] { ViewMode.Macro, ViewMode.Follow, ViewMode.Portrait, ViewMode.Front })
                {
                    var from = cameraTransform.position;
                    var target = rig.CameraFor(mode);
                    rig.SetMode(mode);
                    Advance(0.5f);
                    Require(brain.IsBlending, $"切到 {mode} 時沒有過渡");
                    var middle = cameraTransform.position;
                    Advance(3f);
                    Require(!brain.IsBlending, $"切到 {mode} 3 秒後仍在過渡");
                    var expected = target.State.GetFinalPosition();
                    var error = (cameraTransform.position - expected).magnitude;
                    Require(error < 1e-3f, $"{mode} 過渡結束後主攝影機與相機不一致（{error * 1000f:F2} mm）");
                    Require(cameraTransform.position.z < frontGlassZ - 0.05f, $"{mode} 的攝影機不在前玻璃外（z {cameraTransform.position.z:F3}）");
                    var total = (expected - from).magnitude;
                    if (total > 1e-3f)
                    {
                        var progress = Vector3.Dot(middle - from, expected - from) / (total * total);
                        Require(progress > 0.02f && progress < 0.98f, $"切到 {mode} 的過渡中途不在兩台相機之間（{progress:P0}）");
                    }
                    reports.Add($"{mode} 距前玻璃 {(frontGlassZ - cameraTransform.position.z) * 100f:F0} cm");
                }

                // C 循環：正面 → 微距 → 跟拍 → 作品構圖 → 正面。
                rig.SetMode(ViewMode.Front);
                var order = new List<ViewMode>();
                for (var i = 0; i < 4; i++)
                {
                    rig.Cycle();
                    order.Add(rig.Mode);
                }
                Require(order[0] == ViewMode.Macro && order[1] == ViewMode.Follow && order[2] == ViewMode.Portrait && order[3] == ViewMode.Front, $"循環順序錯誤：{string.Join("→", order)}");
                var outputCamera = brain.GetComponent<Camera>();
                var savedAspect = outputCamera.aspect;
                try
                {
                    foreach (var aspect in new[] { 16f / 9f, 4f / 3f, 21f / 9f })
                    {
                        outputCamera.aspect = aspect;
                        rig.SetMode(ViewMode.Portrait);
                        Advance(3f);
                        var bounds = swim.WorldBounds;
                        var y = bounds.center.y + 0.02f;
                        var left = outputCamera.WorldToViewportPoint(new Vector3(bounds.min.x, y, bounds.min.z));
                        var right = outputCamera.WorldToViewportPoint(new Vector3(bounds.max.x, y, bounds.min.z));
                        Require(Mathf.Abs(left.x) <= 0.031f && Mathf.Abs(right.x - 1f) <= 0.031f,
                            $"作品構圖邊界錯誤（aspect {aspect:F2}，左右 {left.x:F3}/{right.x:F3}）");
                        Require(outputCamera.transform.position.z < bounds.min.z - 0.05f, "作品相機不在前玻璃外");
                    }
                }
                finally { outputCamera.aspect = savedAspect; rig.UpdatePortraitFraming(); }

                var aquascapeReport = "場景沒有造景模式，略過交接檢查";
                var aquascapeCamera = brain.GetComponent<AquascapeCamera>();
                if (aquascape != null && aquascapeCamera != null)
                {
                    rig.SetMode(ViewMode.Macro);
                    Advance(3f);
                    // 編輯模式不會執行 OnEnable 訂閱事件，直接呼叫兩邊的進出處理。
                    aquascape.SetActive(true);
                    Invoke(rig, "OnAquascapeChanged", true);
                    aquascapeCamera.Begin();
                    Require(rig.Mode == ViewMode.Front && !brain.enabled && rig.Suspended, "進入造景模式時沒有切回正面並暫停 Brain");
                    for (var i = 0; i < 60; i++) aquascapeCamera.Step(Step);
                    aquascape.SetActive(false);
                    Invoke(rig, "OnAquascapeChanged", false);
                    aquascapeCamera.End();
                    var steps = 0;
                    while (aquascapeCamera.IsReturning && steps < 2000) { aquascapeCamera.Step(Step); steps++; }
                    Require(!aquascapeCamera.IsReturning, "造景攝影機沒有回到觀賞位置");
                    Invoke(rig, "Update");
                    Require(brain.enabled && !rig.Suspended, "造景攝影機回到觀賞位置後沒有交還 Brain");
                    var handoff = cameraTransform.position;
                    brain.ManualUpdate(++frame, Step);
                    var jump = (cameraTransform.position - handoff).magnitude;
                    Require(jump < 1e-3f, $"交還 Brain 時跳鏡 {jump * 1000f:F1} mm");
                    aquascapeReport = $"造景模式進出：暫停 Brain、{steps} 步回到正面觀賞後交還，交接位移 {jump * 1000f:F2} mm";
                }
                var gradingReport = ValidateGrading();
                var macroReport = ValidateMacro(rig, brain, swim, Advance, ref frame);
                var followReport = ValidateFollow(rig, brain, swim, Advance, ref frame);
                Debug.Log($"[AQ-77] 攝影機模式驗證通過：{macroReport}；{followReport}；{gradingReport}；過渡中途在兩台相機之間、結束後與相機一致（{string.Join("、", reports)}）；C 依序循環；{aquascapeReport}");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                CinemachineCore.UniformDeltaTimeOverride = savedDeltaOverride;
                if (aquascape != null && aquascape.IsActive) aquascape.SetActive(false);
                brain.enabled = true;
                brain.UpdateMethod = savedUpdate;
                brain.BlendUpdateMethod = savedBlendUpdate;
                rig.SetMode(savedMode);
                cameraTransform.SetPositionAndRotation(savedPosition, savedRotation);
                typeof(AquariumCameraRig).GetField("suspended", Flags).SetValue(rig, false);
            }
        }

        /// <summary>
        /// 微距（AQ-79）：以固定路徑移動的暫時目標（左右 ±30 cm、上下 ±8 cm、離前玻璃 4～16 cm）拍 20 秒。
        /// 過渡結束後每幀：攝影機在前玻璃外、目標在畫面內（10%～90%）、對焦距離與實際距離相差不到 2 cm、景深開啟；
        /// 切回正面後景深關閉。
        /// </summary>
        private static string ValidateMacro(AquariumCameraRig rig, CinemachineBrain brain, SwimBounds swim, Action<float> advance, ref int frame)
        {
            var controller = Object.FindAnyObjectByType<FishShotController>();
            var grading = Object.FindAnyObjectByType<ShowcaseGrading>();
            if (controller == null || grading == null) return "場景沒有 FishShotController，略過微距檢查";
            var camera = brain.GetComponent<Camera>();
            var target = new GameObject("__MacroTarget") { hideFlags = HideFlags.HideAndDontSave }.transform;
            var bounds = swim.WorldBounds;
            var glassZ = bounds.min.z;
            Vector3 PathAt(float t) => new Vector3(bounds.center.x + 0.3f * Mathf.Sin(0.4f * t), bounds.center.y + 0.08f * Mathf.Sin(0.9f * t),
                glassZ + 0.04f + 0.12f * (0.5f + 0.5f * Mathf.Sin(0.3f * t)));
            try
            {
                target.position = PathAt(0f);
                controller.SetTarget(target);
                rig.SetMode(ViewMode.Macro);
                float maxFocusError = 0f, minMargin = 1f, closestGlass = float.PositiveInfinity;
                for (var i = 0; i < 20 * 60; i++)
                {
                    var t = i * Step;
                    target.position = PathAt(t);
                    controller.Tick(Step);
                    brain.ManualUpdate(++frame, Step);
                    if (t < 2f) continue;
                    var position = camera.transform.position;
                    closestGlass = Mathf.Min(closestGlass, glassZ - position.z);
                    Require(position.z < glassZ - 0.01f, $"微距攝影機進入前玻璃（第 {t:F1} 秒，z {position.z:F3}）");
                    var viewport = camera.WorldToViewportPoint(target.position);
                    var margin = Mathf.Min(Mathf.Min(viewport.x, 1f - viewport.x), Mathf.Min(viewport.y, 1f - viewport.y));
                    minMargin = Mathf.Min(minMargin, margin);
                    Require(viewport.z > 0f && margin > 0.1f, $"微距目標跑出畫面（第 {t:F1} 秒，viewport {viewport}）");
                    var focusError = Mathf.Abs(controller.CurrentFocusDistance - Vector3.Distance(position, target.position));
                    maxFocusError = Mathf.Max(maxFocusError, focusError);
                    Require(focusError < 0.02f, $"對焦距離誤差過大（第 {t:F1} 秒，{focusError * 100f:F1} cm）");
                    Require(grading.DepthOfFieldEnabled == controller.MacroDepthOfField, "微距景深沒有遵循明確開啟的設定");
                }
                rig.SetMode(ViewMode.Front);
                controller.Tick(Step);
                Require(!grading.DepthOfFieldEnabled, "離開微距模式後景深沒有關閉");
                advance(3f);
                return $"微距：20 秒追蹤移動目標，攝影機離前玻璃最近 {closestGlass * 100f:F1} cm、目標離畫面邊緣至少 {minMargin:P0}、對焦誤差最大 {maxFocusError * 1000f:F1} mm，離開後關閉景深";
            }
            finally
            {
                controller.SetTarget(null);
                Object.DestroyImmediate(target.gameObject);
            }
        }

        /// <summary>
        /// 跟拍（AQ-80）：暫時目標沿固定路徑游 60 秒（左右 ±38 cm、上下 ±10 cm、離前玻璃 5～35 cm，會游到後景），
        /// 第 30 秒換成缸另一側的目標。過渡結束後每幀：攝影機在前玻璃外、目標在畫面內（離邊緣 3% 以上）、
        /// 攝影機加速度沒有尖峰（&lt; 6 m/s²，換目標時也一樣）。
        /// </summary>
        private static string ValidateFollow(AquariumCameraRig rig, CinemachineBrain brain, SwimBounds swim, Action<float> advance, ref int frame)
        {
            var controller = Object.FindAnyObjectByType<FishShotController>();
            if (controller == null) return "場景沒有 FishShotController，略過跟拍檢查";
            var camera = brain.GetComponent<Camera>();
            var first = new GameObject("__FollowTargetA") { hideFlags = HideFlags.HideAndDontSave }.transform;
            var second = new GameObject("__FollowTargetB") { hideFlags = HideFlags.HideAndDontSave }.transform;
            var bounds = swim.WorldBounds;
            var glassZ = bounds.min.z;
            Vector3 PathA(float t) => new Vector3(bounds.center.x + 0.38f * Mathf.Sin(0.35f * t), bounds.center.y + 0.1f * Mathf.Sin(0.7f * t + 1f),
                glassZ + 0.05f + 0.3f * (0.5f + 0.5f * Mathf.Sin(0.2f * t)));
            Vector3 PathB(float t) => new Vector3(bounds.center.x - 0.3f * Mathf.Cos(0.3f * t), bounds.center.y - 0.06f + 0.08f * Mathf.Sin(0.5f * t),
                glassZ + 0.08f + 0.1f * (0.5f + 0.5f * Mathf.Cos(0.4f * t)));
            try
            {
                first.position = PathA(0f);
                second.position = PathB(0f);
                controller.SetTarget(first);
                rig.SetMode(ViewMode.Follow);
                float minMargin = 1f, maxAcceleration = 0f, closestGlass = float.PositiveInfinity;
                Vector3 previous = camera.transform.position, previousVelocity = Vector3.zero;
                var switched = false;
                for (var i = 0; i < 60 * 60; i++)
                {
                    var t = i * Step;
                    first.position = PathA(t);
                    second.position = PathB(t);
                    if (!switched && t >= 30f)
                    {
                        // 換目標：與按 F 相同，只換 LookAt 對象，攝影機位置平滑移過去。
                        typeof(FishShotController).GetField("target", Flags).SetValue(controller, second);
                        switched = true;
                    }
                    controller.Tick(Step);
                    brain.ManualUpdate(++frame, Step);
                    var position = camera.transform.position;
                    var velocity = (position - previous) / Step;
                    var acceleration = (velocity - previousVelocity).magnitude / Step;
                    previous = position;
                    previousVelocity = velocity;
                    if (t < 3f) continue;
                    maxAcceleration = Mathf.Max(maxAcceleration, acceleration);
                    Require(acceleration < 6f, $"跟拍攝影機加速度出現尖峰（第 {t:F1} 秒，{acceleration:F1} m/s²）");
                    closestGlass = Mathf.Min(closestGlass, glassZ - position.z);
                    Require(position.z < glassZ - 0.01f, $"跟拍攝影機進入前玻璃（第 {t:F1} 秒，z {position.z:F3}）");
                    var target = switched ? second : first;
                    var viewport = camera.WorldToViewportPoint(target.position);
                    var margin = Mathf.Min(Mathf.Min(viewport.x, 1f - viewport.x), Mathf.Min(viewport.y, 1f - viewport.y));
                    if (switched && t < 33f) continue; // 換目標後的 3 秒是轉過去的過程
                    minMargin = Mathf.Min(minMargin, margin);
                    Require(viewport.z > 0f && margin > 0.03f, $"跟拍目標跑出畫面（第 {t:F1} 秒，viewport {viewport}）");
                }
                rig.SetMode(ViewMode.Front);
                advance(3f);
                return $"跟拍：60 秒（含游到後景、中途換目標），攝影機離前玻璃最近 {closestGlass * 100f:F1} cm、目標離畫面邊緣至少 {minMargin:P0}、最大加速度 {maxAcceleration:F2} m/s²";
            }
            finally
            {
                controller.SetTarget(null);
                Object.DestroyImmediate(first.gameObject);
                Object.DestroyImmediate(second.gameObject);
            }
        }

        /// <summary>
        /// 色溫換算（AQ-78）：6500 K 接近中性、越暖越往負（畫面變冷來抵銷）、越冷越往正，且單調；
        /// ShowcaseGrading 改燈具色溫後套用的 temperature 跟著變。
        /// </summary>
        private static string ValidateGrading()
        {
            var neutral = ShowcaseGrading.TemperatureFor(6500f);
            Require(Mathf.Abs(neutral) < 3f, $"6500 K 應接近中性（temperature {neutral:F1}）");
            var previous = float.NegativeInfinity;
            for (var k = 2000f; k <= 16000f; k += 250f)
            {
                var t = ShowcaseGrading.TemperatureFor(k);
                Require(t >= previous - 1e-4f, $"色溫換算不是單調遞增（{k} K：{t:F1}）");
                previous = t;
            }
            var warm = ShowcaseGrading.TemperatureFor(3000f);
            var cool = ShowcaseGrading.TemperatureFor(12000f);
            Require(warm < -30f && cool > 20f, $"暖光與冷光的校正方向不對（3000 K {warm:F1}、12000 K {cool:F1}）");
            var grading = Object.FindAnyObjectByType<ShowcaseGrading>();
            if (grading == null) return $"色溫換算：3000 K → {warm:F0}、6500 K → {neutral:F0}、12000 K → {cool:F0}（場景沒有 ShowcaseGrading）";
            var saved = grading.LampKelvin;
            try
            {
                grading.LampKelvin = 5000f;
                typeof(ShowcaseGrading).GetMethod("Apply", Flags).Invoke(grading, null);
                var at5000 = grading.AppliedTemperature;
                grading.LampKelvin = 8000f;
                typeof(ShowcaseGrading).GetMethod("Apply", Flags).Invoke(grading, null);
                var at8000 = grading.AppliedTemperature;
                Require(at5000 < 0f && at8000 > 0f, $"改燈具色溫後白平衡沒有跟著校正（5000 K {at5000:F1}、8000 K {at8000:F1}）");
                return $"色溫換算：3000 K → {warm:F0}、6500 K → {neutral:F0}、12000 K → {cool:F0}，場景白平衡 5000 K → {at5000:F0}、8000 K → {at8000:F0}";
            }
            finally
            {
                grading.LampKelvin = saved;
                typeof(ShowcaseGrading).GetMethod("Apply", Flags).Invoke(grading, null);
            }
        }

        private static void Invoke(AquariumCameraRig rig, string method, params object[] args) =>
            typeof(AquariumCameraRig).GetMethod(method, Flags).Invoke(rig, args);

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-77] " + message);
        }
    }
}

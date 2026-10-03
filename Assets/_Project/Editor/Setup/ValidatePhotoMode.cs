using System;
using System.IO;
using Aquarium.Lighting;
using Aquarium.Viewing;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 攝影模式（AQ-132）的驗證：進入時暫停日夜週期並建立執行期 Volume；時刻、曝光、景深、凍結動作的暫時設定生效；
    /// 離開後時刻與暫停狀態還原，Volume 移除；相片路徑在 persistentDataPath/Photos、不是 Screenshots，
    /// 同一秒拍多張不覆寫。不動到場景與資產；凍結動作（Time.timeScale）在編輯模式設定會寫進 ProjectSettings，與 Input、攝影機、UI 一起在 Play 中驗收。
    /// </summary>
    public static class ValidatePhotoMode
    {
        [MenuItem("Aquarium/Validation/Validate Photo Mode")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行攝影模式驗證。");
                return;
            }
            GameObject root = null;
            string probe = null;
            try
            {
                root = new GameObject("__AQ132Validation") { hideFlags = HideFlags.HideAndDontSave };
                var cycle = root.AddComponent<AquariumDayCycle>();
                cycle.Hour = 10f;
                cycle.Paused = false;
                var photo = root.AddComponent<PhotoMode>();
                photo.Configure(null, cycle, null, null);

                photo.Enter();
                Require(photo.IsActive && cycle.Paused && photo.HasRuntimeVolume, "進入時應暫停時間並建立攝影 Volume");
                var volume = root.GetComponent<Volume>();
                Require(volume.sharedProfile.TryGet<ColorAdjustments>(out var color), "攝影 Volume 沒有曝光覆寫");
                // 曝光以進入時畫面的曝光為基準加減（場景可能本來就有曝光補償）。
                var baseExposure = color.postExposure.value;
                photo.SetHour(20f);
                photo.SetExposure(1.5f);
                photo.SetDepthOfField(true, 0.5f, 2f);
                Require(Mathf.Approximately(color.postExposure.value, baseExposure + 1.5f) && color.postExposure.overrideState,
                    $"曝光沒有套用到攝影 Volume（{color.postExposure.value}，基準 {baseExposure}）");
                Require(volume.sharedProfile.TryGet<DepthOfField>(out var dof) && dof.mode.value == DepthOfFieldMode.Bokeh && Mathf.Approximately(dof.focusDistance.value, 0.5f),
                    "景深沒有套用到攝影 Volume");
                Require(Mathf.Approximately(cycle.Hour, 20f), "時刻預覽沒有生效");
                photo.SetDepthOfField(false, 0.5f, 2f);
                Require(dof.mode.value == DepthOfFieldMode.Off && dof.mode.overrideState, "關閉景深時應覆寫成關閉，不混入觀賞模式的景深");

                photo.Exit();
                Require(!photo.IsActive && Mathf.Approximately(cycle.Hour, 10f) && !cycle.Paused, "離開後時刻與暫停應還原");
                Require(!photo.HasRuntimeVolume && (volume.sharedProfile == null || !volume.enabled), "離開後攝影 Volume 應移除");

                // 再進一次也從乾淨的狀態開始。
                photo.Enter();
                Require(photo.Exposure == 0f && !photo.DepthOfFieldEnabled && !photo.FreezeMotion, "再次進入時參數應重設");
                photo.Exit();

                // 相片路徑。
                var now = new DateTime(2026, 10, 4, 12, 34, 56);
                var first = PhotoMode.NextPhotoPath(now);
                Require(first.StartsWith(PhotoMode.PhotoDirectory) && !first.Contains("Screenshots") && Path.GetFileName(first) == "Aquarium_20261004_123456.png",
                    $"相片路徑不正確：{first}");
                File.WriteAllBytes(first, new byte[] { 0 });
                probe = first;
                var second = PhotoMode.NextPhotoPath(now);
                Require(second != first && Path.GetFileName(second) == "Aquarium_20261004_123456_2.png", "同一秒的第二張不應覆寫第一張");

                Debug.Log($"[AQ-132] 攝影模式驗證通過：進入時暫停日夜週期、建立攝影 Volume；時刻 20 時、曝光 +1.5 EV、景深（0.5 m、f/2）、關閉景深時覆寫成關閉；" +
                          $"離開後時刻與暫停還原且 Volume 移除，再次進入參數重設；相片存到 {PhotoMode.PhotoDirectory}（不覆寫 Screenshots），同一秒不覆寫");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                if (probe != null && File.Exists(probe)) File.Delete(probe);
                if (root != null) Object.DestroyImmediate(root);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-132] " + message);
        }
    }
}

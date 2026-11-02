using System;
using System.Threading;
using Aquarium.Wallpaper;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor
{
    public static class ValidateWallpaperIPC
    {
        /// <summary>由獨立測試 helper 提供 socket；只用暫存目錄，不碰 PlayerPrefs／存檔或進入 Play。</summary>
        public static string Validate(string directory, bool observeExit = false)
        {
            var settings = new WallpaperSettings();
            settings.Validate();
            if (settings.enabled || settings.tapEnabled || settings.startAtLogin || settings.fps != 30 || settings.volume != .1)
                throw new Exception("桌面設定預設值錯誤");
            var roundTrip = JsonUtility.FromJson<WallpaperSettings>(JsonUtility.ToJson(settings));
            roundTrip.Validate();
            roundTrip.tapEnabled = true;
            roundTrip.tapConsentVersion = 1;
            var oldConsentRejected = false;
            try { roundTrip.Validate(); }
            catch (ArgumentException) { oldConsentRejected = true; }
            if (!oldConsentRejected) throw new Exception("舊同意不可啟用拖曳取消觀察");
            roundTrip.tapConsentVersion = 2;
            JsonUtility.FromJson<WallpaperSettings>(JsonUtility.ToJson(roundTrip)).Validate();
            using (var done = new ManualResetEvent(false))
            using (var exited = new ManualResetEvent(false))
            {
                WallpaperEnvelope response = null;
                string failure = null;
                using (var client = new WallpaperIPCClient(directory, (ack, error) => { response = ack; failure = error; done.Set(); }, available => { if (!available) exited.Set(); }))
                {
                    client.Publish(JsonUtility.ToJson(new WallpaperEnvelope {
                        session = Guid.NewGuid().ToString(), revision = 1, settings = settings,
                        mainActive = true, projectPath = System.IO.Path.GetDirectoryName(Application.dataPath)
                    }));
                    if (!done.WaitOne(10000)) throw new Exception("C# → Swift IPC 等待超時");
                    if (failure != null || response?.type != "ack" || response.displays == null || response.displays.Length == 0)
                        throw new Exception(failure ?? "ACK／螢幕清單無效");
                    if (response.helperPID <= 0 || response.settings == null || string.IsNullOrEmpty(response.loginStatus))
                        throw new Exception("helper 生命週期／登入狀態／設定回覆缺失");
                    if (observeExit && !exited.WaitOne(10000)) throw new Exception("helper 結束事件等待超時");
                    return $"C# JsonUtility／Unix socket → Swift ACK 通過，{response.displays.Length} 個螢幕；無 Play／存檔寫入";
                }
            }
        }
    }
}

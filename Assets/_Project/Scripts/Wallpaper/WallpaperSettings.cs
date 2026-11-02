using System;
using UnityEngine;

namespace Aquarium.Wallpaper
{
    [Serializable]
    public sealed class WallpaperSettings
    {
        public int version = 1;
        public bool enabled;
        public string screens = "main";
        public string quality = "auto";
        public int fps = 30;
        public double volume = .1;
        public bool muted;
        public bool pauseFullscreen = true;
        public bool pauseOccluded = true;
        public bool reduceOnBattery = true;
        public bool reduceWhenIdle = true;
        public bool startAtLogin;
        public bool tapEnabled;
        public bool tapSoundEnabled = true;
        public double tapVolume = .15;
        public bool startleEnabled = true;
        public int tapConsentVersion;

        public void Validate()
        {
            if (version != 1 || (fps != 15 && fps != 24 && fps != 30 && fps != 60) ||
                (quality != "low" && quality != "medium" && quality != "high" && quality != "auto") ||
                (screens != "main" && screens != "all" && !Guid.TryParse(screens, out _)) ||
                double.IsNaN(volume) || volume < 0 || volume > 1 || double.IsNaN(tapVolume) || tapVolume < 0 || tapVolume > 1 ||
                (tapEnabled && tapConsentVersion != 2)) throw new ArgumentException("桌面設定無效");
        }

        public WallpaperSettings Clone() => JsonUtility.FromJson<WallpaperSettings>(JsonUtility.ToJson(this));
    }

    public static class WallpaperChangeBus
    {
        public static event Action Changed;
        public static void Notify()
        {
            if (!WallpaperSceneExport.Capturing) Changed?.Invoke();
        }
    }

    [Serializable]
    public sealed class WallpaperDisplay
    {
        public string id, name;
        public int width, height;
    }

    [Serializable]
    public sealed class WallpaperAudioStatus
    {
        public bool running;
        public int decodeCount, players;
    }

    [Serializable]
    public sealed class WallpaperEnvelope
    {
        public int version = 1;
        public string type = "state";
        public string session;
        public long revision;
        public WallpaperSettings settings;
        public string snapshot;
        public string error;
        public WallpaperDisplay[] displays;
        public bool mainActive;
        public WallpaperAudioStatus audio;
        public string projectPath, loginStatus;
        public int helperPID;
        public string tapPermissionRequest;
        public string tapStatus;
    }
}

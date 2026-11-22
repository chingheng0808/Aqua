using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Threading;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aquarium.Wallpaper
{
    /// <summary>主程式只在設定／場景變動時匯出並送 IPC；背景不寫遊戲存檔。</summary>
    public sealed class WallpaperController : MonoBehaviour
    {
        private const string PreferenceKey = "MyAqua.DesktopWallpaper.v1";
        private static WallpaperController instance;
        private WallpaperIPCClient client;
        private SynchronizationContext context;
        private Coroutine capture;
        private string snapshot;
        private readonly string session = Guid.NewGuid().ToString();
        private long revision;
        private bool ambientGranted = true;
        private bool helperStopped, sceneDirty;
        /// <summary>每隔多久比對一次畫面；水質、燈光、時刻造成的外觀變化都由這裡補拍。</summary>
        private const float AppearanceInterval = 60f;
        /// <summary>缸內中央平均顏色任一通道差超過這個值才重新匯出（魚游動造成的差異遠小於此）。</summary>
        private const float AppearanceThreshold = .04f;
        private string tapPermissionRequest;
        public bool SettingsRejected { get; private set; }
        public static bool MuteMainAmbient => instance != null && !instance.ambientGranted;
        public WallpaperSettings Settings { get; private set; } = new WallpaperSettings();
        public WallpaperDisplay[] Displays { get; private set; } = Array.Empty<WallpaperDisplay>();
        public string Status { get; private set; } = "桌面背景尚未啟用";
        public event Action Changed;
        public static bool Supported => Application.platform == RuntimePlatform.OSXPlayer || Application.platform == RuntimePlatform.OSXEditor;
        public static string StateDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library/Application Support/MyAqua/Wallpaper");

        public static WallpaperController Get()
        {
            if (WallpaperDiagnostics.Output != null) return null;
            if (instance == null && Application.isPlaying && Supported)
            {
                var owner = new GameObject("DesktopWallpaper");
                DontDestroyOnLoad(owner);
                instance = owner.AddComponent<WallpaperController>();
            }
            return instance;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize() { Get(); }

        private void Awake()
        {
            instance = this;
            context = SynchronizationContext.Current;
            try
            {
                if (PlayerPrefs.HasKey(PreferenceKey)) Settings = JsonUtility.FromJson<WallpaperSettings>(PlayerPrefs.GetString(PreferenceKey));
                Settings.Validate();
            }
            catch { Settings = new WallpaperSettings(); }
            Directory.CreateDirectory(StateDirectory);
            client = new WallpaperIPCClient(StateDirectory, (ack, error) => context.Post(_ =>
            {
                if (this == null || helperStopped) return;
                if (ack?.displays != null) Displays = ack.displays;
                if (ack != null && ack.revision == revision && ack.settings != null)
                {
                    Settings = ack.settings.Clone();
                    SettingsRejected = ack.type == "error";
                    tapPermissionRequest = null;
                    SaveSettings();
                }
                Status = error == "loginRegistrationFailed" ? "無法設定登入啟動，請確認 App 安裝位置與系統登入項目權限。"
                    : error != null ? "桌面背景尚未同步，請重新套用設定。"
                    : ack?.loginStatus == "requiresApproval" ? "請在系統設定 → 一般 → 登入項目中允許 MyAqua。"
                    : ack?.tapStatus == "permissionRequired" ? "敲擊尚未啟用：請在系統設定 → 隱私權與安全性 → 輔助使用中允許 MyAquaWallpaper。"
                    : ack?.tapStatus == "monitorUnavailable" ? "桌面點擊監聽暫時無法啟用；背景畫面繼續，請關閉敲擊後重新開啟。"
                    : Settings.enabled ? "桌面背景已同步" : "桌面背景已停用";
                if (ack?.type == "ack" && ack.revision == revision)
                    GrantAmbient(!Settings.enabled || (ack.mainActive && Application.isFocused && ack.audio?.running != true));
                if (ack?.type == "ack" && !string.IsNullOrEmpty(ack.snapshot)) CleanupSnapshots(ack.snapshot);
                Changed?.Invoke();
            }, null), available => context.Post(_ =>
            {
                if (this == null) return;
                helperStopped = !available;
                if (!available)
                {
                    GrantAmbient(true);
                    Status = "桌面背景已結束；套用設定可重新啟動。";
                    Changed?.Invoke();
                }
                else if (Settings.enabled)
                {
                    if (sceneDirty) SceneChanged();
                    else Publish(false);
                }
            }, null));
            WallpaperChangeBus.Changed += SceneChanged;
            SceneManager.sceneLoaded += SceneLoaded;
            Application.focusChanged += FocusChanged;
            GrantAmbient(!Settings.enabled);
        }

        private void Start()
        {
            if (Settings.enabled) SceneChanged();
            StartCoroutine(WatchAppearance());
        }
        private void SceneLoaded(Scene scene, LoadSceneMode mode) { if (mode == LoadSceneMode.Single) SceneChanged(); }

        public void Apply(WallpaperSettings settings)
        {
            settings.Validate();
            var enabling = settings.enabled && !Settings.enabled;
            var wasEnabled = Settings.enabled;
            tapPermissionRequest = settings.tapEnabled && !Settings.tapEnabled ? Guid.NewGuid().ToString() : null;
            Settings = settings.Clone();
            helperStopped = false;
            SettingsRejected = false;
            if (wasEnabled || Settings.enabled) GrantAmbient(false);
            SaveSettings();
            if (enabling || (Settings.enabled && (snapshot == null || sceneDirty))) SceneChanged();
            else Publish();
        }

        public void ReadDisplays() { Publish(); }

        public void CheckTapPermission()
        {
            if (!Settings.tapEnabled || Settings.tapConsentVersion != 2) return;
            tapPermissionRequest = Guid.NewGuid().ToString();
            Publish();
        }

        private void SaveSettings()
        {
            PlayerPrefs.SetString(PreferenceKey, JsonUtility.ToJson(Settings));
            PlayerPrefs.Save();
        }

        private void SceneChanged()
        {
            if (!Settings.enabled || WallpaperSceneExport.Capturing) return;
            sceneDirty = true;
            if (helperStopped || capture != null) return;
            capture = StartCoroutine(CaptureAfterChanges());
        }

        /// <summary>
        /// 桌面是快照：水質（混濁、藻類、單寧）、燈光與時刻會慢慢改變畫面，卻不會發出造景變更。
        /// 定期以低解析度渲染量缸內中央的平均顏色，與上次匯出時比較，明顯不同才重新匯出。
        /// </summary>
        private IEnumerator WatchAppearance()
        {
            var wait = new WaitForSecondsRealtime(AppearanceInterval);
            while (true)
            {
                yield return wait;
                if (!Settings.enabled || helperStopped || capture != null || snapshot == null || WallpaperSceneExport.Capturing) continue;
                var last = WallpaperSceneExport.LastTankColor;
                var camera = Camera.main;
                if (!last.HasValue || camera == null) continue;
                var now = WallpaperSceneExport.MeanTankColor(camera);
                var delta = Mathf.Max(Mathf.Abs(now.r - last.Value.r), Mathf.Max(Mathf.Abs(now.g - last.Value.g), Mathf.Abs(now.b - last.Value.b)));
                if (delta > AppearanceThreshold) SceneChanged();
            }
        }

        private IEnumerator CaptureAfterChanges()
        {
            // 只因變更啟動一次，不使用每幀 Update 掃描物件或輪詢存檔；暫停遊戲也能套用設定。
            yield return new WaitForSecondsRealtime(.3f);
            capture = null;
            if (!Settings.enabled || helperStopped) yield break;
            var id = Guid.NewGuid().ToString();
            var root = Path.Combine(StateDirectory, "Snapshots");
            var staging = Path.Combine(root, ".staging-" + id);
            try
            {
                WallpaperSceneExport.Export(staging);
                Directory.Move(staging, Path.Combine(root, id));
                snapshot = id;
                sceneDirty = false;
                Publish();
            }
            catch (Exception exception)
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                Status = "無法更新桌面場景，保留上一個背景";
                UnityEngine.Debug.LogException(exception);
                Changed?.Invoke();
            }
        }

        private void FocusChanged(bool focused)
        {
            if (!Settings.enabled || helperStopped) { GrantAmbient(true); return; }
            GrantAmbient(false);
            Publish(false);
        }

        private void GrantAmbient(bool granted)
        {
            ambientGranted = granted;
            foreach (var soundscape in FindObjectsByType<Aquarium.Audio.AquariumSoundscape>())
                soundscape.SetAmbientMuted(!granted);
        }

        private void Publish(bool launch = true)
        {
            if (helperStopped) return;
            if (Settings.enabled && snapshot == null) { SceneChanged(); return; }
            if (Settings.enabled) GrantAmbient(false);
            try
            {
                if (launch) LaunchHelper();
                var envelope = new WallpaperEnvelope { session = session, revision = ++revision, settings = Settings.Clone(),
                    snapshot = snapshot, mainActive = Application.isFocused,
                    tapPermissionRequest = tapPermissionRequest,
                    projectPath = Application.isEditor ? Path.GetFullPath(Path.Combine(Application.dataPath, "..")) : null };
                client.Publish(JsonUtility.ToJson(envelope));
                Status = "正在同步桌面設定…";
            }
            catch (Exception exception) { Status = "背景啟動失敗，請確認已建置 macOS helper"; UnityEngine.Debug.LogException(exception); }
            Changed?.Invoke();
        }

        public static string HelperPath => Application.isEditor
            ? Path.GetFullPath(Path.Combine(Application.dataPath, "../Native/macOS/MyAquaWallpaper/dist/MyAquaWallpaper.app"))
            : Path.Combine(PlayerBundlePath(Application.dataPath), "Contents/Helpers/MyAquaWallpaper.app");

        /// <summary>
        /// 由 dataPath 往上找到 .app 套件。macOS Player 的 dataPath 是「MyAqua.app/Contents」，
        /// 不能用固定的相對層數（先前的 ../../Helpers 會跑到 .app 外面，找不到 helper）。
        /// </summary>
        internal static string PlayerBundlePath(string dataPath)
        {
            for (var dir = new DirectoryInfo(Path.GetFullPath(dataPath)); dir != null; dir = dir.Parent)
                if (dir.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) return dir.FullName;
            return Path.GetFullPath(Path.Combine(dataPath, ".."));
        }

        private static void LaunchHelper()
        {
            if (!Directory.Exists(HelperPath)) throw new FileNotFoundException("找不到桌面背景 helper", HelperPath);
            // ProcessStartInfo 不使用 shell；路徑只作為 open 的單一引數。
            var quoted = "\"" + HelperPath.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            using (var process = Process.Start(new ProcessStartInfo("/usr/bin/open", "-g " + quoted + " --args --wait-for-state") { UseShellExecute = false })) { }
        }

        private void CleanupSnapshots(string acknowledged)
        {
            // 只清理由此功能建立且已不被最新 ACK／待送狀態引用的 UUID 視覺快取。
            var latest = snapshot;
            var cutoff = DateTime.UtcNow.AddMinutes(-1);
            ThreadPool.QueueUserWorkItem(work =>
            {
                try
                {
                    var root = Path.Combine(StateDirectory, "Snapshots");
                    if (!Directory.Exists(root)) return;
                    foreach (var path in Directory.GetDirectories(root))
                    {
                        var id = Path.GetFileName(path);
                        if (id != latest && id != acknowledged && Guid.TryParse(id, out _) &&
                            Directory.GetCreationTimeUtc(path) < cutoff &&
                            (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0) Directory.Delete(path, true);
                    }
                }
                catch (Exception) { /* 快取清理失敗不影響背景或遊戲存檔。 */ }
            });
        }

        private void OnDestroy()
        {
            WallpaperChangeBus.Changed -= SceneChanged;
            SceneManager.sceneLoaded -= SceneLoaded;
            Application.focusChanged -= FocusChanged;
            client?.Dispose();
            if (instance == this) instance = null;
        }
    }
}

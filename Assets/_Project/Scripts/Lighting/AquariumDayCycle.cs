using Aquarium.Viewing;
using Aquarium.Water;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Aquarium.Lighting
{
    /// <summary>
    /// 燈具日夜週期（AQ-81）：推進一天的時間，依 <see cref="DayCycleProfile"/> 驅動水族燈。
    ///
    /// 驅動對象：水族燈的 Spot Light（強度 = 基準強度 × 倍率、顏色 = 色溫 × 濾色）；光柱與焦散直接讀這兩盞燈，會自動跟著變。
    /// 燈具外殼的 emissive（以 MaterialPropertyBlock 設定，不改共用材質）、房間環境光（含 URP 使用的 SH 環境探針），
    /// 水體的散射色（水中霧化的亮度與顏色來自燈光，夜間要跟著變暗；以同物件 Volume 的執行期 Profile 覆寫，不存檔），
    /// 以及後製的白平衡（ShowcaseGrading）。
    ///
    /// 時間只在 Play 中推進（預設 60 倍：現實 1 分鐘 = 缸內 1 小時）；編輯模式改 Inspector 的時刻會立即套用，方便截圖比較。
    /// 按鍵在 Viewing 動作表：] 加速、[ 減速（×2／÷2，1～3600 倍）、P 暫停。畫面左下角顯示時刻與倍率（可關閉）。
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Volume))]
    [DisallowMultipleComponent]
    public sealed class AquariumDayCycle : MonoBehaviour
    {
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [SerializeField] private DayCycleProfile profile;
        [Tooltip("水族燈（Spot Light）")]
        [SerializeField] private Light[] lamps = new Light[0];
        [Tooltip("水族燈全亮時的強度（candela）")]
        [Min(0f)] [SerializeField] private float lampIntensity = 3f;
        [Tooltip("燈具外殼（emissive）")]
        [SerializeField] private Renderer fixture;
        [Tooltip("燈具外殼全亮時的 emissive 顏色（HDR）")]
        [ColorUsage(false, true)] [SerializeField] private Color fixtureEmission = new Color(1.35f, 1.44f, 1.5f);
        [SerializeField] private ShowcaseGrading grading;
        [SerializeField] private AquariumBackdrop backdrop;
        [SerializeField] private InputActionAsset actions;

        [Header("房間")]
        [Tooltip("房間的牆與地板（emissive 模擬室內照明）：跟著燈具一起變暗")]
        [SerializeField] private Renderer[] room = new Renderer[0];
        [Tooltip("房間各物件全亮時的 emissive 顏色（與 room 對應）；線性值，與材質上的 _EmissionColor 相同")]
        [ColorUsage(false, true)] [SerializeField] private Color[] roomEmission = new Color[0];
        [Tooltip("熄燈時房間照明保留的比例")]
        [Range(0f, 1f)] [SerializeField] private float roomNight = 0.12f;

        [Header("水體")]
        [Tooltip("燈具全亮時的水體散射色（線性，取自場景的 UnderwaterVolume）")]
        [ColorUsage(false, true)] [SerializeField] private Color waterScatter = new Color(0.03f, 0.042f, 0.03f);

        [Header("時間")]
        [Tooltip("目前時刻（0～24 小時）")]
        [Range(0f, 24f)] [SerializeField] private float hour = 10f;
        [Tooltip("時間倍率：缸內時間是現實的幾倍（60 = 現實 1 分鐘為缸內 1 小時）")]
        [Range(1f, 3600f)] [SerializeField] private float timeScale = 60f;
        [SerializeField] private bool paused;

        [Header("顯示")]
        [Tooltip("畫面左下角顯示時刻與倍率")]
        [SerializeField] private bool showClock = true;
        [SerializeField] private PanelSettings panelSettings;

        private MaterialPropertyBlock block;
        private VolumeProfile runtimeProfile;
        private UnderwaterVolume water;
        private InputAction fasterAction, slowerAction, pauseAction;
        private Label clock;
        private UIDocument clockDocument;

        public float Hour { get => hour; set => hour = Mathf.Repeat(value, 24f); }
        public float TimeScale { get => timeScale; set => timeScale = Mathf.Clamp(value, 1f, 3600f); }
        public bool Paused { get => paused; set => paused = value; }
        public DayCycleProfile Profile => profile;
        public DayCycleState State { get; private set; }

        /// <summary>
        /// 水質造成的散射色調（AQ-111）：乘在燈光決定的散射色上，綠水、茶水、混濁的顏色才會跟著日夜明暗。
        /// 設定時立即更新（暫停時 Apply 不會每幀執行）。
        /// </summary>
        public Color WaterTint
        {
            get => waterTint;
            set
            {
                waterTint = value;
                ApplyWater(State);
            }
        }

        private Color waterTint = Color.white;

        /// <summary>
        /// 燈具等級（AQ-114）：乘在燈光強度、燈具外殼亮度與水體散射上；0 = 沒有燈具（隱藏外殼，缸內只剩房間光）。
        /// 設定時立即套用（暫停時也有效）。
        /// </summary>
        public float LampScale
        {
            get => lampScale;
            set
            {
                lampScale = Mathf.Max(0f, value);
                Apply();
            }
        }

        private float lampScale = 1f;

        [Header("燈具開關（定時）")]
        [SerializeField] private LampSchedule schedule = LampSchedule.Default;

        /// <summary>燈具開關：定時／常亮／關閉、開關燈時刻與月光燈。</summary>
        public LampSchedule Schedule => schedule.Sanitized();

        /// <summary>開關或定時改變時通知（燈光開關的指示燈與面板）。</summary>
        public event System.Action ScheduleChanged;

        /// <summary>設定燈具開關並立即套用（讀檔、開關面板）。</summary>
        public void SetSchedule(LampSchedule value)
        {
            schedule = value.Sanitized();
            Apply();
            ScheduleChanged?.Invoke();
            Wallpaper.WallpaperChangeBus.Notify();
        }

        /// <summary>某個時刻燈具是否亮著（月光燈不算）。</summary>
        public bool IsLampOnAt(float clockHour)
        {
            var s = Schedule;
            return lampScale > 0f && (s.mode == LampMode.AlwaysOn || (s.mode == LampMode.Schedule && s.IsWithin(clockHour)));
        }

        /// <summary>某個時刻的燈光強度倍率（0～1.5，已含開關與定時；水質的光照與背景板使用）。</summary>
        public float LightIntensityAt(float clockHour) => profile != null ? EvaluateLamp(clockHour).Intensity : 1f;

        /// <summary>
        /// 依開關取樣燈具狀態：定時模式把開燈時段線性對應到日夜曲線原本的開燈時段，保留日出日落的漸變與色溫；
        /// 時段外為夜間（月光燈或全暗）；常亮為曲線最亮的時刻；關閉為全暗。
        /// </summary>
        public DayCycleState EvaluateLamp(float clockHour)
        {
            var s = Schedule;
            var (curveOn, curveOff, nightHour) = CurveWindow();
            float curveHour;
            var dark = false;
            switch (s.mode)
            {
                case LampMode.AlwaysOn:
                    curveHour = profile.PeakHour;
                    break;
                case LampMode.Off:
                    curveHour = nightHour; dark = true;
                    break;
                default:
                    // 開燈時段對應到曲線的開燈時段，夜間時段對應到曲線的夜間時段；預設 05:30–19:30 與原本曲線完全相同。
                    var t = Mathf.Repeat(clockHour - s.onHour, 24f);
                    var duration = Mathf.Clamp(s.Duration, 0.01f, 23.99f);
                    if (t < duration) curveHour = curveOn + t / duration * (curveOff - curveOn);
                    else
                    {
                        curveHour = Mathf.Repeat(curveOff + (t - duration) / (24f - duration) * (24f - (curveOff - curveOn)), 24f);
                        dark = !s.moonlight;
                    }
                    break;
            }
            var state = lampKelvin > 0f || !Mathf.Approximately(lampBrightness, 1f)
                ? profile.Evaluate(curveHour, lampKelvin, lampBrightness)
                : profile.Evaluate(curveHour);
            state.Hour = Mathf.Repeat(clockHour, 24f);
            if (dark) state.Intensity = 0f;
            return state;
        }

        /// <summary>日夜曲線原本的開燈時段：最亮時刻前後最後一個／第一個夜間強度的關鍵時刻。</summary>
        private (float on, float off, float night) CurveWindow()
        {
            var keys = profile.Keys;
            if (keys.Count < 2) return (5.5f, 19.5f, 0f);
            var minimum = float.PositiveInfinity;
            foreach (var k in keys) minimum = Mathf.Min(minimum, k.intensity);
            var peak = profile.PeakHour;
            float on = float.NaN, off = float.NaN;
            foreach (var k in keys)
            {
                if (k.intensity > minimum + 1e-3f) continue;
                if (k.hour < peak) on = k.hour;
                else if (float.IsNaN(off)) off = k.hour;
            }
            if (float.IsNaN(on) || float.IsNaN(off) || off <= on) return (5.5f, 19.5f, 0f);
            return (on, off, Mathf.Repeat((off + on + 24f) * 0.5f, 24f));
        }

        [Header("照片重建的燈光（AQ-158）")]
        [Tooltip("白天燈光的色溫（K）；0 = 使用日夜曲線原本的色溫")]
        [SerializeField] private float lampKelvin;
        [Tooltip("燈光強度倍率（照片重建依照片的亮度設定）；1 = 不變")]
        [Range(0f, 2f)] [SerializeField] private float lampBrightness = 1f;

        /// <summary>白天燈光的色溫；0 = 日夜曲線原本的色溫。</summary>
        public float LampKelvin => lampKelvin;
        /// <summary>燈光強度倍率（與設備的 LampScale 相乘）。</summary>
        public float LampBrightness => lampBrightness;

        /// <summary>設定這座魚缸的燈光外觀（照片重建、讀檔）並立即套用；(0, 1) 為預設。</summary>
        public void SetLampLook(float kelvin, float brightness)
        {
            lampKelvin = kelvin > 0f ? Mathf.Clamp(kelvin, 1500f, 20000f) : 0f;
            lampBrightness = Mathf.Clamp(brightness, 0f, 2f);
            Apply();
            Wallpaper.WallpaperChangeBus.Notify();
        }

        public void ConfigureBackdrop(AquariumBackdrop panel)
        {
            backdrop = panel;
            panel.Configure(this);
            Apply();
        }

        /// <summary>指定房間的 emissive 物件（全亮時的顏色取自各自的材質）。</summary>
        public void ConfigureRoom(Renderer[] roomRenderers, Color[] fullEmission)
        {
            room = roomRenderers;
            roomEmission = fullEmission;
        }

        public void Configure(DayCycleProfile cycleProfile, Light[] lampLights, float fullIntensity, Renderer fixtureRenderer,
            Color fullEmission, ShowcaseGrading showcaseGrading, InputActionAsset inputActions, PanelSettings panel, Color fullWaterScatter)
        {
            waterScatter = fullWaterScatter;
            profile = cycleProfile;
            lamps = lampLights;
            lampIntensity = fullIntensity;
            fixture = fixtureRenderer;
            fixtureEmission = fullEmission;
            grading = showcaseGrading;
            actions = inputActions;
            panelSettings = panel;
        }

        private void OnEnable()
        {
            runtimeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            runtimeProfile.name = "DayCycle (runtime)";
            runtimeProfile.hideFlags = HideFlags.HideAndDontSave;
            water = runtimeProfile.Add<UnderwaterVolume>();
            water.scatterColor.overrideState = true;
            GetComponent<Volume>().profile = runtimeProfile;
            if (Application.isPlaying)
            {
                BindActions();
                CreateClock();
            }
            Apply();
        }

        private void OnDisable()
        {
            var volume = GetComponent<Volume>();
            if (volume != null && volume.profile == runtimeProfile) volume.profile = null;
            if (runtimeProfile != null)
            {
                if (Application.isPlaying) Destroy(runtimeProfile); else DestroyImmediate(runtimeProfile);
            }
            runtimeProfile = null;
            water = null;
            UnbindActions();
            if (clockDocument != null) Destroy(clockDocument.gameObject);
            clockDocument = null;
            clock = null;
        }

        private void OnValidate()
        {
            hour = Mathf.Repeat(hour, 24f);
            if (isActiveAndEnabled) Apply();
        }

        private void Update()
        {
            // 編輯模式只在 OnEnable 與 Inspector 變更（OnValidate）時套用，避免每次更新都改寫 RenderSettings 讓場景一直變成未存檔。
            if (Application.isPlaying && !paused) Advance(Time.deltaTime);
            UpdateClock();
        }

        /// <summary>推進現實時間 seconds 秒（乘上倍率）並套用；驗證以固定步長直接呼叫。</summary>
        public void Advance(float seconds)
        {
            hour = Mathf.Repeat(hour + seconds * timeScale / 3600f, 24f);
            Apply();
        }

        private void ApplyWater(DayCycleState state)
        {
            // 沒有燈具時水中只剩房間的散射光。
            if (water != null) water.scatterColor.value = waterScatter * waterTint * state.LightColor.linear * (state.Intensity * Mathf.Max(lampScale, 0.15f));
        }

        /// <summary>依目前時刻套用到燈具、外殼、環境光與後製。</summary>
        public void Apply()
        {
            if (profile == null) return;
            var state = EvaluateLamp(hour);
            State = state;
            if (backdrop != null) backdrop.SetLightLevel(state.Intensity);
            foreach (var lamp in lamps)
            {
                if (lamp == null) continue;
                lamp.useColorTemperature = false;
                lamp.color = state.LightColor;
                lamp.intensity = lampIntensity * state.Intensity * lampScale;
                lamp.enabled = lampScale > 0f && state.Intensity > 0f;
            }
            if (fixture != null)
            {
                block ??= new MaterialPropertyBlock();
                fixture.GetPropertyBlock(block);
                // 外殼的亮度跟燈光一起變，但保留一點底色，熄燈時仍看得出燈具的輪廓。
                var brightness = Mathf.Max(fixtureEmission.r, Mathf.Max(fixtureEmission.g, fixtureEmission.b));
                // 燈光顏色是 sRGB（與 Light.color 相同），亮度倍率是線性值：先把顏色轉成線性再乘倍率，以 SetVector 寫入原始數值。
                // SetColor 會把整個乘積（含倍率）做 sRGB→線性轉換，白天的 1.5 倍變成約 2.4 倍、深夜的低亮度被壓到幾乎全黑（AQ-104）。
                block.SetVector(EmissionColorId, (Vector4)(state.LightColor.linear * (brightness * state.Intensity * lampScale)));
                fixture.SetPropertyBlock(block);
                fixture.enabled = lampScale > 0f;
            }
            var roomFactor = Mathf.Lerp(roomNight, 1f, Mathf.Clamp01(state.Intensity));
            for (var i = 0; i < room.Length && i < roomEmission.Length; i++)
            {
                if (room[i] == null) continue;
                block ??= new MaterialPropertyBlock();
                room[i].GetPropertyBlock(block);
                // 用 SetVector 寫入原始數值：MaterialPropertyBlock.SetColor 在線性色彩空間會再做 sRGB→線性轉換，
                // 而材質上的 HDR emission 不轉換，同一個值會比沒有日夜週期的場景暗約 7 倍（AQ-101）。
                block.SetVector(EmissionColorId, (Vector4)(roomEmission[i] * roomFactor));
                room[i].SetPropertyBlock(block);
            }
            // URP 的環境光取自 SH 環境探針，只改 ambientLight 不會更新，兩個一起設。
            var ambient = profile.AmbientFor(state);
            RenderSettings.ambientLight = ambient;
            var probe = new SphericalHarmonicsL2();
            probe.AddAmbientLight(ambient.linear);
            RenderSettings.ambientProbe = probe;
            // 水中霧化的散射光來自燈光：亮度與顏色跟著燈具（顏色換成線性空間相乘）。
            ApplyWater(state);
            if (grading != null)
            {
                grading.LampKelvin = state.Kelvin;
                grading.Correction = state.Correction;
            }
        }

        private void BindActions()
        {
            var map = actions != null ? actions.FindActionMap("Viewing") : null;
            if (map == null) return;
            fasterAction = map.FindAction("TimeFaster");
            slowerAction = map.FindAction("TimeSlower");
            pauseAction = map.FindAction("TimePause");
            if (fasterAction != null) fasterAction.performed += OnFaster;
            if (slowerAction != null) slowerAction.performed += OnSlower;
            if (pauseAction != null) pauseAction.performed += OnPause;
        }

        private void UnbindActions()
        {
            if (fasterAction != null) fasterAction.performed -= OnFaster;
            if (slowerAction != null) slowerAction.performed -= OnSlower;
            if (pauseAction != null) pauseAction.performed -= OnPause;
            fasterAction = slowerAction = pauseAction = null;
        }

        private void OnFaster(InputAction.CallbackContext context) => TimeScale = timeScale * 2f;
        private void OnSlower(InputAction.CallbackContext context) => TimeScale = timeScale * 0.5f;
        private void OnPause(InputAction.CallbackContext context) => paused = !paused;

        /// <summary>左下角的時刻標籤：執行期建立的 UIDocument，不存進場景。只用 ASCII，避免缺字型。</summary>
        private void CreateClock()
        {
            if (!showClock || panelSettings == null) return;
            var go = new GameObject("__DayCycleClock") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            clockDocument = go.AddComponent<UIDocument>();
            clockDocument.panelSettings = panelSettings;
            clockDocument.sortingOrder = 10;
            // 放在造景狀態列（aq-status：bottom 16、約 28 px 高、橫跨整個寬度）上方，避免兩行文字重疊（AQ-119）；
            // 底色與狀態列相同，亮的缸底前面也看得清楚。
            clock = new Label();
            clock.pickingMode = PickingMode.Ignore;
            clock.style.position = Position.Absolute;
            clock.style.left = 16;
            clock.style.bottom = 52;
            clock.style.paddingLeft = clock.style.paddingRight = 12;
            clock.style.paddingTop = clock.style.paddingBottom = 5;
            clock.style.fontSize = 13;
            clock.style.color = new Color(238f / 255f, 242f / 255f, 240f / 255f, 0.8f);
            clock.style.backgroundColor = new Color(16f / 255f, 20f / 255f, 22f / 255f, 1f);
            clock.style.borderTopLeftRadius = clock.style.borderTopRightRadius =
                clock.style.borderBottomLeftRadius = clock.style.borderBottomRightRadius = 14;
            clockDocument.rootVisualElement.pickingMode = PickingMode.Ignore;
            clockDocument.rootVisualElement.Add(clock);
        }

        private void UpdateClock()
        {
            if (clock == null) return;
            var minutes = Mathf.FloorToInt(hour * 60f);
            clock.text = $"{minutes / 60:00}:{minutes % 60:00}  x{timeScale:0}{(paused ? "  paused" : string.Empty)}   [ ] speed  P pause";
        }
    }
}

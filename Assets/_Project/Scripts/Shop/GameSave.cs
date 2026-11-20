using System;
using System.Collections.Generic;
using System.IO;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Lighting;
using Aquarium.Recognition;
using Aquarium.Simulation;
using Aquarium.Tank;
using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>遊戲存檔的內容（AQ-116）。JsonUtility 序列化；欄位名稱就是存檔格式，改名要升版本。</summary>
    [Serializable]
    public sealed class GameSaveData
    {
        /// <summary>
        /// 2：加入委託進度（AQ-128）。3：魚的個體 ID、暱稱與入缸時間（AQ-126）。4：水草的生長進度（AQ-131，在造景資料中）。
        /// 5：相簿索引與攝影挑戰（AQ-130）。6：圖鑑（AQ-136）。
        /// 7：多魚缸（AQ-139）：上層欄位是目前使用的魚缸，其他魚缸的魚缸層資料在 tanks 中；金錢、委託、相簿、圖鑑屬於整個存檔。
        /// 8：魚缸的燈光外觀（AQ-158，照片重建的色溫與亮度）；舊存檔為預設燈光。
        /// 9：魚缸的底床（AQ-159，照片重建的底床素材與坡度）；舊存檔為場景原本的底床。
        /// 10：魚缸的尺寸與水位（AQ-160）；舊存檔為場景原本的 90×45×45 cm。
        /// 舊版存檔照常載入：委託與挑戰從頭開始，沒有 ID 的魚補發 ID，水草視為成株，只有一座「魚缸 1」。
        /// </summary>
        /// 11：燈具開關與定時（LampSchedule）；舊存檔為定時 05:30–19:30，與原本日夜曲線相同。
        public const int CurrentVersion = 11;

        public int version = CurrentVersion;
        public string savedAt;
        public int money;
        public List<InventoryEntry> inventory = new List<InventoryEntry>();
        public List<FishEntry> fish = new List<FishEntry>();
        public WaterQualityState water;
        public double elapsedHours;
        public float hour = 10f;
        public float timeScale = 60f;
        public bool paused;
        /// <summary>燈光外觀（版本 8，AQ-158）：白天色溫（0 = 日夜曲線原本的色溫）與強度倍率。</summary>
        public float lampKelvin;
        public float lampBrightness = 1f;
        /// <summary>燈具開關與定時（版本 11）；舊存檔的 set 為 false，讀檔時使用預設。</summary>
        public LampSchedule lampSchedule;
        /// <summary>底床（版本 9，AQ-159）：素材的 catalogId 與高度場的坡度；substrateFront 為 0 代表舊存檔（使用場景原本的底床）。</summary>
        public string substrateId;
        public float substrateFront;
        public float substrateBack;
        public float substrateExponent;
        public float substrateUndulation;
        /// <summary>缸體外部尺寸與水位（版本 10，AQ-160）；tankSize 為零代表舊存檔（使用場景原本的缸）。</summary>
        public Vector3 tankSize;
        public float waterLevel;
        public AquascapeLayout layout;
        /// <summary>死亡紀錄（AQ-122）；舊存檔沒有這個欄位時為空。</summary>
        public List<AquariumGame.DeathRecord> deaths = new List<AquariumGame.DeathRecord>();
        /// <summary>委託進度、完成與已領獎狀態（AQ-128）；舊存檔沒有這個欄位時為空。</summary>
        public List<CommissionBoard.CommissionState> commissions = new List<CommissionBoard.CommissionState>();
        /// <summary>相簿索引與已完成的攝影挑戰（AQ-130）；舊存檔沒有這些欄位時為空。</summary>
        public List<PhotoEntry> photos = new List<PhotoEntry>();
        public List<string> photoChallenges = new List<string>();
        /// <summary>圖鑑的發現與統計（版本 6，AQ-136）；舊存檔為空，依缸中內容重新發現。</summary>
        public List<Encyclopedia.EntryState> encyclopedia = new List<Encyclopedia.EntryState>();
        /// <summary>目前使用的魚缸（版本 7，AQ-139）；舊存檔為預設的「魚缸 1」。</summary>
        public string tankId = DefaultTankId;
        public string tankName = DefaultTankName;
        /// <summary>這個存檔的所有魚缸（依建立順序）；目前使用的那一座 state 為 null（資料就是上層欄位）。</summary>
        public List<TankRecord> tanks = new List<TankRecord>();

        public const string DefaultTankId = "tank-1";
        public const string DefaultTankName = "魚缸 1";

        /// <summary>一座魚缸的魚缸層資料（AQ-139）：庫存（含已安裝的設備）、魚、水質、時間、造景與死亡紀錄。</summary>
        [Serializable]
        public sealed class TankState
        {
            public List<InventoryEntry> inventory = new List<InventoryEntry>();
            public List<FishEntry> fish = new List<FishEntry>();
            public WaterQualityState water;
            public double elapsedHours;
            public float hour = 10f;
            public float timeScale = 60f;
            public bool paused;
            public float lampKelvin;
            public float lampBrightness = 1f;
            public LampSchedule lampSchedule;
            public string substrateId;
            public float substrateFront;
            public float substrateBack;
            public float substrateExponent;
            public float substrateUndulation;
            public Vector3 tankSize;
            public float waterLevel;
            public AquascapeLayout layout;
            public List<AquariumGame.DeathRecord> deaths = new List<AquariumGame.DeathRecord>();
        }

        [Serializable]
        public sealed class TankRecord
        {
            public string id;
            public string name;
            /// <summary>魚缸層資料；目前使用的魚缸為 null。</summary>
            public TankState state;
            /// <summary>最後離開時的魚數與水草數（UI 摘要）。</summary>
            public int fishCount;
            public int plantCount;
        }

        /// <summary>取出魚缸層資料（深複製）。</summary>
        public TankState ExtractTank()
        {
            var copy = JsonUtility.FromJson<GameSaveData>(JsonUtility.ToJson(this));
            return new TankState
            {
                inventory = copy.inventory, fish = copy.fish, water = copy.water, elapsedHours = copy.elapsedHours,
                hour = copy.hour, timeScale = copy.timeScale, paused = copy.paused, layout = copy.layout, deaths = copy.deaths,
                lampKelvin = copy.lampKelvin, lampBrightness = copy.lampBrightness, lampSchedule = copy.lampSchedule,
                substrateId = copy.substrateId, substrateFront = copy.substrateFront, substrateBack = copy.substrateBack,
                substrateExponent = copy.substrateExponent, substrateUndulation = copy.substrateUndulation,
                tankSize = copy.tankSize, waterLevel = copy.waterLevel,
            };
        }

        /// <summary>以魚缸層資料取代上層的魚缸欄位（帳戶層欄位不變）。</summary>
        public void InjectTank(TankState tank)
        {
            var copy = JsonUtility.FromJson<TankState>(JsonUtility.ToJson(tank));
            inventory = copy.inventory ?? new List<InventoryEntry>();
            fish = copy.fish ?? new List<FishEntry>();
            water = copy.water;
            elapsedHours = copy.elapsedHours;
            hour = copy.hour;
            timeScale = copy.timeScale;
            paused = copy.paused;
            lampKelvin = copy.lampKelvin;
            lampBrightness = copy.lampBrightness;
            lampSchedule = copy.lampSchedule;
            substrateId = copy.substrateId;
            substrateFront = copy.substrateFront;
            substrateBack = copy.substrateBack;
            substrateExponent = copy.substrateExponent;
            substrateUndulation = copy.substrateUndulation;
            tankSize = copy.tankSize;
            waterLevel = copy.waterLevel;
            layout = copy.layout ?? new AquascapeLayout();
            deaths = copy.deaths ?? new List<AquariumGame.DeathRecord>();
        }

        [Serializable]
        public struct InventoryEntry
        {
            /// <summary>商品 id（ProductDefinition.Id）。</summary>
            public string id;
            public int count;
        }

        [Serializable]
        public struct FishEntry
        {
            /// <summary>FishProfile 資產名稱。</summary>
            public string species;
            public Vector3 position;
            public Quaternion rotation;
            public int seed;
            public float health;
            /// <summary>健康持續低於死亡門檻的遊戲小時數（AQ-122）；舊存檔沒有這個欄位時為 0。</summary>
            public float lowHours;
            /// <summary>個體 ID（AQ-126）；舊存檔為空字串，讀檔時補發。</summary>
            public string individualId;
            public string nickname;
            /// <summary>入缸時的累計遊戲小時（AQ-127）；hasEnteredAt 為 false 代表開缸時就在（JSON 不能寫 NaN）。</summary>
            public bool hasEnteredAt;
            public double enteredAtHours;
        }
    }

    /// <summary>
    /// 遊戲存讀檔（AQ-116）：單一存檔槽 persistentDataPath/Game/&lt;slot&gt;.json，先寫暫存檔再替換。
    /// 內容：金錢、庫存、缸中的魚（物種、位置、種子、健康）、水質、遊戲時間與日夜時刻，以及造景（沿用 AquascapeLayout）。
    ///
    /// 進入 Play 時若有存檔，在其他元件的 Start 之前載入並取代場景中的示範內容；
    /// 之後在變動（金錢、庫存、造景、維護動作）後延遲寫入，並每分鐘寫一次（水質會隨時間變化）；
    /// 停止 Play（Editor 會觸發 Application.quitting）或結束遊戲時，在場景拆掉之前寫出。
    /// Game 場景的 AquascapeSave 關閉，造景只存在這裡，Aquascape／Showcase 的 layout.json 不受影響。
    /// 多存檔槽（AQ-138）：Play 開始時讀取 SaveSlots 索引，使用其中目前的槽；切換槽時先存再載入（空槽為起始狀態），不需要重新載入場景。
    /// 選單 Aquarium/Game/Clear Saved Game 刪除目前使用的槽，Clear All Saved Games 刪除所有槽與索引。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-300)]
    public sealed class GameSave : MonoBehaviour
    {
        public const string DefaultSlot = "game";

        [SerializeField] private AquariumGame game;
        [SerializeField] private WaterQuality quality;
        [SerializeField] private AquariumDayCycle dayCycle;
        [SerializeField] private AquascapeMode mode;
        [SerializeField] private AquascapeOperations operations;
        [SerializeField] private AquascapeHistory history;
        [Tooltip("委託（AQ-128）；留空時不存委託")]
        [SerializeField] private CommissionBoard commissions;
        [Tooltip("相簿（AQ-130）；留空時不存相簿")]
        [SerializeField] private PhotoAlbum album;
        [SerializeField] private Encyclopedia encyclopedia;
        [Tooltip("底床（AQ-159）：每座魚缸的底床素材與坡度一起存讀；留空時不存")]
        [SerializeField] private SubstrateHeightfield substrate;
        [Tooltip("辨識目錄（AQ-159）：以 catalogId 找底床素材")]
        [SerializeField] private RecognitionCatalog recognitionCatalog;
        [Tooltip("缸體尺寸（AQ-160）：每座魚缸的尺寸與水位一起存讀；留空時不存")]
        [SerializeField] private TankDimensions dimensions;
        [SerializeField] private string slot = DefaultSlot;
        [Tooltip("最後一次變動後等待多久才寫入（秒），合併連續操作")]
        [Min(0f)] [SerializeField] private float saveDelay = 1f;
        [Tooltip("定期存檔的間隔（秒，實際時間）：水質與魚的健康會隨時間變化")]
        [Min(5f)] [SerializeField] private float autosaveInterval = 60f;
        [SerializeField] private bool loadOnPlay = true;
        [Tooltip("使用存檔槽索引（AQ-138）：Play 開始時載入索引中目前使用的槽")]
        [SerializeField] private bool useSlotIndex = true;

        private bool dirty;
        private float dirtySince;
        private float lastSave;
        private bool subscribed;

        public string FilePath => PathFor(slot);

        /// <summary>
        /// 暫停存檔（AQ-170 照片重建的預覽）：預覽在目前的缸上原地顯示，暫停期間自動存檔、定期存檔與結束時的存檔都略過，
        /// 磁碟上的存檔維持預覽前的內容；結束預覽時還原或正式套用。
        /// </summary>
        public bool SavingSuspended { get; set; }

        // 照片重建（AQ-159）在這些系統上套用匯入的魚缸。
        public AquariumGame Game => game;
        public WaterQuality Quality => quality;
        public AquariumDayCycle DayCycle => dayCycle;
        public AquascapeOperations Operations => operations;
        public SubstrateHeightfield Substrate => substrate;
        public RecognitionCatalog RecognitionCatalog => recognitionCatalog;
        public TankDimensions Dimensions => dimensions;

        /// <summary>缸體尺寸（AQ-160）一起存讀。</summary>
        public void SetDimensions(TankDimensions tank) => dimensions = tank;

        /// <summary>目前底床素材的 catalogId（空字串 = 場景原本的底床）。</summary>
        private string substrateId = string.Empty;
        public bool HasPendingChanges => dirty;

        public static string PathFor(string slotName) => Path.Combine(SaveSlots.Root, slotName + ".json");

        /// <summary>目前使用的存檔槽（AQ-138）。</summary>
        public string Slot => slot;

        /// <summary>存檔槽索引（AQ-138）；Play 開始時讀取，沒有使用索引時為 null。</summary>
        public SaveSlotIndex Index { get; private set; }

        /// <summary>切換存檔槽、新增、改名或刪除後觸發（UI 重繪）。</summary>
        public event Action SlotsChanged;

        /// <summary>載入任何存檔之前的場景狀態（起始狀態）；空的存檔槽以它開始（AQ-138）。</summary>
        private GameSaveData pristine;

        // 多魚缸（AQ-139）：目前的魚缸與這個存檔的所有魚缸（目前的那一座 state 為 null）。
        private string tankId = GameSaveData.DefaultTankId;
        private List<GameSaveData.TankRecord> tanks = new List<GameSaveData.TankRecord>();

        public string TankId => tankId;
        public IReadOnlyList<GameSaveData.TankRecord> Tanks
        {
            get
            {
                EnsureCurrentTank();
                return tanks;
            }
        }

        /// <summary>切換、新增、改名或刪除魚缸後觸發。</summary>
        public event Action TanksChanged;

        public void Configure(AquariumGame aquariumGame, WaterQuality waterQuality, AquariumDayCycle cycle,
            AquascapeMode aquascapeMode, AquascapeOperations aquascapeOperations, AquascapeHistory aquascapeHistory)
        {
            game = aquariumGame;
            quality = waterQuality;
            dayCycle = cycle;
            mode = aquascapeMode;
            operations = aquascapeOperations;
            history = aquascapeHistory;
        }

        /// <summary>底床（AQ-159）一起存讀；catalog 用來以 catalogId 找底床素材。</summary>
        public void SetSubstrate(SubstrateHeightfield heightfield, RecognitionCatalog catalog)
        {
            substrate = heightfield;
            recognitionCatalog = catalog;
        }

        /// <summary>委託（AQ-128）一起存讀。</summary>
        public void SetCommissions(CommissionBoard board) => commissions = board;

        /// <summary>相簿（AQ-130）一起存讀。</summary>
        public void SetAlbum(PhotoAlbum photoAlbum) => album = photoAlbum;

        /// <summary>圖鑑（AQ-136）一起存讀。</summary>
        public void SetEncyclopedia(Encyclopedia book) => encyclopedia = book;

        private void OnEnable()
        {
            // 停止 Play（Editor）或結束遊戲時先存檔：此時場景還完整；到 OnDisable 時其他物件可能已經拆掉。
            Application.quitting -= OnQuitting;
            Application.quitting += OnQuitting;
            if (subscribed || game == null) return;
            game.Wallet.Changed += OnMoney;
            game.Inventory.Changed += OnInventory;
            if (operations != null) operations.Performed += OnOperation;
            if (history != null) history.Applied += OnHistory;
            if (quality != null) quality.ActionApplied += OnAction;
            if (commissions != null) commissions.Changed += OnCommissions;
            if (album != null) album.Changed += OnCommissions;
            if (encyclopedia != null) encyclopedia.Unlocked += OnCommissions;
            FishAgent.NicknameChanged += OnNickname;
            subscribed = true;
        }

        private void OnDisable()
        {
            if (subscribed && game != null)
            {
                game.Wallet.Changed -= OnMoney;
                game.Inventory.Changed -= OnInventory;
                if (operations != null) operations.Performed -= OnOperation;
                if (history != null) history.Applied -= OnHistory;
                if (quality != null) quality.ActionApplied -= OnAction;
                if (commissions != null) commissions.Changed -= OnCommissions;
                if (album != null) album.Changed -= OnCommissions;
                if (encyclopedia != null) encyclopedia.Unlocked -= OnCommissions;
                FishAgent.NicknameChanged -= OnNickname;
            }
            subscribed = false;
            Application.quitting -= OnQuitting;
        }

        private void OnQuitting()
        {
            if (Application.isPlaying && isActiveAndEnabled && !SavingSuspended) SaveNow();
        }

        private void Start()
        {
            lastSave = Time.unscaledTime;
            if (!Application.isPlaying || !loadOnPlay) return;
            CapturePristine();
            if (useSlotIndex)
            {
                Index = SaveSlots.LoadIndex();
                slot = Index.active;
            }
            if (File.Exists(FilePath)) LoadSlotFile(slot);
            dirty = false;
        }

        /// <summary>記下目前（尚未載入存檔）的場景狀態作為起始狀態（驗證也直接呼叫）。</summary>
        public void CapturePristine() => pristine = Capture();

        /// <summary>
        /// 載入一個槽的存檔並取代目前狀態；讀取失敗時把檔案備份成 .corrupt-時間.json、在索引標記，並回到起始狀態，
        /// 避免下一次自動存檔覆寫損壞的原檔。回傳是否成功載入。
        /// </summary>
        private bool LoadSlotFile(string id)
        {
            var path = PathFor(id);
            try
            {
                var data = Read(path);
                if (data == null) return false;
                var skipped = Apply(data);
                Debug.Log($"[AQ-116] 載入遊戲存檔：金錢 {data.money}、{data.inventory.Count} 項庫存、{data.fish.Count} 條魚、" +
                          $"造景 {data.layout?.hardscape.Count ?? 0} 件／水草 {data.layout?.plants.Count ?? 0} 株" +
                          (skipped > 0 ? $"（略過 {skipped} 項）" : string.Empty) + $"｜{path}");
                return true;
            }
            catch (Exception exception)
            {
                var backup = Path.Combine(Path.GetDirectoryName(path), $"{id}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
                try
                {
                    File.Move(path, backup);
                }
                catch (Exception)
                {
                    backup = null;
                }
                var info = Index?.Find(id);
                if (info != null) info.corrupt = true;
                if (pristine != null) ApplyNewGame();
                Debug.LogWarning($"[AQ-138] 遊戲存檔讀取失敗，使用起始狀態：{exception.Message}" + (backup != null ? $"｜原檔備份為 {backup}" : string.Empty));
                game?.Notify("存檔讀取失敗：原檔已備份，這個存檔從起始狀態開始");
                return false;
            }
        }

        /// <summary>以起始狀態取代目前狀態（新的或損壞的存檔槽），並重新同步缸中內容與庫存。</summary>
        private void ApplyNewGame()
        {
            Apply(JsonUtility.FromJson<GameSaveData>(JsonUtility.ToJson(pristine)));
            if (game != null) game.SyncLivestock();
            if (operations != null && operations.Stock is AquascapeStock stock) stock.SyncPlaced();
        }

        /// <summary>
        /// 切換到另一個存檔槽（AQ-138）：先存目前的槽，再載入目標槽（沒有存檔時為起始狀態），並立刻寫出目標槽與索引。
        /// 拖曳或筆刷進行中、或沒有索引時不切換。回傳是否切換。
        /// </summary>
        public bool SwitchTo(string id)
        {
            if (Index == null || Index.Find(id) == null || id == slot) return false;
            if (operations != null && (operations.InGesture || operations.InStroke)) return false;
            SaveNow();
            slot = id;
            Index.active = id;
            // 損壞的存檔在 LoadSlotFile 中備份並回到起始狀態。
            if (File.Exists(FilePath)) LoadSlotFile(id);
            else if (pristine != null) ApplyNewGame();
            SaveNow();
            SlotsChanged?.Invoke();
            return true;
        }

        /// <summary>新增一個空的存檔槽並切換過去（從起始狀態開始）。</summary>
        public SaveSlotInfo CreateSlot(string name = null)
        {
            if (Index == null) return null;
            var info = SaveSlots.Create(Index, name);
            SaveSlots.WriteIndex(Index);
            if (!SwitchTo(info.id)) SlotsChanged?.Invoke();
            return info;
        }

        public bool RenameSlot(string id, string name)
        {
            if (Index == null || !SaveSlots.Rename(Index, id, name)) return false;
            SaveSlots.WriteIndex(Index);
            SlotsChanged?.Invoke();
            return true;
        }

        /// <summary>刪除存檔槽與它的檔案；目前使用中的槽不能刪除。</summary>
        public bool DeleteSlot(string id)
        {
            if (Index == null || !SaveSlots.Delete(Index, id)) return false;
            SaveSlots.WriteIndex(Index);
            SlotsChanged?.Invoke();
            return true;
        }

        private void EnsureCurrentTank()
        {
            if (tanks.Find(t => t.id == tankId) == null)
                tanks.Insert(0, new GameSaveData.TankRecord { id = tankId, name = GameSaveData.DefaultTankName });
        }

        /// <summary>
        /// 新魚缸（AQ-139）：沒有魚與造景、起始水質與時間，庫存只有新遊戲附贈的設備（起始狀態的庫存，載入前尚未計入示範內容）。
        /// </summary>
        private GameSaveData.TankState NewTankState()
        {
            var state = pristine != null ? pristine.ExtractTank() : new GameSaveData.TankState();
            state.fish.Clear();
            state.deaths.Clear();
            state.layout = new AquascapeLayout();
            return state;
        }

        /// <summary>
        /// 切換魚缸（AQ-139）：把目前魚缸的魚缸層資料收進清單，再原地套用目標魚缸（帳戶層的金錢、委託、相簿、圖鑑不變），
        /// 重新同步活體與造景庫存後立即存檔。拖曳或筆刷進行中不切換。
        /// </summary>
        public bool SwitchTank(string id)
        {
            EnsureCurrentTank();
            var target = tanks.Find(t => t.id == id);
            if (target == null || id == tankId) return false;
            if (operations != null && (operations.InGesture || operations.InStroke)) return false;
            var data = Capture();
            var current = tanks.Find(t => t.id == tankId);
            current.state = data.ExtractTank();
            current.fishCount = data.fish.Count;
            current.plantCount = data.layout?.plants.Count ?? 0;
            data.InjectTank(target.state ?? NewTankState());
            data.tankId = target.id;
            data.tankName = target.name;
            data.tanks = new List<GameSaveData.TankRecord>(tanks);
            target.state = null;
            ApplySynced(data, Application.isPlaying || Index != null);
            TanksChanged?.Invoke();
            return true;
        }

        /// <summary>
        /// 原地套用一份存檔資料，再依缸中的魚與造景同步活體與造景的庫存；save 為 true 時立即存檔。
        /// 切換魚缸、照片重建的匯入與還原（AQ-159）共用。
        /// </summary>
        public int ApplySynced(GameSaveData data, bool save)
        {
            var skipped = Apply(data);
            if (game != null) game.SyncLivestock();
            if (operations != null && operations.Stock is AquascapeStock stock) stock.SyncPlaced();
            if (save) SaveNow();
            return skipped;
        }

        /// <summary>新增一座空魚缸並切換過去。</summary>
        public GameSaveData.TankRecord CreateTank(string name = null)
        {
            EnsureCurrentTank();
            string id;
            do id = "tank-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            while (tanks.Exists(t => t.id == id));
            var record = new GameSaveData.TankRecord { id = id, name = SaveSlots.SanitizeName(name, $"魚缸 {tanks.Count + 1}"), state = NewTankState() };
            tanks.Add(record);
            SwitchTank(id);
            return record;
        }

        public bool RenameTank(string id, string name)
        {
            var record = Tanks is List<GameSaveData.TankRecord> list ? list.Find(t => t.id == id) : null;
            if (record == null) return false;
            record.name = SaveSlots.SanitizeName(name, record.name);
            MarkDirty();
            TanksChanged?.Invoke();
            return true;
        }

        /// <summary>刪除魚缸（連同它的魚、造景與庫存）；目前使用的魚缸不能刪除。</summary>
        public bool DeleteTank(string id)
        {
            EnsureCurrentTank();
            if (id == tankId) return false;
            var removed = tanks.RemoveAll(t => t.id == id) > 0;
            if (!removed) return false;
            MarkDirty();
            TanksChanged?.Invoke();
            return true;
        }

        /// <summary>以指定的索引使用存檔槽（驗證用，不經過 Play 的 Start）。</summary>
        public void UseIndex(SaveSlotIndex index)
        {
            Index = index;
            slot = index.active;
        }

        private void OnMoney(int money) => MarkDirty();
        private void OnInventory(string id, int count) => MarkDirty();
        private void OnOperation(AquascapeOperation operation) { MarkDirty(); Wallpaper.WallpaperChangeBus.Notify(); }
        private void OnHistory(string description) { MarkDirty(); Wallpaper.WallpaperChangeBus.Notify(); }
        private void OnAction(string action) { MarkDirty(); Wallpaper.WallpaperChangeBus.Notify(); }
        private void OnCommissions() => MarkDirty();
        private void OnNickname(FishAgent fish) => MarkDirty();

        private void MarkDirty()
        {
            if (!Application.isPlaying) return;
            dirty = true;
            dirtySince = Time.unscaledTime;
        }

        private void Update()
        {
            var due = dirty && Time.unscaledTime - dirtySince >= saveDelay;
            var periodic = Time.unscaledTime - lastSave >= autosaveInterval;
            if (!due && !periodic) return;
            // 拖曳或筆刷進行中先不寫，等操作結束。
            if (operations != null && (operations.InGesture || operations.InStroke)) return;
            SaveNow();
        }

        public void SaveNow()
        {
            if (!SavingSuspended && !TrySaveNow(out var error))
                Debug.LogWarning($"[AQ-116] 遊戲存檔寫入失敗：{error}");
        }

        /// <summary>立即存檔並回報實際寫入結果；失敗時保留待存狀態，稍後可以重試（AQ-171）。</summary>
        public bool TrySaveNow(out string error)
        {
            error = null;
            if (SavingSuspended)
            {
                error = "預覽期間暫停存檔";
                return false;
            }
            try
            {
                var data = Capture();
                Write(FilePath, data);
                // 更新存檔槽的摘要（AQ-138）。
                var info = Index?.Find(slot);
                if (info != null)
                {
                    SaveSlots.Summarize(info, data);
                    info.corrupt = false;
                    SaveSlots.WriteIndex(Index);
                }
                dirty = false;
                lastSave = Time.unscaledTime;
                return true;
            }
            catch (Exception exception)
            {
                dirty = true;
                dirtySince = lastSave = Time.unscaledTime;
                error = exception.Message;
                return false;
            }
        }

        /// <summary>擷取目前的遊戲狀態。</summary>
        // 自訂魚（Fish Studio）的模型包不在時，原樣保留這些魚與庫存，下次存檔寫回；模型包回來後即可恢復，不因暫時缺包而遺失。
        private readonly List<GameSaveData.FishEntry> unresolvedCustomFish = new List<GameSaveData.FishEntry>();
        private readonly List<GameSaveData.InventoryEntry> unresolvedCustomInventory = new List<GameSaveData.InventoryEntry>();
        private static bool IsCustomSpecies(string species) => species != null && species.StartsWith(Aquarium.CustomFish.CustomFishManifest.ProfilePrefix, StringComparison.Ordinal);
        private static bool IsCustomProduct(string id) => id != null && id.StartsWith(Aquarium.CustomFish.CustomFishManifest.ProductPrefix, StringComparison.Ordinal);

        public GameSaveData Capture()
        {
            var data = new GameSaveData { savedAt = DateTime.UtcNow.ToString("o") };
            if (game != null)
            {
                data.money = game.Wallet.Money;
                foreach (var pair in game.Inventory.Items)
                    data.inventory.Add(new GameSaveData.InventoryEntry { id = pair.Key, count = pair.Value });
                foreach (var kept in unresolvedCustomInventory)
                    if (!game.Inventory.Items.ContainsKey(kept.id)) data.inventory.Add(kept);
                data.inventory.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
                var school = game.Spawner != null ? game.Spawner.School : null;
                if (school != null)
                    for (var i = 0; i < school.Count; i++)
                    {
                        var fish = school.FishAt(i);
                        if (fish == null || !fish.TryGetComponent<FishAgent>(out var agent) || agent.Profile == null) continue;
                        data.fish.Add(new GameSaveData.FishEntry
                        {
                            species = agent.Profile.name,
                            position = fish.position,
                            rotation = fish.rotation,
                            seed = agent.Seed,
                            health = fish.TryGetComponent<FishHealth>(out var health) ? health.Value : 1f,
                            lowHours = health != null ? health.LowHours : 0f,
                            individualId = agent.EnsureId(),
                            nickname = agent.Nickname,
                            hasEnteredAt = !double.IsNaN(agent.EnteredAtHours),
                            enteredAtHours = double.IsNaN(agent.EnteredAtHours) ? 0.0 : agent.EnteredAtHours,
                        });
                    }
                data.fish.AddRange(unresolvedCustomFish);
                data.deaths.AddRange(game.Deaths);
            }
            if (commissions != null) data.commissions = commissions.Capture();
            if (album != null) album.Capture(data.photos, data.photoChallenges);
            if (encyclopedia != null) data.encyclopedia = encyclopedia.Capture();
            if (quality != null)
            {
                data.water = quality.State;
                data.elapsedHours = quality.ElapsedHours;
            }
            if (dayCycle != null)
            {
                data.hour = dayCycle.Hour;
                data.timeScale = dayCycle.TimeScale;
                data.paused = dayCycle.Paused;
                data.lampKelvin = dayCycle.LampKelvin;
                data.lampBrightness = dayCycle.LampBrightness;
                data.lampSchedule = dayCycle.Schedule;
            }
            if (dimensions != null)
            {
                data.tankSize = dimensions.OuterSize;
                data.waterLevel = dimensions.WaterLevel01;
            }
            if (substrate != null)
            {
                data.substrateId = substrateId;
                data.substrateFront = substrate.FrontHeight;
                data.substrateBack = substrate.BackHeight;
                data.substrateExponent = substrate.SlopeExponent;
                data.substrateUndulation = substrate.Undulation;
            }
            if (operations != null) data.layout = AquascapeLayout.Capture(operations.HardscapeRoot, operations.Plants);
            // 多魚缸（AQ-139）。
            EnsureCurrentTank();
            data.tankId = tankId;
            data.tankName = tanks.Find(t => t.id == tankId).name;
            foreach (var tank in tanks)
                data.tanks.Add(new GameSaveData.TankRecord
                {
                    id = tank.id,
                    name = tank.name,
                    state = tank.id == tankId ? null : JsonUtility.FromJson<GameSaveData.TankState>(JsonUtility.ToJson(tank.state)),
                    fishCount = tank.id == tankId ? data.fish.Count : tank.fishCount,
                    plantCount = tank.id == tankId ? data.layout?.plants.Count ?? 0 : tank.plantCount,
                });
            return data;
        }

        /// <summary>
        /// 以存檔取代目前的遊戲狀態：造景、魚、水質、時間、金錢與庫存（庫存最後設定，設備依它切換）。
        /// 找不到的商品、魚的物種、造景 Profile 略過並記 Warning，回傳略過的項目數。
        /// </summary>
        public int Apply(GameSaveData data)
        {
            var skipped = 0;
            // 缸體尺寸與底床先套用：造景與水草的位置是貼在這座缸的底床上（AQ-159、AQ-160）。
            ApplyTankSize(data);
            ApplySubstrate(data);
            if (data.layout != null && operations != null)
            {
                skipped += data.layout.Apply(mode != null ? mode.Catalog : null, operations.School, operations.HardscapeRoot, operations.Plants);
                if (history != null) history.Clear();
            }

            if (game != null && game.Spawner != null)
            {
                var spawner = game.Spawner;
                var school = spawner.School;
                var profiles = new Dictionary<string, FishProfile>();
                if (game.Catalog != null)
                    foreach (var product in game.Catalog.Products)
                        if (product != null && product.Fish != null) profiles[product.Fish.name] = product.Fish;
                // 場景中原本的魚（示範魚）也列入可用的物種，再全部移除。
                for (var i = 0; i < school.Count; i++)
                {
                    var fish = school.FishAt(i);
                    if (fish != null && fish.TryGetComponent<FishAgent>(out var existing) && existing.Profile != null)
                        profiles.TryAdd(existing.Profile.name, existing.Profile);
                }
                spawner.RemoveAll();
                unresolvedCustomFish.Clear();
                var missing = new HashSet<string>();
                foreach (var entry in data.fish)
                {
                    if (entry.species == null || !profiles.TryGetValue(entry.species, out var profile))
                    {
                        skipped++;
                        if (IsCustomSpecies(entry.species)) unresolvedCustomFish.Add(entry);
                        if (missing.Add(entry.species ?? string.Empty)) Debug.LogWarning($"[AQ-116] 遊戲存檔：找不到魚的物種「{entry.species}」，略過。");
                        continue;
                    }
                    var agent = spawner.Spawn(profile, entry.position, entry.rotation, entry.seed);
                    if (agent == null) { skipped++; continue; }
                    var health = agent.GetComponent<FishHealth>() ?? agent.gameObject.AddComponent<FishHealth>();
                    health.Value = entry.health;
                    health.LowHours = entry.lowHours;
                    agent.IndividualId = entry.individualId ?? string.Empty;
                    agent.EnsureId();
                    agent.SetNickname(entry.nickname);
                    agent.EnteredAtHours = entry.hasEnteredAt ? entry.enteredAtHours : double.NaN;
                }
            }

            if (quality != null)
            {
                quality.State = data.water;
                quality.RestoreElapsedHours(data.elapsedHours);
                foreach (var appearance in FindObjectsByType<WaterAppearance>()) appearance.Snap();
            }
            if (dayCycle != null)
            {
                dayCycle.TimeScale = data.timeScale;
                dayCycle.Paused = data.paused;
                dayCycle.Hour = data.hour;
                // 燈光外觀（版本 8）：舊存檔沒有欄位時為預設（0, 1）；SetLampLook 會一併套用。
                dayCycle.SetLampLook(data.lampKelvin, data.version < 8 ? 1f : data.lampBrightness);
                // 燈具開關（版本 11）：舊存檔沒有設定（set = false）時為預設定時 05:30–19:30。
                dayCycle.SetSchedule(data.lampSchedule.set ? data.lampSchedule : LampSchedule.Default);
            }

            if (game != null)
            {
                game.Wallet.Set(data.money);
                game.Inventory.Clear();
                unresolvedCustomInventory.Clear();
                var missing = new HashSet<string>();
                foreach (var entry in data.inventory)
                {
                    if (game.Catalog == null || !game.Catalog.TryGet(entry.id, out _))
                    {
                        skipped++;
                        if (IsCustomProduct(entry.id)) unresolvedCustomInventory.Add(entry);
                        if (missing.Add(entry.id ?? string.Empty)) Debug.LogWarning($"[AQ-116] 遊戲存檔：找不到商品「{entry.id}」，略過。");
                        continue;
                    }
                    game.Inventory.SetCount(entry.id, entry.count);
                }
                game.Deaths.Clear();
                if (data.deaths != null) game.Deaths.AddRange(data.deaths);
            }
            if (commissions != null) commissions.Restore(data.commissions);
            if (album != null) album.Restore(data.photos, data.photoChallenges);
            if (encyclopedia != null) encyclopedia.Restore(data.encyclopedia);
            // 多魚缸（AQ-139）：舊存檔只有一座預設魚缸。
            tankId = string.IsNullOrEmpty(data.tankId) ? GameSaveData.DefaultTankId : data.tankId;
            tanks = data.tanks != null ? new List<GameSaveData.TankRecord>(data.tanks) : new List<GameSaveData.TankRecord>();
            tanks.RemoveAll(t => t == null || string.IsNullOrEmpty(t.id) || (t.id != tankId && t.state == null));
            var current = tanks.Find(t => t.id == tankId);
            if (current == null) tanks.Insert(0, new GameSaveData.TankRecord { id = tankId, name = string.IsNullOrEmpty(data.tankName) ? GameSaveData.DefaultTankName : data.tankName });
            else current.state = null;
            Wallpaper.WallpaperChangeBus.Notify();
            return skipped;
        }

        /// <summary>缸體尺寸（版本 10）：舊存檔（tankSize 為零）使用起始狀態（場景原本）的缸。</summary>
        private void ApplyTankSize(GameSaveData data)
        {
            if (dimensions == null) return;
            var source = data.tankSize.sqrMagnitude > 0f ? data : pristine != null && pristine.tankSize.sqrMagnitude > 0f ? pristine : null;
            if (source == null) return;
            dimensions.Resize(source.tankSize, source.waterLevel);
        }

        /// <summary>
        /// 底床（版本 9）：坡度與素材。舊存檔（substrateFront 為 0）使用起始狀態（場景原本）的底床，
        /// 從照片重建的魚缸切回舊魚缸時底床也會恢復。坡度不變時不重建網格。
        /// </summary>
        private void ApplySubstrate(GameSaveData data)
        {
            if (substrate == null) return;
            var source = data.substrateFront > 0f ? data : pristine != null && pristine.substrateFront > 0f ? pristine : null;
            if (source == null) return;
            if (!Mathf.Approximately(substrate.FrontHeight, source.substrateFront) || !Mathf.Approximately(substrate.BackHeight, source.substrateBack) ||
                !Mathf.Approximately(substrate.SlopeExponent, source.substrateExponent) || !Mathf.Approximately(substrate.Undulation, source.substrateUndulation))
                substrate.ConfigureSlope(source.substrateFront, source.substrateBack, source.substrateExponent, source.substrateUndulation);
            substrateId = source.substrateId ?? string.Empty;
            // 沒有指定素材時是場景原本的水草泥：清掉覆寫，回到材質本身的外觀。
            var renderer = substrate.GetComponent<Renderer>();
            var profile = !string.IsNullOrEmpty(substrateId) && recognitionCatalog != null ? recognitionCatalog.ResolveProfile<SubstrateProfile>(substrateId) : null;
            if (profile != null) profile.ApplyTo(renderer);
            else if (renderer != null) renderer.SetPropertyBlock(null);
        }

        /// <summary>寫入 JSON：先寫同目錄的暫存檔，再替換正式檔。</summary>
        public static void Write(string path, GameSaveData data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonUtility.ToJson(data));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }

        /// <summary>讀取 JSON；版本比目前程式新時不載入（回傳 null 並記 Warning）。</summary>
        public static GameSaveData Read(string path)
        {
            var data = JsonUtility.FromJson<GameSaveData>(File.ReadAllText(path));
            if (data == null) return null;
            if (data.version > GameSaveData.CurrentVersion)
            {
                Debug.LogWarning($"[AQ-116] 遊戲存檔版本 {data.version} 比程式支援的 {GameSaveData.CurrentVersion} 新，不載入。");
                return null;
            }
            return data;
        }

        /// <summary>刪除存檔（含暫存檔）；回傳是否有檔案被刪除。</summary>
        public static bool Delete(string slotName = DefaultSlot)
        {
            var path = PathFor(slotName);
            var existed = File.Exists(path);
            if (existed) File.Delete(path);
            if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
            return existed;
        }
    }
}

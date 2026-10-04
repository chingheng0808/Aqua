using System;
using System.Collections.Generic;
using System.IO;
using Aquarium.Aquascape;
using Aquarium.Fish;
using Aquarium.Lighting;
using Aquarium.Simulation;
using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>遊戲存檔的內容（AQ-116）。JsonUtility 序列化；欄位名稱就是存檔格式，改名要升版本。</summary>
    [Serializable]
    public sealed class GameSaveData
    {
        /// <summary>
        /// 2：加入委託進度（AQ-128）。3：魚的個體 ID、暱稱與入缸時間（AQ-126）。4：水草的生長進度（AQ-131，在造景資料中）。
        /// 5：相簿索引與攝影挑戰（AQ-130）。
        /// 舊版存檔照常載入：委託與挑戰從頭開始，沒有 ID 的魚補發 ID，水草視為成株。
        /// </summary>
        public const int CurrentVersion = 6;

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
            if (Application.isPlaying && isActiveAndEnabled) SaveNow();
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

        /// <summary>以指定的索引使用存檔槽（驗證用，不經過 Play 的 Start）。</summary>
        public void UseIndex(SaveSlotIndex index)
        {
            Index = index;
            slot = index.active;
        }

        private void OnMoney(int money) => MarkDirty();
        private void OnInventory(string id, int count) => MarkDirty();
        private void OnOperation(AquascapeOperation operation) => MarkDirty();
        private void OnHistory(string description) => MarkDirty();
        private void OnAction(string action) => MarkDirty();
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
            dirty = false;
            lastSave = Time.unscaledTime;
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
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[AQ-116] 遊戲存檔寫入失敗：{exception.Message}");
            }
        }

        /// <summary>擷取目前的遊戲狀態。</summary>
        public GameSaveData Capture()
        {
            var data = new GameSaveData { savedAt = DateTime.UtcNow.ToString("o") };
            if (game != null)
            {
                data.money = game.Wallet.Money;
                foreach (var pair in game.Inventory.Items)
                    data.inventory.Add(new GameSaveData.InventoryEntry { id = pair.Key, count = pair.Value });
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
            }
            if (operations != null) data.layout = AquascapeLayout.Capture(operations.HardscapeRoot, operations.Plants);
            return data;
        }

        /// <summary>
        /// 以存檔取代目前的遊戲狀態：造景、魚、水質、時間、金錢與庫存（庫存最後設定，設備依它切換）。
        /// 找不到的商品、魚的物種、造景 Profile 略過並記 Warning，回傳略過的項目數。
        /// </summary>
        public int Apply(GameSaveData data)
        {
            var skipped = 0;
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
                var missing = new HashSet<string>();
                foreach (var entry in data.fish)
                {
                    if (entry.species == null || !profiles.TryGetValue(entry.species, out var profile))
                    {
                        skipped++;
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
                dayCycle.Apply();
            }

            if (game != null)
            {
                game.Wallet.Set(data.money);
                game.Inventory.Clear();
                var missing = new HashSet<string>();
                foreach (var entry in data.inventory)
                {
                    if (game.Catalog == null || !game.Catalog.TryGet(entry.id, out _))
                    {
                        skipped++;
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
            return skipped;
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

using System;
using System.IO;
using UnityEngine;

namespace Aquarium.Aquascape
{
    /// <summary>
    /// 造景自動存讀檔（AQ-72）：進入 Play 時若有存檔就載入並取代場景中的示範造景；
    /// 每次造景操作（含復原、重做）後延遲存檔，連續操作合併成一次寫入；停止 Play 時把尚未寫入的變更寫出。
    ///
    /// 存檔位於 <c>persistentDataPath/Aquascape/&lt;slot&gt;.json</c>，先寫暫存檔再替換，寫到一半中斷也不會損壞舊檔。
    /// 選單 Aquarium/Aquascape/Clear Saved Layout 刪除存檔，下次 Play 回到示範造景。
    /// 只在 Play 中存讀檔；編輯模式的驗證直接呼叫 <see cref="Write"/>／<see cref="Read"/>。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AquascapeSave : MonoBehaviour
    {
        public const string DefaultSlot = "layout";

        [SerializeField] private AquascapeMode mode;
        [SerializeField] private AquascapeOperations operations;
        [SerializeField] private AquascapeHistory history;
        [Tooltip("存檔槽名稱（檔名）；階段 8 的多存檔槽以此區分")]
        [SerializeField] private string slot = DefaultSlot;
        [Tooltip("最後一次變更後等待多久才寫入（秒），合併連續操作")]
        [Min(0f)] [SerializeField] private float saveDelay = 1f;
        [SerializeField] private bool loadOnPlay = true;

        private bool dirty;
        private float dirtySince;

        public string FilePath => PathFor(slot);
        public bool HasPendingChanges => dirty;

        public static string PathFor(string slotName) =>
            Path.Combine(Application.persistentDataPath, "Aquascape", slotName + ".json");

        public void Configure(AquascapeMode aquascapeMode, AquascapeOperations aquascapeOperations, AquascapeHistory aquascapeHistory)
        {
            mode = aquascapeMode;
            operations = aquascapeOperations;
            history = aquascapeHistory;
        }

        private void OnEnable()
        {
            if (mode == null) mode = AquascapeMode.Current;
            if (operations == null) operations = GetComponent<AquascapeOperations>();
            if (history == null) history = GetComponent<AquascapeHistory>();
            if (operations != null) operations.Performed += OnPerformed;
            if (history != null) history.Applied += OnHistoryApplied;
        }

        private void OnDisable()
        {
            if (operations != null) operations.Performed -= OnPerformed;
            if (history != null) history.Applied -= OnHistoryApplied;
            // 停止 Play 時元件會被停用：把尚未寫入的變更寫出。
            if (dirty && Application.isPlaying) SaveNow();
        }

        private void Start()
        {
            if (!Application.isPlaying || !loadOnPlay || !File.Exists(FilePath)) return;
            try
            {
                var layout = Read(FilePath);
                if (layout == null) return;
                var skipped = Load(layout);
                Debug.Log($"[AQ-72] 載入造景存檔：{layout.hardscape.Count} 件造景物、{layout.plants.Count} 株水草" +
                          (skipped > 0 ? $"（略過 {skipped} 項）" : string.Empty) + $"｜{FilePath}");
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[AQ-72] 造景存檔讀取失敗，保留示範造景：{exception.Message}");
            }
        }

        private void OnPerformed(AquascapeOperation operation) => MarkDirty();
        private void OnHistoryApplied(string description) => MarkDirty();

        private void MarkDirty()
        {
            if (!Application.isPlaying) return;
            dirty = true;
            dirtySince = Time.unscaledTime;
        }

        private void Update()
        {
            if (!dirty || Time.unscaledTime - dirtySince < saveDelay) return;
            // 拖曳或筆刷進行中先不寫，等操作結束。
            if (operations != null && (operations.InGesture || operations.InStroke)) return;
            SaveNow();
        }

        /// <summary>以存檔取代目前的造景，並清除復原歷史。回傳略過的項目數。</summary>
        public int Load(AquascapeLayout layout)
        {
            if (operations == null) return 0;
            var skipped = layout.Apply(mode != null ? mode.Catalog : null, operations.School, operations.HardscapeRoot, operations.Plants);
            if (history != null) history.Clear();
            dirty = false;
            return skipped;
        }

        public void SaveNow()
        {
            dirty = false;
            if (operations == null) return;
            try
            {
                Write(FilePath, AquascapeLayout.Capture(operations.HardscapeRoot, operations.Plants));
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[AQ-72] 造景存檔寫入失敗：{exception.Message}");
            }
        }

        /// <summary>寫入 JSON：先寫同目錄的暫存檔，再替換正式檔。</summary>
        public static void Write(string path, AquascapeLayout layout)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonUtility.ToJson(layout));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }

        /// <summary>讀取 JSON；版本比目前程式新時不載入（回傳 null 並記 Warning）。</summary>
        public static AquascapeLayout Read(string path)
        {
            var layout = JsonUtility.FromJson<AquascapeLayout>(File.ReadAllText(path));
            if (layout == null) return null;
            if (layout.version > AquascapeLayout.CurrentVersion)
            {
                Debug.LogWarning($"[AQ-72] 造景存檔版本 {layout.version} 比程式支援的 {AquascapeLayout.CurrentVersion} 新，不載入。");
                return null;
            }
            return layout;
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

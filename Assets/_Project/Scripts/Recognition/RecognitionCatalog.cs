using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aquarium.Recognition
{
    /// <summary>
    /// 照片重建的辨識目錄（AQ-154）：Unity 與辨識服務共用的 catalogId 清單，由 Build Content 產生，重跑結果一致。
    ///
    /// 每個項目是一種具體的魚、水草、造景材料、底床，或是類群通用項目（generic）。
    /// 通用項目沒有自己的素材，以同類群的既有項目替代（standInId），讓辨識不到確切物種時仍能重建。
    /// 同一種造景材料的多個變體（例如青龍石 1～3）共用一個 catalogId，profiles 列出所有變體，匯入時以 seed 選擇。
    /// </summary>
    [CreateAssetMenu(menuName = "Aquarium/Recognition Catalog", fileName = "RecognitionCatalog")]
    public sealed class RecognitionCatalog : ScriptableObject
    {
        [Serializable]
        public sealed class Entry
        {
            public string catalogId;
            public RecognitionKind kind;
            /// <summary>顯示名稱（繁體中文，取自商品或 Profile）。</summary>
            public string displayName;
            public string taxonGroup;
            public string description;
            public RecognitionLayer layer;
            /// <summary>類群通用項目：以 standInId 的素材替代。</summary>
            public bool generic;
            public string standInId;
            /// <summary>以替代品近似的理由（通用項目）。</summary>
            public string standInReason;
            /// <summary>具體項目的素材：FishProfile、PlantProfile、HardscapeProfile（所有變體）或 SubstrateProfile。通用項目為空。</summary>
            public UnityEngine.Object[] profiles = Array.Empty<UnityEngine.Object>();
        }

        [Tooltip("目錄版本（YYYY.MM.序號）；辨識服務與 SceneDraft 以此確認雙方的目錄一致")]
        [SerializeField] private string catalogVersion = "2026.10.1";
        [SerializeField] private Entry[] entries = Array.Empty<Entry>();

        [NonSerialized] private Dictionary<string, Entry> lookup;

        public string CatalogVersion => catalogVersion;
        public IReadOnlyList<Entry> Entries => entries;

        /// <summary>依 catalogId 找項目（不解析替代）。</summary>
        public bool TryGet(string catalogId, out Entry entry)
        {
            if (lookup == null || lookup.Count != entries.Length)
            {
                lookup = new Dictionary<string, Entry>(StringComparer.Ordinal);
                foreach (var e in entries)
                    if (e != null && !string.IsNullOrEmpty(e.catalogId)) lookup[e.catalogId] = e;
            }
            entry = null;
            return catalogId != null && lookup.TryGetValue(catalogId, out entry);
        }

        /// <summary>
        /// 解析成實際使用的具體項目：通用項目沿 standInId 找到具體項目（最多 4 層，避免循環）。
        /// substituted 表示結果是替代品（驗證報告列為「資訊」）。
        /// </summary>
        public bool TryResolve(string catalogId, out Entry concrete, out bool substituted)
        {
            substituted = false;
            concrete = null;
            if (!TryGet(catalogId, out var entry)) return false;
            for (var depth = 0; depth < 4 && entry.generic; depth++)
            {
                substituted = true;
                if (!TryGet(entry.standInId, out entry)) return false;
            }
            if (entry.generic) return false;
            concrete = entry;
            return true;
        }

        /// <summary>取得具體項目的第一個素材（造景材料以 variantSeed 選擇變體）。</summary>
        public T ResolveProfile<T>(string catalogId, int variantSeed = 0) where T : UnityEngine.Object
        {
            if (!TryResolve(catalogId, out var entry, out _) || entry.profiles.Length == 0) return null;
            var index = (int)((uint)variantSeed % (uint)entry.profiles.Length);
            return entry.profiles[index] as T;
        }

#if UNITY_EDITOR
        /// <summary>Editor 建置用：一次寫入版本與所有項目。</summary>
        public void EditorSet(string version, Entry[] newEntries)
        {
            catalogVersion = version;
            entries = newEntries ?? Array.Empty<Entry>();
            lookup = null;
        }
#endif
    }
}

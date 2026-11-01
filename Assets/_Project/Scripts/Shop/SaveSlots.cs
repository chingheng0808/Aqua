using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Aquarium.Shop
{
    /// <summary>一個存檔槽的摘要（AQ-138）。</summary>
    [Serializable]
    public sealed class SaveSlotInfo
    {
        /// <summary>檔名（不含副檔名），也是 GameSave 的 slot；預設槽 "game" 就是舊版的 game.json。</summary>
        public string id;
        public string name;
        public string createdAt;
        /// <summary>最後存檔時間（UTC，ISO 8601）；空字串表示還沒存過（新的空槽）。</summary>
        public string savedAt;
        public int money;
        public int fish;
        public int plants;
        public double gameHours;
        /// <summary>上次讀取失敗：檔案已備份成 .corrupt，槽位從起始狀態開始。下一次成功存檔後清除。</summary>
        public bool corrupt;
    }

    /// <summary>存檔槽索引（persistentDataPath/Game/slots.json）。</summary>
    [Serializable]
    public sealed class SaveSlotIndex
    {
        public int version = 1;
        public string active = GameSave.DefaultSlot;
        public List<SaveSlotInfo> slots = new List<SaveSlotInfo>();

        public SaveSlotInfo Find(string id) => slots.Find(s => s.id == id);
    }

    /// <summary>
    /// 多存檔槽（AQ-138）：每個槽是 Game/&lt;id&gt;.json，索引 Game/slots.json 記錄名稱、摘要與目前使用的槽。
    ///
    /// 遷移：沒有索引時掃描 Game/ 下的存檔重建；舊版的 game.json 原地成為預設槽「預設存檔」，不搬移、不改寫內容。
    /// 索引損壞時同樣由檔案重建。索引與存檔一樣先寫暫存檔再替換。
    /// </summary>
    public static class SaveSlots
    {
        public const string IndexFile = "slots.json";
        public const int MaxNameLength = 20;

        /// <summary>存檔資料夾的覆寫（驗證用暫存資料夾）；null 時為 persistentDataPath/Game。</summary>
        public static string RootOverride { get; set; }

        public static string Root => RootOverride ?? Path.Combine(Application.persistentDataPath, "Game");
        public static string IndexPath => Path.Combine(Root, IndexFile);

        /// <summary>讀取索引；不存在或損壞時由資料夾中的存檔重建並寫回。</summary>
        public static SaveSlotIndex LoadIndex()
        {
            SaveSlotIndex index = null;
            if (File.Exists(IndexPath))
            {
                try
                {
                    index = JsonUtility.FromJson<SaveSlotIndex>(File.ReadAllText(IndexPath));
                }
                catch (Exception exception)
                {
                    Debug.LogWarning($"[AQ-138] 存檔索引損壞，由存檔重建：{exception.Message}");
                }
            }
            if (index == null || index.slots == null)
            {
                index = Rebuild();
                WriteIndex(index);
                return index;
            }
            // 索引存在但缺少有檔案的槽（例如手動複製進來的存檔）：補上。
            // AQ-175：舊版本可能把還原點誤收為一般槽；只清索引，備份檔仍保留。
            var changed = index.slots.RemoveAll(s => IsRestorePoint(s.id)) > 0;
            changed |= AddMissingFiles(index);
            if (index.slots.Count == 0)
            {
                index.slots.Add(NewInfo(GameSave.DefaultSlot, "存檔 1"));
                changed = true;
            }
            if (index.Find(index.active) == null)
            {
                index.active = index.slots[0].id;
                changed = true;
            }
            if (changed) WriteIndex(index);
            return index;
        }

        private static SaveSlotIndex Rebuild()
        {
            var index = new SaveSlotIndex();
            AddMissingFiles(index);
            if (index.slots.Count == 0) index.slots.Add(NewInfo(GameSave.DefaultSlot, "存檔 1"));
            index.active = index.Find(GameSave.DefaultSlot) != null ? GameSave.DefaultSlot : index.slots[0].id;
            return index;
        }

        private static bool AddMissingFiles(SaveSlotIndex index)
        {
            if (!Directory.Exists(Root)) return false;
            var files = new List<string>(Directory.GetFiles(Root, "*.json"));
            files.Sort(StringComparer.Ordinal);
            var changed = false;
            foreach (var file in files)
            {
                var id = Path.GetFileNameWithoutExtension(file);
                if (Path.GetFileName(file) == IndexFile || id.Contains(".corrupt") || IsRestorePoint(id) || index.Find(id) != null) continue;
                var info = NewInfo(id, id == GameSave.DefaultSlot ? "預設存檔" : id);
                try
                {
                    var data = GameSave.Read(file);
                    if (data != null) Summarize(info, data);
                }
                catch (Exception)
                {
                    info.corrupt = true;
                }
                index.slots.Add(info);
                changed = true;
            }
            return changed;
        }

        private static bool IsRestorePoint(string id) => id != null && id.StartsWith("restore-", StringComparison.OrdinalIgnoreCase);

        private static SaveSlotInfo NewInfo(string id, string name) => new SaveSlotInfo
        {
            id = id,
            name = name,
            createdAt = DateTime.UtcNow.ToString("o"),
            savedAt = string.Empty,
        };

        public static void WriteIndex(SaveSlotIndex index)
        {
            Directory.CreateDirectory(Root);
            var temp = IndexPath + ".tmp";
            File.WriteAllText(temp, JsonUtility.ToJson(index));
            if (File.Exists(IndexPath)) File.Replace(temp, IndexPath, null);
            else File.Move(temp, IndexPath);
        }

        /// <summary>新增一個空槽（還沒有存檔，載入時為起始狀態）。</summary>
        public static SaveSlotInfo Create(SaveSlotIndex index, string name = null)
        {
            string id;
            do id = "slot-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            while (index.Find(id) != null || File.Exists(GameSave.PathFor(id)));
            var info = NewInfo(id, SanitizeName(name, $"存檔 {index.slots.Count + 1}"));
            index.slots.Add(info);
            return info;
        }

        public static bool Rename(SaveSlotIndex index, string id, string name)
        {
            var info = index.Find(id);
            if (info == null) return false;
            info.name = SanitizeName(name, info.name);
            return true;
        }

        /// <summary>刪除槽與它的存檔；目前使用中的槽不能刪除。</summary>
        public static bool Delete(SaveSlotIndex index, string id)
        {
            var info = index.Find(id);
            if (info == null || id == index.active) return false;
            GameSave.Delete(id);
            index.slots.Remove(info);
            return true;
        }

        /// <summary>去除前後空白與控制字元、最多 20 字；空白時使用 fallback。</summary>
        public static string SanitizeName(string name, string fallback)
        {
            if (string.IsNullOrWhiteSpace(name)) return fallback;
            var builder = new System.Text.StringBuilder();
            foreach (var c in name.Trim())
                if (!char.IsControl(c)) builder.Append(c);
            var text = builder.ToString();
            var info = new StringInfo(text);
            if (info.LengthInTextElements > MaxNameLength) text = info.SubstringByTextElements(0, MaxNameLength);
            return string.IsNullOrWhiteSpace(text) ? fallback : text;
        }

        /// <summary>由存檔內容更新摘要：金錢、魚數、水草數、遊戲時間與存檔時間。</summary>
        public static void Summarize(SaveSlotInfo info, GameSaveData data)
        {
            info.money = data.money;
            info.fish = data.fish != null ? data.fish.Count : 0;
            info.plants = data.layout != null && data.layout.plants != null ? data.layout.plants.Count : 0;
            info.gameHours = data.elapsedHours;
            info.savedAt = data.savedAt ?? string.Empty;
        }

        /// <summary>摘要文字（UI 與驗證共用）。</summary>
        public static string Describe(SaveSlotInfo info)
        {
            if (info.corrupt) return "上次讀取失敗：原檔已備份為 .corrupt，從起始狀態開始";
            if (string.IsNullOrEmpty(info.savedAt)) return "新的存檔（尚未存檔，載入時為起始狀態）";
            var saved = DateTime.TryParse(info.savedAt, null, DateTimeStyles.RoundtripKind, out var time)
                ? time.ToLocalTime().ToString("yyyy/MM/dd HH:mm") : info.savedAt;
            return $"{saved}｜{info.money:N0} 元｜魚 {info.fish} 條｜水草 {info.plants} 株｜遊戲第 {info.gameHours / 24.0 + 1:F0} 天";
        }
    }
}

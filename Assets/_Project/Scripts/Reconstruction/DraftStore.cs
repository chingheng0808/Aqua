using System.IO;
using UnityEngine;

namespace Aquarium.Reconstruction
{
    /// <summary>
    /// 草稿與修訂的本機保存（AQ-165）：persistentDataPath/Reconstruction/&lt;photoId&gt;/draft-r&lt;n&gt;.json。
    /// 原始推論存成 r0、不覆寫；每次修改存成下一個 revision。照片本身不保存。
    /// </summary>
    public static class DraftStore
    {
        public static string Root => Path.Combine(Application.persistentDataPath, "Reconstruction");

        public static string FolderFor(string photoId) => Path.Combine(Root, Sanitize(photoId));

        public static string PathFor(string photoId, int revision) => Path.Combine(FolderFor(photoId), $"draft-r{revision}.json");

        /// <summary>寫出目前的修訂：r0 只在第一次寫入（原始推論），之後的 revision 依序遞增。</summary>
        public static string Save(SceneDraft draft)
        {
            var folder = FolderFor(draft.photoId);
            Directory.CreateDirectory(folder);
            if (draft.revision == 0 && File.Exists(PathFor(draft.photoId, 0))) draft.revision = LatestRevision(draft.photoId) + 1;
            var path = PathFor(draft.photoId, draft.revision);
            File.WriteAllText(path, draft.ToJson());
            return path;
        }

        /// <summary>修改後呼叫：revision 加一並寫出。</summary>
        public static string SaveRevision(SceneDraft draft)
        {
            draft.revision = Mathf.Max(draft.revision, LatestRevision(draft.photoId)) + 1;
            return Save(draft);
        }

        public static int LatestRevision(string photoId)
        {
            var folder = FolderFor(photoId);
            if (!Directory.Exists(folder)) return -1;
            var latest = -1;
            foreach (var file in Directory.GetFiles(folder, "draft-r*.json"))
            {
                var name = Path.GetFileNameWithoutExtension(file).Substring("draft-r".Length);
                if (int.TryParse(name, out var n)) latest = Mathf.Max(latest, n);
            }
            return latest;
        }

        public static SceneDraft Load(string photoId, int revision) =>
            File.Exists(PathFor(photoId, revision)) ? SceneDraft.FromJson(File.ReadAllText(PathFor(photoId, revision))) : null;

        private static string Sanitize(string id)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) id = (id ?? "draft").Replace(c, '_');
            return string.IsNullOrEmpty(id) ? "draft" : id;
        }
    }

    /// <summary>
    /// MVP 評估紀錄（AQ-170）：本機的 persistentDataPath/Reconstruction/metrics.jsonl，每行一筆事件（不上傳）。
    /// 記錄每個畫面的停留時間、修改次數、放棄的步驟與主觀相似度。
    /// </summary>
    public static class ReconstructionMetrics
    {
        public static string FilePath => Path.Combine(DraftStore.Root, "metrics.jsonl");

        public static void Log(string sessionId, string eventName, string screen = null, float seconds = 0f, int edits = 0, int rating = 0)
        {
            var node = JsonNode.NewObject();
            node.Set("time", JsonNode.From(System.DateTime.UtcNow.ToString("o")));
            node.Set("session", JsonNode.From(sessionId ?? string.Empty));
            node.Set("event", JsonNode.From(eventName));
            if (!string.IsNullOrEmpty(screen)) node.Set("screen", JsonNode.From(screen));
            if (seconds > 0f) node.Set("seconds", JsonNode.From((float)System.Math.Round(seconds, 1)));
            if (edits > 0) node.Set("edits", JsonNode.From(edits));
            if (rating > 0) node.Set("rating", JsonNode.From(rating));
            Directory.CreateDirectory(DraftStore.Root);
            // 單行 JSON：去掉 ToJson 的換行與縮排。
            var line = node.ToJson().Replace("\n", string.Empty).Replace("  ", string.Empty);
            File.AppendAllText(FilePath, line + "\n");
        }
    }
}

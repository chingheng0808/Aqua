using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 重建場景時避免無意義的 git diff（AQ-43）。
    ///
    /// 每次重建，新物件都會拿到新的隨機 fileID，Unity 又依 fileID 排序寫檔，
    /// 內容完全相同的場景也會產生上千行差異。存檔後與舊檔比對：把所有 fileID 換成佔位符、
    /// 以 YAML 文件為單位排序後若相同，就寫回舊檔並重新開啟，只有真正的內容變更才留在工作樹。
    /// </summary>
    internal static class SceneFileStability
    {
        // fileID: 0 是 null 引用，不能與實際物件的 fileID 視為相同（null → 有引用是真正的內容變更）。
        private static readonly Regex FileId = new Regex(@"fileID: -?[1-9]\d*", RegexOptions.Compiled);
        private static readonly Regex Anchor = new Regex(@"^(--- !u!\d+) &-?\d+", RegexOptions.Compiled | RegexOptions.Multiline);

        /// <summary>儲存場景；內容與既有檔案只差 fileID 時保留既有檔案。回傳是否有實際內容變更。</summary>
        public static bool SaveKeepingEquivalent(Scene scene, string path)
        {
            var fullPath = Path.GetFullPath(path);
            var previous = File.Exists(fullPath) ? File.ReadAllText(fullPath) : null;
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            EditorSceneManager.SaveScene(scene, path);
            if (previous == null) return true;
            var saved = File.ReadAllText(fullPath);
            if (saved == previous) return false;
            if (!Equivalent(previous, saved)) return true;

            File.WriteAllText(fullPath, previous);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            EditorSceneManager.OpenScene(path);
            Debug.Log($"[Aquarium] {path} 內容與既有檔案相同（只差 fileID），保留原檔，不產生 git diff。");
            return false;
        }

        /// <summary>忽略 fileID 與物件排列順序後，兩份場景 YAML 是否相同。</summary>
        internal static bool Equivalent(string a, string b) => Normalize(a).SequenceEqual(Normalize(b));

        private static List<string> Normalize(string text)
        {
            text = Anchor.Replace(text.Replace("\r\n", "\n"), "$1 &#");
            text = FileId.Replace(text, "fileID: #");
            var documents = text.Split(new[] { "\n--- " }, System.StringSplitOptions.None).ToList();
            documents.Sort(string.CompareOrdinal);
            return documents;
        }
    }
}

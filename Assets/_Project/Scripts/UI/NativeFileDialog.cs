using System.Diagnostics;

namespace Aquarium.UI
{
    /// <summary>選擇圖片檔：Editor 用 EditorUtility，macOS 建置版用系統選檔視窗（osascript），不需要額外套件。取消時回傳 null。</summary>
    public static class NativeFileDialog
    {
        /// <summary>
        /// 一次選取多張圖片（按住 Command 或 Shift 多選）；取消時回傳空陣列。
        /// Editor 的 EditorUtility 只支援單選，Editor 中一次選一張。
        /// </summary>
        public static string[] OpenImages(string title)
        {
#if UNITY_EDITOR
            var single = OpenImage(title);
            return string.IsNullOrEmpty(single) ? System.Array.Empty<string>() : new[] { single };
#else
            try
            {
                var start = new ProcessStartInfo("/usr/bin/osascript") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                foreach (var line in new[]
                {
                    "set picked to choose file of type {\"public.image\"} with prompt \"" + title.Replace("\"", "'") + "\" with multiple selections allowed",
                    "set out to \"\"",
                    "repeat with f in picked",
                    "set out to out & POSIX path of f & linefeed",
                    "end repeat",
                    "return out",
                })
                {
                    start.ArgumentList.Add("-e");
                    start.ArgumentList.Add(line);
                }
                using var process = Process.Start(start);
                var output = process?.StandardOutput.ReadToEnd();
                process?.WaitForExit();
                if (process == null || process.ExitCode != 0 || string.IsNullOrEmpty(output)) return System.Array.Empty<string>();
                return output.Split(new[] { '\n', '\r' }, System.StringSplitOptions.RemoveEmptyEntries);
            }
            catch (System.Exception)
            {
                return System.Array.Empty<string>();
            }
#endif
        }

        public static string OpenImage(string title)
        {
#if UNITY_EDITOR
            return UnityEditor.EditorUtility.OpenFilePanelWithFilters(title, System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyPictures),
                new[] { "照片", "jpg,jpeg,png,heic,heif,tif,tiff,webp", "所有檔案", "*" });
#else
            try
            {
                var start = new ProcessStartInfo("/usr/bin/osascript") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                start.ArgumentList.Add("-e");
                start.ArgumentList.Add("POSIX path of (choose file of type {\"public.image\"} with prompt \"" + title.Replace("\"", "'") + "\")");
                using var process = Process.Start(start);
                var output = process?.StandardOutput.ReadToEnd().Trim();
                process?.WaitForExit();
                return process != null && process.ExitCode == 0 ? output : null;
            }
            catch (System.Exception)
            {
                return null;
            }
#endif
        }
    }
}

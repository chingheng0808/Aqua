using System;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using System.Collections.Generic;

namespace Aquarium.Editor
{
    public static class WallpaperBuild
    {
        [MenuItem("Aquarium/Wallpaper/Build macOS Helper")]
        public static void BuildHelper()
        {
            if (Application.platform != RuntimePlatform.OSXEditor) throw new InvalidOperationException("需要 macOS／Xcode Swift 工具鏈");
            var script = Path.GetFullPath(Path.Combine(Application.dataPath, "../Native/macOS/MyAquaWallpaper/build-app.sh"));
            using (var process = Process.Start(new ProcessStartInfo("/bin/zsh", "\"" + script.Replace("\"", "\\\"") + "\"") {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
            }))
            {
                // 兩個串流同時非同步讀取，避免 pipe 滿時造成建置死結。
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(120000)) { process.Kill(); throw new Exception("原生 helper 建置超時"); }
                if (process.ExitCode != 0) throw new Exception(stderr.Result + stdout.Result);
                UnityEngine.Debug.Log("[Wallpaper] macOS helper 建置完成\n" + stdout.Result);
            }
        }

        [PostProcessBuild(200)]
        private static void Embed(BuildTarget target, string path)
        {
            if (target != BuildTarget.StandaloneOSX) return;
            var source = Wallpaper.WallpaperController.HelperPath;
            if (!Directory.Exists(source)) BuildHelper();
            var destination = Path.Combine(path, "Contents/Helpers/MyAquaWallpaper.app");
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            if (Directory.Exists(destination)) FileUtil.DeleteFileOrDirectory(destination);
            FileUtil.CopyFileOrDirectory(source, destination);
            UnityEngine.Debug.Log("[Wallpaper] 已內嵌桌面 helper；正式發佈仍需整個 app 的 Developer ID 簽章與 notarization。");
        }
    }

    /// <summary>只處理建置中的場景副本；保留來源網格的 Read/Write 設定與 GUID。</summary>
    public sealed class WallpaperReadableMeshes : IProcessSceneWithReport
    {
        public int callbackOrder => 100;
        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null || report.summary.platform != BuildTarget.StandaloneOSX) return;
            var clones = new Dictionary<Mesh, Mesh>();
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    var source = filter.sharedMesh;
                    if (source == null || source.isReadable) continue;
                    if (!clones.TryGetValue(source, out var clone))
                    {
                        clone = UnityEngine.Object.Instantiate(source);
                        clone.name = source.name + "_WallpaperReadable";
                        var properties = new SerializedObject(clone);
                        var readable = properties.FindProperty("m_IsReadable");
                        if (readable == null) throw new BuildFailedException("無法保留背景匯出所需網格：" + source.name);
                        readable.boolValue = true;
                        properties.ApplyModifiedPropertiesWithoutUndo();
                        if (!clone.isReadable) throw new BuildFailedException("網格讀取設定未生效：" + source.name);
                        clones.Add(source, clone);
                    }
                    filter.sharedMesh = clone;
                }
            }
        }
    }
}

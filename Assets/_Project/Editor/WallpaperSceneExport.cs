using System.IO;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor
{
    public static class WallpaperSceneExport
    {
        [MenuItem("Aquarium/Wallpaper/Export Current Scene")]
        public static void ExportCurrent()
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../Native/macOS/MyAquaWallpaper/dist/Scene"));
            Wallpaper.WallpaperSceneExport.Export(path);
            Debug.Log($"[Wallpaper] 純視覺場景匯出完成：{path}");
        }
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Aquarium.Reconstruction;
using Aquarium.Reconstruction.UI;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Reconstruction
{
    /// <summary>驗證真正的多格式解碼、錯誤副檔名、方向、縮圖與中繼資料移除，不呼叫辨識服務。</summary>
    public static class ValidatePhotoFormats
    {
        [MenuItem("Aquarium/Validation/Validate Photo Formats")]
        public static void Run()
        {
            var folder = Path.Combine(Path.GetTempPath(), "myaqua-photo-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            Texture2D source = null;
            GameObject go = null;
            try
            {
                source = new Texture2D(400, 200, TextureFormat.RGB24, false);
                var pixels = Enumerable.Repeat(new Color32(30, 90, 60, 255), 400 * 200).ToArray();
                for (var y = 170; y < 200; y++)
                for (var x = 0; x < 30; x++) pixels[y * 400 + x] = new Color32(255, 0, 0, 255);
                source.SetPixels32(pixels);
                source.Apply();
                var png = Path.Combine(folder, "source.PNG");
                File.WriteAllBytes(png, source.EncodeToPNG());
                go = new GameObject("__PhotoFormats") { hideFlags = HideFlags.HideAndDontSave };
                var ui = go.AddComponent<PhotoReconstructionUI>();
                foreach (var format in new[] { ("jpeg", "JpG"), ("png", "PNG"), ("tiff", "TiFf"), ("heic", "HEIC") })
                {
                    var file = Path.Combine(folder, "fixture." + format.Item2);
                    Convert(png, file, format.Item1);
                    Validate(file, ui, 400, 200);
                    if (format.Item1 == "heic")
                    {
                        var renamed = Path.Combine(folder, "actually-heic.JPEG");
                        File.Copy(file, renamed);
                        Validate(renamed, ui, 400, 200);
                    }
                }
                if (PhotoPreparation.Prepare(null) != null || PhotoPreparation.Prepare(new byte[] { 1, 2, 3, 4 }) != null)
                    throw new Exception("無效照片應被拒絕");
                var actual = Environment.GetEnvironmentVariable("AQ_PHOTO_TEST_PATH");
                if (!string.IsNullOrEmpty(actual)) Validate(actual, ui);
                Debug.Log("[PhotoFormats] PASS：JPEG、PNG、TIFF、HEIC、HEIC 偽裝 JPEG、大小寫副檔名、像素方向、EXIF 移除、原檔不變與 UI.LoadPhoto");
            }
            finally
            {
                if (go != null)
                {
                    // LoadPhoto 不開啟面板；明確釋放最後載入的預覽貼圖。
                    typeof(PhotoReconstructionUI).GetMethod("ReleasePhoto", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(go.GetComponent<PhotoReconstructionUI>(), null);
                    Object.DestroyImmediate(go);
                }
                if (source != null) Object.DestroyImmediate(source);
                Directory.Delete(folder, true);
            }
        }

        private static void Validate(string path, PhotoReconstructionUI ui, int width = 0, int height = 0)
        {
            var original = File.ReadAllBytes(path);
            using var hash = SHA256.Create();
            var before = hash.ComputeHash(original);
            var result = PhotoPreparation.Prepare(original);
            if (result == null || result.Width <= 0 || result.Height <= 0 || Math.Max(result.Width, result.Height) > PhotoPreparation.MaxLongEdge)
                throw new Exception("解碼或縮圖失敗：" + Path.GetFileName(path));
            if (width > 0 && (result.Width != width || result.Height != height))
                throw new Exception($"尺寸應為 {width}×{height}，實際 {result.Width}×{result.Height}");
            if (PhotoPreparation.ReadOrientation(result.Jpeg, out var exif) != 1 || exif)
                throw new Exception("輸出仍有 EXIF：" + Path.GetFileName(path));
            var texture = new Texture2D(2, 2);
            try
            {
                if (!texture.LoadImage(result.Jpeg)) throw new Exception("輸出不是有效 JPEG");
                if (width > 0)
                {
                    var topLeft = texture.GetPixel(10, height - 10);
                    var bottomLeft = texture.GetPixel(10, 10);
                    if (topLeft.r < 0.7f || topLeft.g > 0.3f || bottomLeft.r > 0.4f)
                        throw new Exception("影像方向或顏色錯誤：" + Path.GetFileName(path));
                }
            }
            finally { Object.DestroyImmediate(texture); }
            if (!ui.LoadPhoto(path)) throw new Exception("UI.LoadPhoto 失敗：" + Path.GetFileName(path));
            if (!before.SequenceEqual(hash.ComputeHash(File.ReadAllBytes(path)))) throw new Exception("來源照片被修改");
            Debug.Log($"[PhotoFormats] {Path.GetFileName(path)} → {result.Width}×{result.Height} JPEG，UI 載入成功、EXIF 已移除、原檔不變");
        }

        private static void Convert(string input, string output, string format)
        {
            var start = new ProcessStartInfo("/usr/bin/sips") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in new[] { "-s", "format", format, input, "--out", output }) start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30000))
            {
                process.Kill();
                throw new Exception("產生格式測試影像逾時：" + format);
            }
            if (process.ExitCode != 0) throw new Exception("產生格式測試影像失敗：" + stderr.GetAwaiter().GetResult());
            stdout.GetAwaiter().GetResult();
        }
    }
}

using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor
{
    /// <summary>
    /// 擷取 Game 視窗畫面，存到專案根目錄的 Screenshots/。
    ///
    /// 編輯模式與 Play 模式走同一條路徑（把攝影機 render 到 RenderTexture），
    /// 因此兩種模式的結果一致，且包含 URP 的後製效果。
    /// </summary>
    public static class CaptureScreenshot
    {
        private const string OutputFolderName = "Screenshots";
        private const string LatestFileName = "latest.png";

        /// <summary>取不到 Game 視窗尺寸時的退回解析度。</summary>
        private const int FallbackWidth = 1920;
        private const int FallbackHeight = 1080;

        // %&s = Cmd+Alt+S（macOS）／Ctrl+Alt+S（Windows）
        [MenuItem("Aquarium/Capture Screenshot %&s")]
        public static void Capture()
        {
            var camera = ResolveCamera();
            if (camera == null)
            {
                Debug.LogError("[Aquarium] 截圖失敗：場景中找不到啟用的攝影機。");
                return;
            }

            GetCaptureSize(out var width, out var height);

            // 專案為 Linear 色彩空間，RenderTexture 指定 sRGB 讓 GPU 在寫入時做轉換，
            // Texture2D 則以非 linear 讀取，PNG 才不會偏暗。
            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false);

            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;

            try
            {
                camera.targetTexture = renderTexture;
                camera.Render();

                RenderTexture.active = renderTexture;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();

                var directory = Path.Combine(Directory.GetCurrentDirectory(), OutputFolderName);
                Directory.CreateDirectory(directory);

                var png = texture.EncodeToPNG();
                var timestampPath = Path.Combine(directory, $"Screenshot_{DateTime.Now:yyyyMMdd_HHmmss}.png");
                var latestPath = Path.Combine(directory, LatestFileName);

                File.WriteAllBytes(timestampPath, png);
                File.WriteAllBytes(latestPath, png);

                Debug.Log($"[Aquarium] 截圖完成 {width}×{height}（攝影機：{camera.name}）\n{timestampPath}\n{latestPath}");
            }
            finally
            {
                // 無論成功與否都要還原狀態並釋放資源，否則會讓攝影機停留在離屏渲染。
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;

                UnityEngine.Object.DestroyImmediate(texture);
                renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }
        }

        /// <summary>優先用 MainCamera，找不到就退而使用場景中第一台啟用的攝影機。</summary>
        private static Camera ResolveCamera()
        {
            if (Camera.main != null)
            {
                return Camera.main;
            }

            foreach (var camera in UnityEngine.Object.FindObjectsByType<Camera>())
            {
                if (camera.isActiveAndEnabled)
                {
                    return camera;
                }
            }

            return null;
        }

        /// <summary>取 Game 視窗目前的尺寸；取不到時退回 Full HD。</summary>
        private static void GetCaptureSize(out int width, out int height)
        {
            var size = Handles.GetMainGameViewSize();
            width = Mathf.RoundToInt(size.x);
            height = Mathf.RoundToInt(size.y);

            if (width > 0 && height > 0)
            {
                return;
            }

            width = FallbackWidth;
            height = FallbackHeight;
        }
    }
}

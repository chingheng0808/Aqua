using System;
using UnityEngine;

namespace Aquarium.Reconstruction
{
    /// <summary>
    /// 四點對應的透視轉換（與服務端 OpenCV 的 getPerspectiveTransform 相同的數學）：把照片中前玻璃的四角對到矩形。
    /// 標註視窗與照片重建的畫面用來在本機預覽校正圖、換算座標。
    /// </summary>
    public readonly struct Homography
    {
        private readonly double h0, h1, h2, h3, h4, h5, h6, h7;

        private Homography(double[] h)
        {
            h0 = h[0]; h1 = h[1]; h2 = h[2]; h3 = h[3]; h4 = h[4]; h5 = h[5]; h6 = h[6]; h7 = h[7];
        }

        /// <summary>source[i] → target[i] 的轉換（四點、不可三點共線）。</summary>
        public static Homography FromQuad(Vector2[] source, Vector2[] target)
        {
            if (source == null || target == null || source.Length != 4 || target.Length != 4)
                throw new ArgumentException("需要四組對應點");
            var a = new double[8, 9];
            for (var i = 0; i < 4; i++)
            {
                double x = source[i].x, y = source[i].y, u = target[i].x, v = target[i].y;
                a[i * 2, 0] = x; a[i * 2, 1] = y; a[i * 2, 2] = 1; a[i * 2, 6] = -u * x; a[i * 2, 7] = -u * y; a[i * 2, 8] = u;
                a[i * 2 + 1, 3] = x; a[i * 2 + 1, 4] = y; a[i * 2 + 1, 5] = 1; a[i * 2 + 1, 6] = -v * x; a[i * 2 + 1, 7] = -v * y; a[i * 2 + 1, 8] = v;
            }
            // 部分選主元的高斯消去。
            for (var column = 0; column < 8; column++)
            {
                var pivot = column;
                for (var row = column + 1; row < 8; row++)
                    if (Math.Abs(a[row, column]) > Math.Abs(a[pivot, column])) pivot = row;
                if (Math.Abs(a[pivot, column]) < 1e-12) throw new ArgumentException("四點退化（三點共線或重疊）");
                if (pivot != column)
                    for (var k = 0; k < 9; k++) (a[column, k], a[pivot, k]) = (a[pivot, k], a[column, k]);
                for (var row = 0; row < 8; row++)
                {
                    if (row == column) continue;
                    var factor = a[row, column] / a[column, column];
                    if (factor == 0) continue;
                    for (var k = column; k < 9; k++) a[row, k] -= factor * a[column, k];
                }
            }
            var h = new double[8];
            for (var i = 0; i < 8; i++) h[i] = a[i, 8] / a[i, i];
            return new Homography(h);
        }

        public Vector2 Map(Vector2 p)
        {
            var w = h6 * p.x + h7 * p.y + 1.0;
            return new Vector2((float)((h0 * p.x + h1 * p.y + h2) / w), (float)((h3 * p.x + h4 * p.y + h5) / w));
        }

        /// <summary>四角（左上、右上、右下、左下）依序構成凸四邊形且面積不為零。</summary>
        public static bool IsConvexQuad(Vector2[] corners)
        {
            if (corners == null || corners.Length != 4) return false;
            var positive = 0;
            var negative = 0;
            for (var i = 0; i < 4; i++)
            {
                var a = corners[i];
                var b = corners[(i + 1) % 4];
                var c = corners[(i + 2) % 4];
                var cross = (b.x - a.x) * (c.y - b.y) - (b.y - a.y) * (c.x - b.x);
                if (Mathf.Abs(cross) < 1e-6f) return false;
                if (cross > 0) positive++; else negative++;
            }
            return positive == 4 || negative == 4;
        }

        /// <summary>
        /// 透視校正：photo 的像素（y 向下）中前玻璃的四角對到 width×height 的矩形，回傳新的貼圖（y 向上的 Unity 貼圖）。
        /// photo 必須可讀（Texture2D.LoadImage 讀入的貼圖都可讀）。
        /// </summary>
        public static Texture2D Rectify(Texture2D photo, Vector2[] cornersPx, int width, int height)
        {
            var target = new[] { new Vector2(0, 0), new Vector2(width - 1, 0), new Vector2(width - 1, height - 1), new Vector2(0, height - 1) };
            var inverse = FromQuad(target, cornersPx);
            var source = photo.GetPixels32();
            var result = new Color32[width * height];
            int pw = photo.width, ph = photo.height;
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var p = inverse.Map(new Vector2(x, y));
                // 照片像素 y 向下，貼圖的列從底部開始。
                var sx = Mathf.Clamp(p.x, 0f, pw - 1.001f);
                var sy = Mathf.Clamp(ph - 1 - p.y, 0f, ph - 1.001f);
                int x0 = (int)sx, y0 = (int)sy;
                float fx = sx - x0, fy = sy - y0;
                var c00 = (Color)source[y0 * pw + x0];
                var c10 = (Color)source[y0 * pw + x0 + 1];
                var c01 = (Color)source[(y0 + 1) * pw + x0];
                var c11 = (Color)source[(y0 + 1) * pw + x0 + 1];
                var color = Color.Lerp(Color.Lerp(c00, c10, fx), Color.Lerp(c01, c11, fx), fy);
                result[(height - 1 - y) * width + x] = color;
            }
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(result);
            texture.Apply();
            return texture;
        }
    }
}

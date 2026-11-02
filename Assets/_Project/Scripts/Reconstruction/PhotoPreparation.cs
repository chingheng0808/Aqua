using System;
using UnityEngine;

namespace Aquarium.Reconstruction
{
    /// <summary>
    /// 上傳前的照片處理（AQ-164）：依 EXIF 方向旋正、長邊縮到 2048 px、重新編碼成 JPEG（品質 90）。
    /// 重新編碼的 JPEG 不含任何 EXIF（GPS、拍攝時間、相機型號）；macOS 由 ImageIO 旋正，其他平台自行讀取 JPEG 方向。
    /// </summary>
    public static class PhotoPreparation
    {
        public const int MaxLongEdge = 2048;
        public const int Quality = 90;

        public sealed class Result
        {
            public byte[] Jpeg;
            public int Width, Height;
            /// <summary>原檔的 EXIF 方向（1 = 正常）。</summary>
            public int Orientation = 1;
            public bool HadExif;
        }

        /// <summary>依內容處理照片；macOS 以 ImageIO 支援 HEIC/HEIF、TIFF、PNG、JPEG，不依賴副檔名。</summary>
        public static Result Prepare(byte[] original)
        {
            if (original == null || original.Length < 4) return null;
            var decoded = original;
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
            decoded = MacPhotoDecoder.Decode(original, MaxLongEdge, out var orientation, out var hadExif);
            if (decoded == null) return null;
#else
            var orientation = ReadOrientation(original, out var hadExif);
#endif
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!texture.LoadImage(decoded, false)) return null;
                var result = new Result { Orientation = orientation, HadExif = hadExif };
                var pixels = texture.GetPixels32();
                int width = texture.width, height = texture.height;
#if !(UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX)
                pixels = Orient(pixels, ref width, ref height, result.Orientation);
#endif
                var scale = Mathf.Min(1f, (float)MaxLongEdge / Mathf.Max(width, height));
                var outWidth = Mathf.Max(1, Mathf.RoundToInt(width * scale));
                var outHeight = Mathf.Max(1, Mathf.RoundToInt(height * scale));
                var output = new Texture2D(outWidth, outHeight, TextureFormat.RGB24, false);
                try
                {
                    output.SetPixels32(scale < 1f ? Downscale(pixels, width, height, outWidth, outHeight) : pixels);
                    output.Apply();
                    result.Jpeg = output.EncodeToJPG(Quality);
                    result.Width = outWidth;
                    result.Height = outHeight;
                    return result;
                }
                finally
                {
                    Release(output);
                }
            }
            finally
            {
                Release(texture);
            }
        }

        private static void Release(UnityEngine.Object o)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }

        /// <summary>JPEG 中 APP1 Exif 的 IFD0 方向（0x0112）；沒有 EXIF 時為 1。</summary>
        public static int ReadOrientation(byte[] jpeg, out bool hasExif)
        {
            hasExif = false;
            if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8) return 1;
            var offset = 2;
            while (offset + 4 <= jpeg.Length && jpeg[offset] == 0xFF)
            {
                var marker = jpeg[offset + 1];
                var length = (jpeg[offset + 2] << 8) | jpeg[offset + 3];
                if (marker == 0xDA || length < 2) break;
                if (marker == 0xE1 && offset + 10 <= jpeg.Length && jpeg[offset + 4] == 'E' && jpeg[offset + 5] == 'x' && jpeg[offset + 6] == 'i' && jpeg[offset + 7] == 'f')
                {
                    hasExif = true;
                    var tiff = offset + 10;
                    if (tiff + 8 > jpeg.Length) return 1;
                    var little = jpeg[tiff] == 'I';
                    int Read16(int at) => little ? jpeg[at] | (jpeg[at + 1] << 8) : (jpeg[at] << 8) | jpeg[at + 1];
                    int Read32(int at) => little ? jpeg[at] | (jpeg[at + 1] << 8) | (jpeg[at + 2] << 16) | (jpeg[at + 3] << 24)
                        : (jpeg[at] << 24) | (jpeg[at + 1] << 16) | (jpeg[at + 2] << 8) | jpeg[at + 3];
                    var ifd = tiff + Read32(tiff + 4);
                    if (ifd + 2 > jpeg.Length) return 1;
                    var count = Read16(ifd);
                    for (var i = 0; i < count; i++)
                    {
                        var entry = ifd + 2 + i * 12;
                        if (entry + 12 > jpeg.Length) break;
                        if (Read16(entry) == 0x0112)
                        {
                            var value = Read16(entry + 8);
                            return value >= 1 && value <= 8 ? value : 1;
                        }
                    }
                    return 1;
                }
                offset += 2 + length;
            }
            return 1;
        }

        /// <summary>依 EXIF 方向旋正（Unity 貼圖的列從底部開始）。</summary>
        public static Color32[] Orient(Color32[] pixels, ref int width, ref int height, int orientation)
        {
            if (orientation <= 1 || orientation > 8) return pixels;
            int w = width, h = height;
            var swap = orientation >= 5;
            int ow = swap ? h : w, oh = swap ? w : h;
            var result = new Color32[pixels.Length];
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                // 以影像座標（列從上方開始）計算，再換回貼圖的列。
                var top = h - 1 - y;
                int nx, ntop;
                switch (orientation)
                {
                    case 2: nx = w - 1 - x; ntop = top; break;
                    case 3: nx = w - 1 - x; ntop = h - 1 - top; break;
                    case 4: nx = x; ntop = h - 1 - top; break;
                    case 5: nx = top; ntop = x; break;
                    case 6: nx = h - 1 - top; ntop = x; break;
                    case 7: nx = h - 1 - top; ntop = w - 1 - x; break;
                    default: nx = top; ntop = w - 1 - x; break; // 8
                }
                result[(oh - 1 - ntop) * ow + nx] = pixels[y * w + x];
            }
            width = ow;
            height = oh;
            return result;
        }

        private static Color32[] Downscale(Color32[] source, int width, int height, int outWidth, int outHeight)
        {
            // 方塊平均：避免縮小時的鋸齒。
            var result = new Color32[outWidth * outHeight];
            var sx = (float)width / outWidth;
            var sy = (float)height / outHeight;
            for (var y = 0; y < outHeight; y++)
            for (var x = 0; x < outWidth; x++)
            {
                int x0 = (int)(x * sx), x1 = Math.Min(width, Math.Max(x0 + 1, (int)((x + 1) * sx)));
                int y0 = (int)(y * sy), y1 = Math.Min(height, Math.Max(y0 + 1, (int)((y + 1) * sy)));
                int r = 0, g = 0, b = 0, n = 0;
                for (var yy = y0; yy < y1; yy++)
                for (var xx = x0; xx < x1; xx++)
                {
                    var c = source[yy * width + xx];
                    r += c.r; g += c.g; b += c.b; n++;
                }
                result[y * outWidth + x] = new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 255);
            }
            return result;
        }

        /// <summary>水位線的高度比例：四角左右兩邊上，從底邊（0）到頂邊（1）。</summary>
        public static Vector2 WaterPoint(Vector2[] cornersPx, float level01, bool right) =>
            Vector2.Lerp(right ? cornersPx[2] : cornersPx[3], right ? cornersPx[1] : cornersPx[0], level01);

        /// <summary>照片畫面的檢查：缸角在照片內且為凸四邊形、尺寸在支援範圍內；不合法時回傳原因。</summary>
        public static string Check(Vector2[] cornersPx, int width, int height, Vector3 innerSizeM)
        {
            foreach (var c in cornersPx)
                if (c.x < 0 || c.y < 0 || c.x > width || c.y > height) return "缸角要在照片內";
            if (!Homography.IsConvexQuad(cornersPx)) return "四角要依左上、右上、右下、左下排成凸四邊形";
            var outer = new Vector3(innerSizeM.x + 0.016f, innerSizeM.y + 0.008f, innerSizeM.z + 0.016f);
            var min = Aquarium.Tank.TankDimensions.MinOuterSize;
            var max = Aquarium.Tank.TankDimensions.MaxOuterSize;
            for (var axis = 0; axis < 3; axis++)
                if (outer[axis] < min[axis] - 1e-4f || outer[axis] > max[axis] + 1e-4f)
                    return $"缸體尺寸超出支援範圍（外部 {min.x * 100:F0}～{max.x * 100:F0} × {min.y * 100:F0}～{max.y * 100:F0} × {min.z * 100:F0}～{max.z * 100:F0} cm）";
            return null;
        }
    }
}

#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
using System;
using System.Runtime.InteropServices;

namespace Aquarium.Reconstruction
{
    /// <summary>用系統 ImageIO 依內容解碼 HEIC、TIFF、PNG、JPEG，旋正並縮圖；不寫入磁碟。</summary>
    internal static class MacPhotoDecoder
    {
        private const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        private const string IO = "/System/Library/Frameworks/ImageIO.framework/ImageIO";
        private const string SystemLibrary = "/usr/lib/libSystem.B.dylib";
        // 系統框架在程序存續期間保持載入，避免常數的位址失效。
        private static readonly IntPtr ImageIO = dlopen(IO, 1);
        private static readonly IntPtr CoreFoundation = dlopen(CF, 1);

        internal static byte[] Decode(byte[] original, int maxSize, out int orientation, out bool hadExif)
        {
            orientation = 1;
            hadExif = false;
            IntPtr data = IntPtr.Zero, source = IntPtr.Zero, properties = IntPtr.Zero;
            IntPtr size = IntPtr.Zero, options = IntPtr.Zero, image = IntPtr.Zero;
            IntPtr output = IntPtr.Zero, type = IntPtr.Zero, destination = IntPtr.Zero;
            try
            {
                data = CFDataCreate(IntPtr.Zero, original, original.Length);
                source = CGImageSourceCreateWithData(data, IntPtr.Zero);
                if (source == IntPtr.Zero || CGImageSourceGetCount(source).ToUInt64() == 0) return null;
                properties = CGImageSourceCopyPropertiesAtIndex(source, UIntPtr.Zero, IntPtr.Zero);
                if (properties != IntPtr.Zero)
                {
                    var value = CFDictionaryGetValue(properties, Constant(ImageIO, "kCGImagePropertyOrientation"));
                    if (value != IntPtr.Zero) CFNumberGetValue(value, 3, out orientation);
                    if (orientation < 1 || orientation > 8) orientation = 1;
                    foreach (var key in new[] { "kCGImagePropertyExifDictionary", "kCGImagePropertyGPSDictionary", "kCGImagePropertyTIFFDictionary" })
                        hadExif |= CFDictionaryGetValue(properties, Constant(ImageIO, key)) != IntPtr.Zero;
                }
                size = CFNumberCreate(IntPtr.Zero, 3, ref maxSize); // kCFNumberSInt32Type
                var yes = Constant(CoreFoundation, "kCFBooleanTrue");
                var keys = new[]
                {
                    Constant(ImageIO, "kCGImageSourceCreateThumbnailFromImageAlways"),
                    Constant(ImageIO, "kCGImageSourceCreateThumbnailWithTransform"),
                    Constant(ImageIO, "kCGImageSourceThumbnailMaxPixelSize"),
                };
                // 所有值活到解碼完成；字典不需要額外 retain/release callbacks。
                options = CFDictionaryCreate(IntPtr.Zero, keys, new[] { yes, yes, size }, keys.Length, IntPtr.Zero, IntPtr.Zero);
                image = CGImageSourceCreateThumbnailAtIndex(source, UIntPtr.Zero, options);
                if (image == IntPtr.Zero) return null;
                output = CFDataCreateMutable(IntPtr.Zero, 0);
                type = CFStringCreateWithCString(IntPtr.Zero, "public.png", 0x08000100); // UTF-8
                destination = CGImageDestinationCreateWithData(output, type, new UIntPtr(1), IntPtr.Zero);
                if (destination == IntPtr.Zero) return null;
                // 不傳遞來源屬性，輸出只有旋正後的像素，避免複製 GPS、EXIF 與原始方向。
                CGImageDestinationAddImage(destination, image, IntPtr.Zero);
                if (!CGImageDestinationFinalize(destination)) return null;
                var bytes = new byte[checked((int)CFDataGetLength(output))];
                Marshal.Copy(CFDataGetBytePtr(output), bytes, 0, bytes.Length);
                return bytes;
            }
            finally
            {
                foreach (var value in new[] { destination, type, output, image, options, size, properties, source, data })
                    if (value != IntPtr.Zero) CFRelease(value);
            }
        }

        private static IntPtr Constant(IntPtr library, string name)
        {
            var address = dlsym(library, name);
            if (address == IntPtr.Zero) throw new EntryPointNotFoundException(name);
            return Marshal.ReadIntPtr(address);
        }

        [DllImport(SystemLibrary)] private static extern IntPtr dlopen(string path, int mode);
        [DllImport(SystemLibrary)] private static extern IntPtr dlsym(IntPtr handle, string symbol);
        [DllImport(CF)] private static extern IntPtr CFDataCreate(IntPtr allocator, byte[] bytes, nint length);
        [DllImport(CF)] private static extern IntPtr CFDataCreateMutable(IntPtr allocator, nint capacity);
        [DllImport(CF)] private static extern nint CFDataGetLength(IntPtr data);
        [DllImport(CF)] private static extern IntPtr CFDataGetBytePtr(IntPtr data);
        [DllImport(CF)] private static extern IntPtr CFNumberCreate(IntPtr allocator, int type, ref int value);
        [DllImport(CF)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool CFNumberGetValue(IntPtr number, int type, out int value);
        [DllImport(CF)] private static extern IntPtr CFDictionaryCreate(IntPtr allocator, IntPtr[] keys, IntPtr[] values, nint count, IntPtr keyCallbacks, IntPtr valueCallbacks);
        [DllImport(CF)] private static extern IntPtr CFDictionaryGetValue(IntPtr dictionary, IntPtr key);
        [DllImport(CF)] private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, string text, uint encoding);
        [DllImport(CF)] private static extern void CFRelease(IntPtr value);
        [DllImport(IO)] private static extern IntPtr CGImageSourceCreateWithData(IntPtr data, IntPtr options);
        [DllImport(IO)] private static extern UIntPtr CGImageSourceGetCount(IntPtr source);
        [DllImport(IO)] private static extern IntPtr CGImageSourceCopyPropertiesAtIndex(IntPtr source, UIntPtr index, IntPtr options);
        [DllImport(IO)] private static extern IntPtr CGImageSourceCreateThumbnailAtIndex(IntPtr source, UIntPtr index, IntPtr options);
        [DllImport(IO)] private static extern IntPtr CGImageDestinationCreateWithData(IntPtr data, IntPtr type, UIntPtr count, IntPtr options);
        [DllImport(IO)] private static extern void CGImageDestinationAddImage(IntPtr destination, IntPtr image, IntPtr properties);
        [DllImport(IO)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool CGImageDestinationFinalize(IntPtr destination);
    }
}
#endif

using System.Reflection;
using System.Runtime.InteropServices;

namespace Oakhaven.AspNetCore;

/// <summary>Photo is lossy at the given quality. Lossless keeps every pixel; its quality is encoder effort.</summary>
public sealed record WebPSettings(bool Lossless, int Quality)
{
    /// <summary>Chosen from docs/WebP-Benchmark.md. Paint.NET's WebP plug-in defaults to Photo at 95.</summary>
    public static readonly WebPSettings Default = new(false, 90);
    public const int LosslessEffort = 95;

    public static WebPSettings? Parse(string? mode, int? quality) => mode switch
    {
        "lossless" => new(true, LosslessEffort),
        "photo" when quality is >= 0 and <= 100 => new(false, quality.Value),
        "photo" when quality is null => Default,
        _ => null
    };

    public string Describe(string version) => Lossless
        ? $"libwebp {version} · Lossless · effort {Quality} · method 6"
        : $"libwebp {version} · Photo · quality {Quality} · method 6";
}

/// <summary>
/// Calls Google's libwebp directly, with the settings Paint.NET's WebP plug-in (pdn-webp 1.6.0) uses: the Photo preset
/// at the chosen quality, method 6, single-threaded, alpha imported only when a pixel is not opaque, and lossless with
/// ARGB input and the photo hint. SkiaSharp also contains libwebp but exposes only lossy or lossless and a quality.
/// The structures mirror libwebp 1.6.0's encode.h (encoder ABI 0x0210).
/// </summary>
public static class WebPEncoder
{
    private const string Library = "libwebp";
    private const int AbiVersion = 0x0210;
    private const int PresetPhoto = 2;
    private const int HintPhoto = 2;
    // VP8_ENC_ERROR_OUT_OF_MEMORY is 1, VP8_ENC_ERROR_BITSTREAM_OUT_OF_MEMORY is 2.
    private const int ErrorUserAbort = 10;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ProgressHook(int percent, IntPtr picture);
    /// <summary>The format stores each side in 14 bits.</summary>
    public const int MaxDimension = 16383;

    private static readonly Lazy<(string? Version, IntPtr Writer, string? Error)> Native = new(Load);

    /// <summary>The loaded libwebp version, or null when the native library is unavailable on this server.</summary>
    public static string? Version => Native.Value.Version;
    public static string? LoadError => Native.Value.Error;

    private static (string?, IntPtr, string?) Load()
    {
        var assembly = typeof(WebPEncoder).Assembly;
        try
        {
            // The Linux build of libwebp names its dependency libsharpyuv.so.0 and carries the build machine's runpath.
            // Loading the packaged libsharpyuv first lets the dynamic loader match it by soname on every platform.
            NativeLibrary.TryLoad("libsharpyuv", assembly, null, out _);
            var handle = NativeLibrary.Load(Library, assembly, null);
            // Every import binds to this same copy, so the writer pointer and WebPMemoryWriterClear share one allocator.
            try { NativeLibrary.SetDllImportResolver(assembly, (name, _, _) => name == Library ? handle : IntPtr.Zero); }
            catch (InvalidOperationException) { /* Another resolver owns this assembly; default probing finds the same file. */ }
            var writer = NativeLibrary.GetExport(handle, "WebPMemoryWrite");
            var v = WebPGetEncoderVersion();
            return ($"{(v >> 16) & 0xFF}.{(v >> 8) & 0xFF}.{v & 0xFF}", writer, null);
        }
        catch (Exception error)
        {
            // Any load failure leaves conversion unavailable rather than breaking the media page.
            return (null, IntPtr.Zero, error.Message);
        }
    }

    /// <summary>
    /// Encodes unpremultiplied RGBA pixels, 4 bytes each, with no row padding. The output carries no EXIF, XMP or ICC
    /// chunk, so browsers show it as sRGB; callers convert to sRGB first.
    /// </summary>
    public static byte[] Encode(byte[] rgba, int width, int height, WebPSettings settings, CancellationToken cancellationToken = default)
    {
        if (Native.Value.Version is null) throw new InvalidOperationException("WebP conversion is unavailable on this server.");
        if (width is < 1 or > MaxDimension || height is < 1 or > MaxDimension)
            throw new InvalidDataException($"WebP supports at most {MaxDimension:N0} pixels on each side.");
        if (rgba.Length != (long)width * height * 4) throw new ArgumentException("Pixel buffer size does not match.", nameof(rgba));

        var config = new WebPConfig();
        if (WebPConfigInitInternal(ref config, PresetPhoto, settings.Quality, AbiVersion) == 0)
            throw new InvalidOperationException("libwebp rejected the encoder ABI version.");
        config.method = 6;
        config.thread_level = 1;
        var picture = new WebPPicture();
        if (WebPPictureInitInternal(ref picture, AbiVersion) == 0)
            throw new InvalidOperationException("libwebp rejected the encoder ABI version.");
        if (settings.Lossless)
        {
            config.lossless = 1;
            config.image_hint = HintPhoto;
            picture.use_argb = 1;
        }
        if (WebPValidateConfig(ref config) == 0) throw new InvalidOperationException("Invalid WebP settings.");
        picture.width = width;
        picture.height = height;

        // libwebp calls this between stages; returning 0 stops the encode, for example when the request is aborted.
        ProgressHook progress = (_, _) => cancellationToken.IsCancellationRequested ? 0 : 1;
        var writer = IntPtr.Zero;
        var pixels = default(GCHandle);
        try
        {
            writer = Marshal.AllocHGlobal(Marshal.SizeOf<WebPMemoryWriter>());
            pixels = GCHandle.Alloc(rgba, GCHandleType.Pinned);
            WebPMemoryWriterInit(writer);
            picture.progress_hook = Marshal.GetFunctionPointerForDelegate(progress);
            picture.writer = Native.Value.Writer;
            picture.custom_ptr = writer;
            var imported = HasTransparency(rgba)
                ? WebPPictureImportRGBA(ref picture, pixels.AddrOfPinnedObject(), width * 4)
                : WebPPictureImportRGBX(ref picture, pixels.AddrOfPinnedObject(), width * 4);
            if (imported == 0) throw new InsufficientMemoryException("Not enough memory to convert this image.");
            pixels.Free();
            if (WebPEncode(ref config, ref picture) == 0)
                throw picture.error_code == ErrorUserAbort ? new OperationCanceledException(cancellationToken)
                    : picture.error_code is 1 or 2
                    ? new InsufficientMemoryException("Not enough memory to convert this image.")
                    : new InvalidDataException($"libwebp could not encode this image (error {picture.error_code}).");
            var result = Marshal.PtrToStructure<WebPMemoryWriter>(writer);
            var bytes = new byte[checked((int)result.size)];
            Marshal.Copy(result.mem, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            if (pixels.IsAllocated) pixels.Free();
            WebPPictureFree(ref picture);
            if (writer != IntPtr.Zero)
            {
                WebPMemoryWriterClear(writer);
                Marshal.FreeHGlobal(writer);
            }
            GC.KeepAlive(progress);
        }
    }

    public static bool HasTransparency(ReadOnlySpan<byte> rgba)
    {
        for (var i = 3; i < rgba.Length; i += 4)
            if (rgba[i] != 255) return true;
        return false;
    }

    // libwebp exports cdecl functions. Without the explicit convention, win-x86 would use StdCall and corrupt the stack.
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int WebPGetEncoderVersion();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int WebPConfigInitInternal(ref WebPConfig config, int preset, float quality, int version);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int WebPValidateConfig(ref WebPConfig config);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int WebPPictureInitInternal(ref WebPPicture picture, int version);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int WebPPictureImportRGBA(ref WebPPicture picture, IntPtr rgba, int stride);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int WebPPictureImportRGBX(ref WebPPicture picture, IntPtr rgbx, int stride);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int WebPEncode(ref WebPConfig config, ref WebPPicture picture);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void WebPPictureFree(ref WebPPicture picture);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void WebPMemoryWriterInit(IntPtr writer);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void WebPMemoryWriterClear(IntPtr writer);

#pragma warning disable CS0649, IDE1006 // Field names and order follow encode.h.
    [StructLayout(LayoutKind.Sequential)]
    private struct WebPConfig
    {
        public int lossless; public float quality; public int method; public int image_hint;
        public int target_size; public float target_PSNR; public int segments; public int sns_strength;
        public int filter_strength; public int filter_sharpness; public int filter_type; public int autofilter;
        public int alpha_compression; public int alpha_filtering; public int alpha_quality; public int pass;
        public int show_compressed; public int preprocessing; public int partitions; public int partition_limit;
        public int emulate_jpeg_size; public int thread_level; public int low_memory; public int near_lossless;
        public int exact; public int use_delta_palette; public int use_sharp_yuv; public int qmin; public int qmax;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WebPPicture
    {
        public int use_argb; public int colorspace; public int width; public int height;
        public IntPtr y, u, v; public int y_stride, uv_stride;
        public IntPtr a; public int a_stride; public uint pad1a, pad1b;
        public IntPtr argb; public int argb_stride; public uint pad2a, pad2b, pad2c;
        public IntPtr writer; public IntPtr custom_ptr;
        public int extra_info_type; public IntPtr extra_info;
        public IntPtr stats;
        public int error_code;
        public IntPtr progress_hook; public IntPtr user_data;
        public uint pad3a, pad3b, pad3c;
        public IntPtr pad4, pad5;
        public uint pad6a, pad6b, pad6c, pad6d, pad6e, pad6f, pad6g, pad6h;
        public IntPtr memory_, memory_argb_;
        public IntPtr pad7a, pad7b;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WebPMemoryWriter
    {
        public IntPtr mem; public nuint size; public nuint max_size; public uint pad;
    }
#pragma warning restore CS0649, IDE1006
}

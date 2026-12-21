using Microsoft.Extensions.Logging;
using Oakhaven.Core;
using SkiaSharp;

namespace Oakhaven.AspNetCore;

public static class MediaImages
{
    /// <summary>A 10 MB file can still declare enormous dimensions, so the decoded size is capped as well.</summary>
    public const long MaxPixels = 50_000_000;

    /// <summary>
    /// Reads an image's displayed size, after applying camera orientation, and whether it has more than one frame.
    /// Returns null when the bytes are not a readable image or the image is too large to process. Pixels are not
    /// decoded, though counting a GIF's frames reads through the file.
    /// </summary>
    public static (int Width, int Height, bool Animated)? Inspect(Stream content)
    {
        using var codec = SKCodec.Create(new SKManagedStream(content, false));
        if (codec is null) return null;
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels) return null;
        var animated = codec.FrameCount > 1;
        return Swaps(codec.EncodedOrigin) ? (height, width, animated) : (width, height, animated);
    }

    /// <summary>
    /// Decodes an image, applies its camera orientation and writes a WebP copy at the given width. Re-encoding drops
    /// embedded metadata such as the camera's GPS position.
    /// </summary>
    public static byte[] Render(Stream original, int width)
    {
        using var codec = SKCodec.Create(new SKManagedStream(original, false))
            ?? throw new InvalidDataException("The image cannot be decoded.");
        var info = codec.Info;
        if ((long)info.Width * info.Height > MaxPixels) throw new InvalidDataException("The image is too large.");
        // A copy would keep only the first frame of an animation.
        if (codec.FrameCount > 1) throw new InvalidDataException("The image is animated.");
        var swaps = Swaps(codec.EncodedOrigin);
        var (shown, other) = swaps ? (info.Height, info.Width) : (info.Width, info.Height);
        var height = Math.Max(1, (int)Math.Round((double)other * width / shown));

        // JPEG can decode at an eighth of its size and up, which saves most of the work for large photographs.
        var scaled = codec.GetScaledDimensions((float)width / shown);
        var decodeInfo = (swaps ? scaled.Height : scaled.Width) >= width
            ? info.WithSize(scaled.Width, scaled.Height)
            : info;
        decodeInfo = decodeInfo.WithColorType(SKColorType.Rgba8888).WithAlphaType(SKAlphaType.Premul);
        using var bitmap = new SKBitmap(decodeInfo);
        var result = codec.GetPixels(decodeInfo, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            throw new InvalidDataException("The image cannot be decoded.");

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException("Cannot allocate the resized image.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var scale = (float)width / (swaps ? bitmap.Height : bitmap.Width);
        canvas.Scale(scale);
        var orientation = Orientation(codec.EncodedOrigin, bitmap.Width, bitmap.Height);
        canvas.Concat(in orientation);
        using var image = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        canvas.Flush();
        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Webp, 82)
            ?? throw new InvalidOperationException("Cannot encode the resized image.");
        return encoded.ToArray();
    }

    /// <summary>
    /// Decodes a still image at full size into unpremultiplied sRGB RGBA, with camera orientation applied by moving
    /// whole pixels, so nothing is resampled and lossless output keeps every value. Embedded colour profiles are
    /// converted to sRGB, the space browsers assume for an untagged WebP.
    /// </summary>
    public static (byte[] Rgba, int Width, int Height) DecodeUpright(Stream original)
    {
        using var codec = SKCodec.Create(new SKManagedStream(original, false))
            ?? throw new InvalidDataException("The image cannot be decoded.");
        var (w, h) = (codec.Info.Width, codec.Info.Height);
        if ((long)w * h > MaxPixels) throw new InvalidDataException("The image is larger than 50 megapixels.");
        if (codec.FrameCount > 1) throw new InvalidDataException("Animated images keep their own format.");
        var info = new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul, SKColorSpace.CreateSrgb());
        var stored = new byte[(long)w * h * 4];
        var pin = System.Runtime.InteropServices.GCHandle.Alloc(stored, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            var result = codec.GetPixels(info, pin.AddrOfPinnedObject());
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                throw new InvalidDataException("The image cannot be decoded.");
        }
        finally
        {
            pin.Free();
        }
        var origin = codec.EncodedOrigin;
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default) return (stored, w, h);

        var swaps = Swaps(origin);
        var (width, height) = swaps ? (h, w) : (w, h);
        var upright = new byte[stored.Length];
        var source = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(stored);
        var target = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(upright.AsSpan());
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            // The stored pixel shown at (x, y), the inverse of Orientation below.
            var (sx, sy) = origin switch
            {
                SKEncodedOrigin.TopRight => (w - 1 - x, y),
                SKEncodedOrigin.BottomRight => (w - 1 - x, h - 1 - y),
                SKEncodedOrigin.BottomLeft => (x, h - 1 - y),
                SKEncodedOrigin.LeftTop => (y, x),
                SKEncodedOrigin.RightTop => (y, h - 1 - x),
                SKEncodedOrigin.RightBottom => (w - 1 - y, h - 1 - x),
                SKEncodedOrigin.LeftBottom => (w - 1 - y, x),
                _ => (x, y)
            };
            target[y * width + x] = source[sy * w + sx];
        }
        return (upright, width, height);
    }

    private static bool Swaps(SKEncodedOrigin origin) => origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
        or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;

    /// <summary>Maps stored pixel coordinates to displayed ones for each EXIF orientation.</summary>
    private static SKMatrix Orientation(SKEncodedOrigin origin, int w, int h) => origin switch
    {
        SKEncodedOrigin.TopRight => new(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new(0, -1, h, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new(0, -1, h, -1, 0, w, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new(0, 1, 0, -1, 0, w, 0, 0, 1),
        _ => SKMatrix.Identity
    };
}

/// <summary>
/// Resized copies, made on first request and kept in a private cache folder. The cache is disposable: backups leave
/// it out and a restored site rebuilds it on demand. Access is checked by the caller on every request.
/// </summary>
/// <summary>A resized copy an image can be served at, and whether it is on disk now.</summary>
public sealed record CachedCopy(int Width, int Height, long? Bytes)
{
    public bool Cached => Bytes is not null;
}

public sealed class MediaRenditions(IMediaFiles files, string folder, ILogger<MediaRenditions> logger)
{
    // Decoding a large photograph is memory- and CPU-heavy, so only a few run at once.
    private static readonly SemaphoreSlim Gate = new(Math.Clamp(Environment.ProcessorCount / 2, 1, 4));

    // Clearing bumps the generation of each width it clears. A request that arrived before the clear, including one
    // still waiting for the gate, answers with its render but does not write the copy back, so a cleared copy stays
    // cleared until a later request asks for it. Entries are a few bytes per cleared width, kept for the process's
    // life. The guard is per process: two instances sharing one data folder could each restore the other's copies.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(Guid, int), long> generations = new();
    private readonly Lock writes = new();

    private string PathFor(Guid id, int width) => Path.Combine(folder, $"{id:N}-{width}.webp");

    public async Task<Stream?> OpenAsync(MediaAsset asset, int width, CancellationToken cancellationToken)
    {
        if (!asset.Renditions.Contains(width)) return null;
        var generation = generations.GetValueOrDefault((asset.Id, width));
        var path = PathFor(asset.Id, width);
        if (TryOpen(path) is { } cached) return cached;
        await Gate.WaitAsync(cancellationToken);
        try
        {
            if (TryOpen(path) is { } made) return made;
            byte[] bytes;
            using (var original = files.Open(asset.Id))
            {
                if (original is null) return null;
                try
                {
                    bytes = MediaImages.Render(original, width);
                }
                catch (Exception error) when (error is InvalidDataException or InvalidOperationException)
                {
                    logger.LogWarning("Cannot resize media {Id}: {Reason}", asset.Id, error.Message);
                    return null;
                }
            }
            Directory.CreateDirectory(folder);
            var temporary = $"{path}.{Guid.NewGuid():N}.partial";
            try
            {
                await File.WriteAllBytesAsync(temporary, bytes, cancellationToken);
                lock (writes)
                    if (generations.GetValueOrDefault((asset.Id, width)) == generation) File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                // The rendered bytes still answer the request if a scanner briefly holds the temporary file.
                try { File.Delete(temporary); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    logger.LogDebug("Cannot remove {Path}: {Reason}", temporary, error.Message);
                }
            }
            return new MemoryStream(bytes, writable: false);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static FileStream? TryOpen(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// The copies this image can be served at, with the size of each one already on disk. Only file metadata is read,
    /// so inspecting never renders a missing copy.
    /// </summary>
    public IReadOnlyList<CachedCopy> Inspect(MediaAsset asset) =>
        asset.Renditions.Select(width =>
        {
            return new CachedCopy(width, asset.RenditionHeight(width), LengthOf(new FileInfo(PathFor(asset.Id, width))));
        }).ToArray();

    /// <summary>Every cached copy of a file on disk, including any at a width it is no longer offered at.</summary>
    public (int Count, long Bytes) Total(Guid id)
    {
        if (!Directory.Exists(folder)) return (0, 0);
        var lengths = new DirectoryInfo(folder).EnumerateFiles($"{id:N}-*.webp").Select(LengthOf).OfType<long>().ToArray();
        return (lengths.Length, lengths.Sum());
    }

    // A clear can remove the file between the existence check and the length read.
    private static long? LengthOf(FileInfo file)
    {
        try { return file.Exists ? file.Length : null; }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    /// <summary>Removes one cached copy and returns the bytes freed, or null when it was not cached.</summary>
    public long? Forget(Guid id, int width)
    {
        if (!MediaAsset.RenditionWidths.Contains(width)) return null;
        lock (writes)
        {
            generations.AddOrUpdate((id, width), 1, (_, value) => value + 1);
            var file = new FileInfo(PathFor(id, width));
            if (!file.Exists) return null;
            var bytes = file.Length;
            file.Delete();
            return bytes;
        }
    }

    /// <summary>Removes every cached copy of a file, including any at widths no longer offered, and returns them.</summary>
    public (int Count, long Bytes) Forget(Guid id)
    {
        lock (writes)
        {
            foreach (var width in MediaAsset.RenditionWidths) generations.AddOrUpdate((id, width), 1, (_, value) => value + 1);
            if (!Directory.Exists(folder)) return (0, 0);
            var (count, bytes) = (0, 0L);
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles($"{id:N}-*.webp"))
            {
                var length = file.Length;
                file.Delete();
                (count, bytes) = (count + 1, bytes + length);
            }
            return (count, bytes);
        }
    }
}

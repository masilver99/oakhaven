using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Oakhaven.Core;
using SkiaSharp;

namespace Oakhaven.AspNetCore;

public static class MediaImages
{
    /// <summary>A 10 MB file can still declare enormous dimensions, so the decoded size is capped as well.</summary>
    public const long MaxPixels = 50_000_000;

    /// <summary>
    /// Reads an image's displayed size from its header, after applying camera orientation. Returns null when the
    /// bytes are not a readable image or the image is too large to process. Only the header is read.
    /// </summary>
    public static (int Width, int Height)? Inspect(Stream content)
    {
        using var codec = SKCodec.Create(new SKManagedStream(content, false));
        if (codec is null) return null;
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels) return null;
        return Swaps(codec.EncodedOrigin) ? (height, width) : (width, height);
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

    /// <summary>Records the size of images uploaded before dimensions were stored, so they gain resized copies.</summary>
    public static int MeasureExisting(IServiceProvider services)
    {
        var library = services.GetRequiredService<IMediaLibrary>();
        var files = services.GetRequiredService<IMediaFiles>();
        var measured = 0;
        foreach (var asset in library.Unmeasured(10_000))
        {
            using var stream = files.Open(asset.Id);
            if (stream is null || Inspect(stream) is not { } size) continue;
            library.Measure(asset.Id, size.Width, size.Height);
            measured++;
        }
        return measured;
    }
}

/// <summary>
/// Resized copies, made on first request and kept in a private cache folder. The cache is disposable: backups leave
/// it out and a restored site rebuilds it on demand. Access is checked by the caller on every request.
/// </summary>
public sealed class MediaRenditions(IMediaFiles files, string folder, ILogger<MediaRenditions> logger)
{
    // Decoding a large photograph is memory- and CPU-heavy, so only a few run at once.
    private static readonly SemaphoreSlim Gate = new(Math.Clamp(Environment.ProcessorCount / 2, 1, 4));

    private string PathFor(Guid id, int width) => Path.Combine(folder, $"{id:N}-{width}.webp");

    public async Task<Stream?> OpenAsync(MediaAsset asset, int width, CancellationToken cancellationToken)
    {
        if (!asset.Renditions.Contains(width)) return null;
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
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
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

    public void Forget(Guid id)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder, $"{id:N}-*.webp")) File.Delete(file);
    }
}

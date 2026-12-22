using System.Collections.Concurrent;
using System.Data.Common;
using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore;

public sealed record WebPPreview(Guid SourceId, int SourceVersion, WebPSettings Settings, byte[] Bytes, int Width, int Height);

/// <summary>
/// Full-size conversion of an image to a separate WebP draft. Encoding runs only for staff, one image at a time:
/// measured on a 50 megapixel photo, Photo peaks near 315 MB and Lossless near 1.4 GB (docs/WebP-Benchmark.md).
/// A compared result is kept briefly for its user, so creating the draft does not encode the same image twice.
/// </summary>
public sealed class WebPConversions(IMediaLibrary library, IMediaFiles files)
{
    private static readonly SemaphoreSlim Gate = new(1);
    /// <summary>Encodes waiting or running per staff account. Bulk conversion sends two at a time.</summary>
    private static readonly ConcurrentDictionary<string, int> InFlight = new();
    public const int PerUserLimit = 2;
    private static readonly MemoryCache Previews = new(new MemoryCacheOptions { SizeLimit = 96L * 1024 * 1024 });
    /// <summary>Lossless needs about 28 bytes per pixel at its peak, so it is limited below the upload maximum.</summary>
    public const long LosslessMaxPixels = 25_000_000;

    public static string? Version => WebPEncoder.Version;

    /// <summary>Why this file cannot be converted, or null when it can.</summary>
    public static string? Ineligible(MediaAsset asset, WebPSettings? settings = null)
    {
        if (WebPEncoder.Version is null) return "WebP conversion is not available on this server.";
        if (!asset.IsImage) return "PDFs stay as documents.";
        if (asset.ContentType == "image/webp") return "Already WebP.";
        if (asset.Animated) return "Animated images keep their format so they still move.";
        if (asset.Width is not { } w || asset.Height is not { } h) return "The image size is unknown.";
        if (w > WebPEncoder.MaxDimension || h > WebPEncoder.MaxDimension)
            return $"WebP supports at most {WebPEncoder.MaxDimension:N0} pixels on each side.";
        if (settings?.Lossless == true && (long)w * h > LosslessMaxPixels)
            return "Lossless is limited to 25 megapixels. Choose Photo for this image.";
        return null;
    }

    /// <summary>Measured: Lossless is smaller and exact for PNG and GIF graphics, while Photo suits camera JPEGs.</summary>
    public static WebPSettings DefaultFor(MediaAsset asset) =>
        asset.ContentType is "image/png" or "image/gif" && (long)(asset.Width ?? 0) * (asset.Height ?? 0) <= LosslessMaxPixels
            ? new(true, WebPSettings.LosslessEffort)
            : WebPSettings.Default;

    /// <summary>
    /// Encodes one image at full size. A staff account can have only a couple of encodes waiting or running, and an
    /// aborted request stops libwebp at its next progress report, so one account cannot keep the encoder busy alone.
    /// </summary>
    public async Task<WebPPreview> EncodeAsync(string user, MediaAsset asset, WebPSettings settings, CancellationToken cancellationToken)
    {
        if (Ineligible(asset, settings) is string reason) throw new InvalidDataException(reason);
        if (InFlight.AddOrUpdate(user, 1, (_, n) => n + 1) > PerUserLimit)
        {
            Leave(user);
            throw new InvalidDataException("Your other conversions are still running. Try again when they finish.");
        }
        try
        {
            return await EncodeQueuedAsync(asset, settings, cancellationToken);
        }
        catch (OutOfMemoryException)
        {
            throw new InsufficientMemoryException("Not enough memory to convert this image.");
        }
        finally
        {
            Leave(user);
        }
    }

    private static void Leave(string user)
    {
        if (InFlight.AddOrUpdate(user, 0, (_, n) => n - 1) <= 0) InFlight.TryRemove(new(user, 0));
    }

    private async Task<WebPPreview> EncodeQueuedAsync(MediaAsset asset, WebPSettings settings, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            using var original = files.Open(asset.Id) ?? throw new InvalidDataException("The original file is missing.");
            var (rgba, width, height) = MediaImages.DecodeUpright(original);
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = WebPEncoder.Encode(rgba, width, height, settings, cancellationToken);
            if (bytes.Length > MediaTypes.MaxBytes)
                throw new InvalidDataException("The WebP would exceed the 10 MB file limit. Choose Photo or a lower quality.");
            return new(asset.Id, asset.Version, settings, bytes, width, height);
        }
        finally
        {
            Gate.Release();
        }
    }

    public static string Remember(string user, WebPPreview preview)
    {
        var token = Guid.NewGuid().ToString("N");
        Previews.Set(Key(user, token), preview, new MemoryCacheEntryOptions
        {
            Size = preview.Bytes.Length, SlidingExpiration = TimeSpan.FromMinutes(10)
        });
        return token;
    }

    public static WebPPreview? Recall(string user, string? token) =>
        token is { Length: 32 } && Previews.TryGetValue(Key(user, token), out WebPPreview? preview) ? preview : null;

    private static string Key(string user, string token) => user + ":" + token;

    /// <summary>Saves the draft, or returns the earlier draft made from the same source version and settings.</summary>
    public async Task<MediaConversionResult> CreateAsync(MediaAsset source, WebPPreview encoded, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        await files.SaveAsync(id, new MemoryStream(encoded.Bytes, writable: false), cancellationToken);
        MediaConversionResult result;
        try
        {
            result = library.AddConversion(source.Id, source.Version, new(id, MediaTypes.SafeName(source.FileName, ".webp"),
                "image/webp", encoded.Bytes.Length, Convert.ToHexStringLower(SHA256.HashData(encoded.Bytes)),
                encoded.Width, encoded.Height, encoded.Settings.Describe(Version!)));
        }
        catch (DbException)
        {
            // A concurrent conversion of the same source can win the transaction. Report its draft instead.
            result = new(MediaChange.Stale);
        }
        catch
        {
            files.Delete(id);
            throw;
        }
        if (result.Id != id) files.Delete(id);
        if (result.Status == MediaChange.Stale && library.FindConversion(source.Id, encoded.Settings.Describe(Version!)) is Guid winner)
            return new(MediaChange.Saved, winner, true);
        return result;
    }
}

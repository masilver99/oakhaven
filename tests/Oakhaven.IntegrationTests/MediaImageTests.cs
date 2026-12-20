using System.Buffers.Binary;
using Microsoft.Extensions.Logging.Abstractions;
using Oakhaven.AspNetCore;
using Oakhaven.Core;
using SkiaSharp;

namespace Oakhaven.IntegrationTests;

public sealed class MediaImageTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "oakhaven-renditions-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    /// <summary>A picture whose left half is red and right half is blue.</summary>
    private static byte[] Picture(int width, int height, SKEncodedImageFormat format)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        using (var red = new SKPaint { Color = SKColors.Red })
            surface.Canvas.DrawRect(0, 0, width / 2f, height, red);
        using (var blue = new SKPaint { Color = SKColors.Blue })
            surface.Canvas.DrawRect(width / 2f, 0, width / 2f, height, blue);
        using var image = surface.Snapshot();
        using var data = image.Encode(format, 95);
        return data.ToArray();
    }

    /// <summary>Adds an EXIF block that tells viewers to rotate the picture, as phone cameras do.</summary>
    private static byte[] WithOrientation(byte[] jpeg, ushort orientation)
    {
        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'M', (byte)'M', 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08,
            0x00, 0x01, 0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, (byte)(orientation >> 8), (byte)orientation, 0, 0,
            0x00, 0x00, 0x00, 0x00
        ];
        return [.. jpeg[..2], .. exif, .. jpeg[2..]];
    }

    private static uint Crc(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }

    /// <summary>A tiny file whose header claims a 10,000 × 10,000 pixel image.</summary>
    private static byte[] DecompressionBomb()
    {
        var chunk = new byte[17];
        "IHDR"u8.CopyTo(chunk);
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(4), 10_000);
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(8), 10_000);
        chunk[12] = 8; chunk[13] = 2;
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc(chunk));
        return [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, .. chunk, .. crc];
    }

    private static SKColor Pixel(SKBitmap bitmap, double x, double y) =>
        bitmap.GetPixel((int)(x * (bitmap.Width - 1)), (int)(y * (bitmap.Height - 1)));

    [Fact]
    public void CameraOrientationIsAppliedAndMetadataDropped()
    {
        var photo = WithOrientation(Picture(400, 200, SKEncodedImageFormat.Jpeg), 6);
        Assert.Equal((200, 400), MediaImages.Inspect(new MemoryStream(photo)));

        var resized = MediaImages.Render(new MemoryStream(photo), 100);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(resized, 0, 4));
        Assert.DoesNotContain("Exif", System.Text.Encoding.Latin1.GetString(resized));
        using var bitmap = SKBitmap.Decode(resized);
        Assert.Equal((100, 200), (bitmap.Width, bitmap.Height));
        // Turned a quarter clockwise, the red left half is now on top.
        Assert.True(Pixel(bitmap, 0.5, 0.1).Red > 200 && Pixel(bitmap, 0.5, 0.1).Blue < 60);
        Assert.True(Pixel(bitmap, 0.5, 0.9).Blue > 200 && Pixel(bitmap, 0.5, 0.9).Red < 60);

        using var plain = SKBitmap.Decode(MediaImages.Render(new MemoryStream(Picture(400, 200, SKEncodedImageFormat.Png)), 320));
        Assert.Equal((320, 160), (plain.Width, plain.Height));
        Assert.True(Pixel(plain, 0.1, 0.5).Red > 200 && Pixel(plain, 0.9, 0.5).Blue > 200);
    }

    [Fact]
    public void UnreadableAndOversizedImagesAreRefused()
    {
        Assert.Null(MediaImages.Inspect(new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6])));
        Assert.Null(MediaImages.Inspect(new MemoryStream(DecompressionBomb())));
        Assert.Throws<InvalidDataException>(() => MediaImages.Render(new MemoryStream(DecompressionBomb()), 320));
        Assert.Equal((64, 32), MediaImages.Inspect(new MemoryStream(Picture(64, 32, SKEncodedImageFormat.Webp))));
    }

    private static MediaAsset Asset(string type, int? width) => new(Guid.NewGuid(), "a", type, 1, "", "", null, true,
        DateTimeOffset.UnixEpoch, 1, width, width / 2);

    [Fact]
    public void OnlyStillImagesWiderThanACopyGetCopies()
    {
        Assert.Equal([320, 640, 1280], Asset("image/jpeg", 1500).Renditions);
        Assert.Equal([320, 640, 1280, 2048], Asset("image/png", 6000).Renditions);
        Assert.Empty(Asset("image/jpeg", 320).Renditions);
        Assert.Empty(Asset("image/gif", 1500).Renditions);
        Assert.Empty(Asset("image/webp", 1500).Renditions);
        Assert.Empty(Asset("image/jpeg", null).Renditions);
        Assert.Empty(Asset("application/pdf", null).Renditions);
    }

    [Fact]
    public async Task CopiesAreMadeOnceAndForgottenWithTheAsset()
    {
        var files = new MemoryMediaFiles();
        var asset = Asset("image/png", 700) with { Height = 350 };
        await files.SaveAsync(asset.Id, new MemoryStream(Picture(700, 350, SKEncodedImageFormat.Png)), default);
        var renditions = new MediaRenditions(files, folder, NullLogger<MediaRenditions>.Instance);

        Assert.Null(await renditions.OpenAsync(asset, 1280, default));
        Assert.Null(await renditions.OpenAsync(asset, 500, default));
        await using (var first = await renditions.OpenAsync(asset, 640, default))
        using (var bitmap = SKBitmap.Decode(first))
            Assert.Equal((640, 320), (bitmap.Width, bitmap.Height));
        var cached = Assert.Single(Directory.GetFiles(folder));

        // The second request is served from the cache, even after the original is gone.
        files.Delete(asset.Id);
        await using (var second = await renditions.OpenAsync(asset, 640, default))
            Assert.NotNull(second);
        Assert.Null(await renditions.OpenAsync(asset, 320, default));

        renditions.Forget(asset.Id);
        Assert.False(File.Exists(cached));
    }
}

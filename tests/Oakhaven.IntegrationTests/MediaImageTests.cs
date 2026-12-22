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

    /// <summary>
    /// A GIF whose left half is red and right half blue, with the colours swapped on each further frame. Skia cannot
    /// write GIF, so the file is built by hand: each pixel follows a clear code, which keeps LZW codes three bits wide.
    /// </summary>
    internal static byte[] Gif(int width, int height, int frames)
    {
        var gif = new List<byte>("GIF89a"u8.ToArray());
        void Short(int value) { gif.Add((byte)value); gif.Add((byte)(value >> 8)); }
        Short(width); Short(height);
        gif.AddRange([0x81, 0, 0, 255, 0, 0, 0, 0, 255, 0, 255, 0, 255, 255, 255]);
        if (frames > 1) gif.AddRange([0x21, 0xFF, 11, .. "NETSCAPE2.0"u8.ToArray(), 3, 1, 0, 0, 0]);
        for (var frame = 0; frame < frames; frame++)
        {
            gif.AddRange([0x21, 0xF9, 4, 0, 10, 0, 0, 0, 0x2C]);
            Short(0); Short(0); Short(width); Short(height);
            gif.AddRange([0, 2]);
            var data = new List<byte>();
            var (bits, count) = (0, 0);
            void Code(int code)
            {
                bits |= code << count;
                for (count += 3; count >= 8; count -= 8, bits >>= 8) data.Add((byte)bits);
            }
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    Code(4);
                    Code((x < width / 2 ? 0 : 1) ^ (frame & 1));
                }
            Code(5);
            if (count > 0) data.Add((byte)bits);
            foreach (var block in data.Chunk(255)) gif.AddRange([(byte)block.Length, .. block]);
            gif.Add(0);
        }
        gif.Add(0x3B);
        return [.. gif];
    }

    /// <summary>An animated WebP whose frames are Skia's still WebP encoding of <see cref="Picture"/>.</summary>
    internal static byte[] AnimatedWebp(int width, int height, int frames)
    {
        var still = Picture(width, height, SKEncodedImageFormat.Webp);
        // A still file is RIFF, size, WEBP, then an optional VP8X header and the image chunks that form one frame.
        var image = still.AsSpan(12);
        if (image[..4].SequenceEqual("VP8X"u8)) image = image[18..];
        static byte[] Chunk(string kind, byte[] payload) =>
            [.. System.Text.Encoding.ASCII.GetBytes(kind), .. BitConverter.GetBytes(payload.Length), .. payload,
                .. payload.Length % 2 == 1 ? new byte[1] : []];
        static byte[] Three(int value) => [(byte)value, (byte)(value >> 8), (byte)(value >> 16)];
        var body = new List<byte>("WEBP"u8.ToArray());
        body.AddRange(Chunk("VP8X", [0x02, 0, 0, 0, .. Three(width - 1), .. Three(height - 1)]));
        body.AddRange(Chunk("ANIM", [255, 255, 255, 255, 0, 0]));
        for (var frame = 0; frame < frames; frame++)
            body.AddRange(Chunk("ANMF", [.. Three(0), .. Three(0), .. Three(width - 1), .. Three(height - 1),
                .. Three(100), 0, .. image]));
        return [.. "RIFF"u8.ToArray(), .. BitConverter.GetBytes(body.Count), .. body];
    }

    private static SKColor Pixel(SKBitmap bitmap, double x, double y) =>
        bitmap.GetPixel((int)(x * (bitmap.Width - 1)), (int)(y * (bitmap.Height - 1)));

    [Fact]
    public void CameraOrientationIsAppliedAndMetadataDropped()
    {
        var photo = WithOrientation(Picture(400, 200, SKEncodedImageFormat.Jpeg), 6);
        Assert.Equal((200, 400, false), MediaImages.Inspect(new MemoryStream(photo)));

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
        Assert.Equal((64, 32, false), MediaImages.Inspect(new MemoryStream(Picture(64, 32, SKEncodedImageFormat.Webp))));
    }

    [Fact]
    public void AnimationIsDetectedAndOnlyStillFramesAreResized()
    {
        Assert.Equal((400, 200, false), MediaImages.Inspect(new MemoryStream(Gif(400, 200, 1))));
        Assert.Equal((40, 20, true), MediaImages.Inspect(new MemoryStream(Gif(40, 20, 3))));
        Assert.Equal((400, 200, true), MediaImages.Inspect(new MemoryStream(AnimatedWebp(400, 200, 2))));

        using (var gif = SKBitmap.Decode(MediaImages.Render(new MemoryStream(Gif(400, 200, 1)), 320)))
        {
            Assert.Equal((320, 160), (gif.Width, gif.Height));
            Assert.True(Pixel(gif, 0.1, 0.5).Red > 200 && Pixel(gif, 0.9, 0.5).Blue > 200);
        }
        using (var webp = SKBitmap.Decode(MediaImages.Render(new MemoryStream(Picture(400, 200, SKEncodedImageFormat.Webp)), 320)))
            Assert.Equal((320, 160), (webp.Width, webp.Height));
        // A copy would freeze an animation on its first frame.
        Assert.Throws<InvalidDataException>(() => MediaImages.Render(new MemoryStream(Gif(400, 200, 2)), 320));
        Assert.Throws<InvalidDataException>(() => MediaImages.Render(new MemoryStream(AnimatedWebp(400, 200, 2)), 320));
    }

    private static MediaAsset Asset(string type, int? width, bool animated = false) => new(Guid.NewGuid(), "a", type,
        1, "", "", null, true, DateTimeOffset.UnixEpoch, 1, width, width / 2, animated);

    [Fact]
    public void OnlyStillImagesWiderThanACopyGetCopies()
    {
        Assert.Equal([320, 640, 1280], Asset("image/jpeg", 1500).Renditions);
        Assert.Equal([320, 640, 1280, 2048], Asset("image/png", 6000).Renditions);
        Assert.Empty(Asset("image/jpeg", 320).Renditions);
        Assert.Equal([320, 640, 1280], Asset("image/gif", 1500).Renditions);
        Assert.Equal([320, 640, 1280], Asset("image/webp", 1500).Renditions);
        Assert.Empty(Asset("image/gif", 1500, animated: true).Renditions);
        Assert.Empty(Asset("image/webp", 1500, animated: true).Renditions);
        Assert.Empty(Asset("image/jpeg", null).Renditions);
        Assert.Empty(Asset("application/pdf", null).Renditions);
    }

    [Fact]
    public void RequestedSizesSnapToTheNextCopyUp()
    {
        var photo = Asset("image/jpeg", 1500); // 1500 × 750: copies at 320, 640 and 1280.
        Assert.Equal(320, photo.NearestRendition(1, null));
        Assert.Equal(320, photo.NearestRendition(320, null));
        Assert.Equal(640, photo.NearestRendition(321, null));
        Assert.Equal(1280, photo.NearestRendition(1000, null));
        // Wider than every copy: the original is the nearest.
        Assert.Null(photo.NearestRendition(1281, null));
        Assert.Null(photo.NearestRendition(int.MaxValue, null));
        // A height of 200 needs 400 pixels across at 2:1.
        Assert.Equal(640, photo.NearestRendition(null, 200));
        Assert.Equal(320, photo.NearestRendition(null, 160));
        Assert.Null(photo.NearestRendition(null, int.MaxValue));
        // Both given: the larger width wins, so the image fills the box.
        Assert.Equal(640, photo.NearestRendition(100, 200));
        Assert.Equal(1280, photo.NearestRendition(1000, 100));
        Assert.Null(photo.NearestRendition(0, -5));
        Assert.Null(photo.NearestRendition(null, null));
        Assert.Null(Asset("image/gif", 1500, animated: true).NearestRendition(320, null));
        Assert.Null(Asset("application/pdf", null).NearestRendition(320, null));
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

    [Fact]
    public async Task InspectingReadsStatusAndClearingOneSizeKeepsTheRest()
    {
        var files = new MemoryMediaFiles();
        var asset = Asset("image/png", 1500);
        await files.SaveAsync(asset.Id, new MemoryStream(Picture(1500, 750, SKEncodedImageFormat.Png)), default);
        var renditions = new MediaRenditions(files, folder, NullLogger<MediaRenditions>.Instance);

        // Status comes from the disk alone: nothing is rendered and no folder is created.
        var before = renditions.Inspect(asset);
        Assert.Equal([(320, 160), (640, 320), (1280, 640)], before.Select(c => (c.Width, c.Height)));
        Assert.All(before, copy => Assert.False(copy.Cached));
        Assert.False(Directory.Exists(folder));

        foreach (var width in new[] { 320, 640 })
            await using (await renditions.OpenAsync(asset, width, default)) { }
        var status = renditions.Inspect(asset);
        Assert.Equal([true, true, false], status.Select(c => c.Cached));
        Assert.Equal(new FileInfo(Path.Combine(folder, $"{asset.Id:N}-320.webp")).Length, status[0].Bytes);
        Assert.Equal(2, Directory.GetFiles(folder).Length);

        // Clearing one size frees exactly that file, keeps the other copy and the original, and is idempotent.
        Assert.Equal(status[0].Bytes, renditions.Forget(asset.Id, 320));
        Assert.Null(renditions.Forget(asset.Id, 320));
        Assert.Null(renditions.Forget(asset.Id, 500));
        Assert.Equal([false, true, false], renditions.Inspect(asset).Select(c => c.Cached));
        await using (var original = files.Open(asset.Id)) Assert.NotNull(original);

        // The next request makes it again.
        await using (await renditions.OpenAsync(asset, 320, default)) { }
        Assert.Equal([true, true, false], renditions.Inspect(asset).Select(c => c.Cached));
        Assert.Equal((2, status[0].Bytes!.Value + status[1].Bytes!.Value), renditions.Forget(asset.Id));
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task ARenderStartedBeforeAClearDoesNotWriteItsCopyBack()
    {
        using var files = new GatedFiles();
        var asset = Asset("image/png", 700);
        await files.SaveAsync(asset.Id, new MemoryStream(Picture(700, 350, SKEncodedImageFormat.Png)), default);
        var renditions = new MediaRenditions(files, folder, NullLogger<MediaRenditions>.Instance);

        files.Hold.Reset();
        var render = Task.Run(() => renditions.OpenAsync(asset, 640, default));
        Assert.True(files.Opened.Wait(TimeSpan.FromSeconds(10)));
        Assert.Null(renditions.Forget(asset.Id, 640));
        files.Hold.Set();
        // The request in flight is still answered, but its copy is not kept.
        await using (var stream = await render) Assert.NotNull(stream);
        Assert.False(renditions.Inspect(asset).Single(c => c.Width == 640).Cached);

        await using (await renditions.OpenAsync(asset, 640, default)) { }
        Assert.True(renditions.Inspect(asset).Single(c => c.Width == 640).Cached);

        // Clearing one width leaves a render of another width alone.
        files.Hold.Reset();
        files.Opened.Reset();
        var other = Task.Run(() => renditions.OpenAsync(asset, 320, default));
        Assert.True(files.Opened.Wait(TimeSpan.FromSeconds(10)));
        Assert.NotNull(renditions.Forget(asset.Id, 640));
        files.Hold.Set();
        await using (await other) { }
        Assert.Equal([true, false], renditions.Inspect(asset).Select(c => c.Cached));
    }

    [Fact]
    public async Task ARequestQueuedBehindTheGateBeforeAClearDoesNotWriteItsCopyBack()
    {
        using var files = new GatedFiles();
        var renditions = new MediaRenditions(files, folder, NullLogger<MediaRenditions>.Instance);
        var target = Asset("image/png", 700);
        await files.SaveAsync(target.Id, new MemoryStream(Picture(700, 350, SKEncodedImageFormat.Png)), default);
        files.Hold.Reset();
        // Fill every render slot with held renders, so the next request waits at the gate.
        var gate = (SemaphoreSlim)typeof(MediaRenditions).GetField("Gate",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        var fillers = new List<Task<Stream?>>();
        while (gate.CurrentCount > 0 && fillers.Count < 8)
        {
            var filler = Asset("image/png", 700);
            await files.SaveAsync(filler.Id, new MemoryStream(Picture(700, 350, SKEncodedImageFormat.Png)), default);
            files.Opened.Reset();
            fillers.Add(Task.Run(() => renditions.OpenAsync(filler, 640, default)));
            Assert.True(files.Opened.Wait(TimeSpan.FromSeconds(10)));
        }
        try
        {
            Assert.Equal(0, gate.CurrentCount);
            // Calling OpenAsync directly runs synchronously to the gate wait, so the request has arrived (and
            // taken its generation snapshot) before the clear below; Task.Run might not schedule until after it.
            var queued = renditions.OpenAsync(target, 640, default);
            Assert.False(queued.IsCompleted);
            Assert.Null(renditions.Forget(target.Id, 640));
            files.Hold.Set();
            await using (var stream = await queued) Assert.NotNull(stream);
            Assert.False(renditions.Inspect(target).Single(c => c.Width == 640).Cached);
        }
        finally
        {
            files.Hold.Set();
            foreach (var filler in fillers) await using (await filler) { }
        }
    }

    [Fact]
    public void CropPositionsAreComposedToAHundredthOfAPercent()
    {
        var header = new ImageCrop("header", "Page header", 3, 1);
        var portrait = Asset("image/jpeg", 800) with { Height = 1200 };
        Assert.Equal("oak-crop crop-header", MediaCrops.Classes(portrait, header));
        // A 3:1 band of a portrait image has 933 spare pixels; 45% down puts it 43.57% of the way.
        Assert.Equal("oak-crop crop-header oak-fx-50 oak-fy-43 oak-fyt-5 oak-fyh-7",
            MediaCrops.Classes(portrait with { Focus = new(9500, 4500) }, header));
        Assert.Equal("oak-crop crop-header oak-fx-50 oak-fy-100",
            MediaCrops.Classes(portrait with { Focus = new(0, 10000) }, header));
        Assert.Equal("oak-crop crop-header", MediaCrops.Classes(Asset("image/gif", 800, animated: true) with { Focus = new(0, 0) }, header));
        // Just short of the bottom rounds up to the last class, which exists, rather than past it.
        var tall = Asset("image/jpeg", 1000) with { Height = 1_000_000 };
        var nearBottom = MediaCrops.Classes(tall with { Focus = new(5000, 9999) }, header);
        Assert.Matches(@"oak-fy-(99|100)( |$)", nearBottom);
        Assert.DoesNotMatch(@"oak-fy-10[1-9]|oak-fyt-10|oak-fyh-10", nearBottom);
    }

    [Fact]
    public void TheInspectorExplainsMissingCopies()
    {
        Assert.Null(Asset("image/jpeg", 3000).RenditionNote());
        Assert.Contains("browsers always get the original", Asset("image/jpeg", 320).RenditionNote());
        Assert.Equal("No 1280, 2048 px copies: the original is 700 px wide and is served instead, since copies are never enlarged.",
            Asset("image/jpeg", 700).RenditionNote());
        Assert.StartsWith("No 2048 px copy:", Asset("image/png", 2000).RenditionNote());
        Assert.Contains("first frame", Asset("image/gif", 1500, animated: true).RenditionNote());
        Assert.StartsWith("PDFs", Asset("application/pdf", null).RenditionNote());
        Assert.Contains("unknown", Asset("image/jpeg", null).RenditionNote());
        Assert.Contains("unknown", (Asset("image/jpeg", 1500) with { Height = null }).RenditionNote());
        Assert.Empty((Asset("image/jpeg", 1500) with { Height = null }).Renditions);
    }

    /// <summary>Pauses inside Open until the test lets the render continue.</summary>
    private sealed class GatedFiles : IMediaFiles, IDisposable
    {
        public void Dispose()
        {
            Hold.Set();
            Hold.Dispose();
            Opened.Dispose();
        }
        private readonly MemoryMediaFiles inner = new();
        public ManualResetEventSlim Hold { get; } = new(true);
        public ManualResetEventSlim Opened { get; } = new();
        public Task SaveAsync(Guid id, Stream content, CancellationToken cancellationToken) => inner.SaveAsync(id, content, cancellationToken);
        public void Delete(Guid id) => inner.Delete(id);
        public Stream? Open(Guid id)
        {
            Opened.Set();
            Hold.Wait(TimeSpan.FromSeconds(10));
            return inner.Open(id);
        }
    }
}

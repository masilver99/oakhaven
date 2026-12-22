using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.AspNetCore;
using Oakhaven.Authoring;
using Oakhaven.Persistence.Sqlite;
using Oakhaven.TeamPlanner;
using Oakhaven.Core;
using SkiaSharp;

namespace Oakhaven.IntegrationTests;

public sealed class WebPTests
{
    private static byte[] Png(SKImageInfo info, Action<SKCanvas> draw)
    {
        using var surface = SKSurface.Create(info);
        draw(surface.Canvas);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static byte[] Pixels(byte[] webp, int width, int height)
    {
        using var bitmap = SKBitmap.Decode(webp, new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul, SKColorSpace.CreateSrgb()));
        return bitmap.GetPixelSpan().ToArray();
    }

    /// <summary>RIFF chunk IDs of a WebP file.</summary>
    private static List<string> Chunks(byte[] webp)
    {
        Assert.Equal("RIFF", Encoding.ASCII.GetString(webp, 0, 4));
        Assert.Equal("WEBP", Encoding.ASCII.GetString(webp, 8, 4));
        var found = new List<string>();
        for (var at = 12; at + 8 <= webp.Length;)
        {
            found.Add(Encoding.ASCII.GetString(webp, at, 4));
            var size = BitConverter.ToInt32(webp, at + 4);
            at += 8 + size + (size & 1);
        }
        return found;
    }

    [Fact]
    public void LibWebPLoadsFromThePackagedNativeRuntime() => Assert.Equal("1.6.0", WebPEncoder.Version);

    [Fact]
    public void LosslessKeepsEveryVisiblePixelAndAlpha()
    {
        var png = Png(new SKImageInfo(120, 80, SKColorType.Rgba8888, SKAlphaType.Premul), canvas =>
        {
            canvas.Clear(SKColors.Transparent);
            using var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 90), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4) };
            canvas.DrawCircle(60, 40, 30, shadow);
            using var fill = new SKPaint { Color = new SKColor(30, 140, 70), IsAntialias = true };
            canvas.DrawCircle(56, 36, 26, fill);
        });
        var (rgba, w, h) = MediaImages.DecodeUpright(new MemoryStream(png));
        Assert.True(WebPEncoder.HasTransparency(rgba));

        var lossless = Pixels(WebPEncoder.Encode(rgba, w, h, new(true, WebPSettings.LosslessEffort)), w, h);
        for (var i = 0; i < rgba.Length; i += 4)
        {
            Assert.Equal(rgba[i + 3], lossless[i + 3]);
            // libwebp may change colour under fully transparent pixels, which is invisible.
            if (rgba[i + 3] != 0) Assert.Equal(rgba.AsSpan(i, 3).ToArray(), lossless.AsSpan(i, 3).ToArray());
        }

        // Photo compresses colour, but alpha is stored losslessly at the default alpha quality of 100.
        var photo = Pixels(WebPEncoder.Encode(rgba, w, h, WebPSettings.Default), w, h);
        for (var i = 3; i < rgba.Length; i += 4) Assert.Equal(rgba[i], photo[i]);
    }

    [Fact]
    public void OutputCarriesNoEmbeddedMetadataOrProfile()
    {
        var png = Png(new SKImageInfo(64, 48, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Srgb, SKColorSpaceXyz.DisplayP3)),
            canvas => canvas.Clear(new SKColor(180, 120, 60)));
        var (rgba, w, h) = MediaImages.DecodeUpright(new MemoryStream(png));
        foreach (var settings in new WebPSettings[] { WebPSettings.Default, new(true, 95) })
        {
            var chunks = Chunks(WebPEncoder.Encode(rgba, w, h, settings));
            Assert.DoesNotContain("EXIF", chunks);
            Assert.DoesNotContain("XMP ", chunks);
            Assert.DoesNotContain("ICCP", chunks);
        }
    }

    [Fact]
    public void EmbeddedProfilesAreConvertedToSrgb()
    {
        var p3 = SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Srgb, SKColorSpaceXyz.DisplayP3);
        var png = Png(new SKImageInfo(8, 8, SKColorType.Rgba8888, SKAlphaType.Premul, p3), canvas => canvas.Clear(new SKColor(60, 170, 90)));
        // Skia stores this sRGB colour as Display P3 values and embeds the P3 profile.
        using var codec = SKCodec.Create(new MemoryStream(png));
        using var raw = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        codec.GetPixels(raw.Info, raw.GetPixels());
        Assert.NotEqual(new byte[] { 60, 170, 90 }, raw.GetPixelSpan()[..3].ToArray());
        // Decoding converts back to sRGB, so an untagged WebP looks the same as the original in a browser.
        var (rgba, _, _) = MediaImages.DecodeUpright(new MemoryStream(png));
        for (var c = 0; c < 3; c++) Assert.InRange(Math.Abs(rgba[c] - new byte[] { 60, 170, 90 }[c]), 0, 1);
    }

    /// <summary>A JPEG with an EXIF orientation inserted after the start-of-image marker.</summary>
    private static byte[] OrientedJpeg(byte[] jpeg, ushort orientation)
    {
        var tiff = new List<byte>("II*\0"u8.ToArray());
        tiff.AddRange(BitConverter.GetBytes(8));
        tiff.AddRange(BitConverter.GetBytes((ushort)1));
        tiff.AddRange(BitConverter.GetBytes((ushort)0x0112));
        tiff.AddRange(BitConverter.GetBytes((ushort)3));
        tiff.AddRange(BitConverter.GetBytes(1));
        tiff.AddRange(BitConverter.GetBytes((uint)orientation));
        tiff.AddRange(BitConverter.GetBytes(0));
        var payload = "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
        var length = payload.Length + 2;
        return [0xFF, 0xD8, 0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. payload, .. jpeg[2..]];
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)]
    public void OrientationMatchesTheResizePath(ushort orientation)
    {
        // Four flat quadrants survive JPEG well enough to compare their centres.
        using var surface = SKSurface.Create(new SKImageInfo(64, 32));
        var colours = new[] { SKColors.Red, SKColors.Lime, SKColors.Blue, SKColors.Yellow };
        for (var q = 0; q < 4; q++)
        {
            using var paint = new SKPaint { Color = colours[q] };
            surface.Canvas.DrawRect(q % 2 * 32, q / 2 * 16, 32, 16, paint);
        }
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        var jpeg = OrientedJpeg(data.ToArray(), orientation);

        var (rgba, w, h) = MediaImages.DecodeUpright(new MemoryStream(jpeg));
        Assert.Equal(MediaImages.Inspect(new MemoryStream(jpeg))!.Value.Width, w);
        Assert.Equal(orientation >= 5 ? (32, 64) : (64, 32), (w, h));
        var resized = Pixels(MediaImages.Render(new MemoryStream(jpeg), w), w, h);
        foreach (var (x, y) in new[] { (w / 4, h / 4), (3 * w / 4, h / 4), (w / 4, 3 * h / 4), (3 * w / 4, 3 * h / 4) })
        {
            var at = (y * w + x) * 4;
            for (var c = 0; c < 3; c++) Assert.InRange(Math.Abs(rgba[at + c] - resized[at + c]), 0, 40);
        }
    }

    [Fact]
    public void OpaqueLosslessIsExact()
    {
        var png = Png(new SKImageInfo(96, 64), canvas =>
        {
            canvas.Clear(new SKColor(250, 245, 230));
            using var paint = new SKPaint { Color = new SKColor(20, 60, 140), IsAntialias = true };
            using var font = new SKFont(SKTypeface.Default, 14);
            canvas.DrawText("Oak FC 2027", 4, 30, SKTextAlign.Left, font, paint);
        });
        var (rgba, w, h) = MediaImages.DecodeUpright(new MemoryStream(png));
        Assert.False(WebPEncoder.HasTransparency(rgba));
        Assert.Equal(rgba, Pixels(WebPEncoder.Encode(rgba, w, h, new(true, WebPSettings.LosslessEffort)), w, h));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbortedRequestStopsTheEncoder(bool lossless)
    {
        var rgba = new byte[256 * 256 * 4];
        Random.Shared.NextBytes(rgba);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => WebPEncoder.Encode(rgba, 256, 256, new(lossless, 90), cancelled.Token));
    }

    [Fact]
    public void ComparedResultsBelongToTheirUser()
    {
        var preview = new WebPPreview(Guid.NewGuid(), 1, WebPSettings.Default, [1, 2, 3], 1, 1);
        var token = WebPConversions.Remember("staff-a", preview);
        Assert.Same(preview, WebPConversions.Recall("staff-a", token));
        Assert.Null(WebPConversions.Recall("staff-b", token));
        Assert.Null(WebPConversions.Recall("staff-a", "not-a-token"));
    }

    [Fact]
    public async Task ConcurrentConversionsOfOneFileMakeOneDraft()
    {
        var file = Path.Combine(Path.GetTempPath(), "oak-webp-" + Guid.NewGuid().ToString("N") + ".db");
        var stored = new MemoryMediaFiles();
        try
        {
            var builder = new ServiceCollection().AddOakhaven(cms =>
            {
                cms.Page("page", "Page");
                cms.Collection("players", "Players", [], r => r.Name);
            }, new TeamPlannerModule("players"));
            builder.AddOakhavenSqlite(file);
            builder.AddSingleton<IMediaFiles>(stored);
            await using var services = builder.BuildServiceProvider(validateScopes: true);
            using (var setup = services.CreateScope())
                setup.ServiceProvider.GetRequiredService<ISiteInitializer>().Initialize(
                    [new("/", "page", new(new Dictionary<string, string> { ["title"] = "Home" }, []))]);

            var png = Png(new SKImageInfo(64, 64), canvas => canvas.Clear(SKColors.SeaGreen));
            var source = new MediaAsset(Guid.NewGuid(), "crest.png", "image/png", png.Length, new string('a', 64), "Crest",
                null, true, DateTimeOffset.UnixEpoch, 1, 64, 64);
            stored.Files[source.Id] = png;
            using (var scope = services.CreateScope())
                scope.ServiceProvider.GetRequiredService<IMediaLibrary>().Add(source);

            async Task<MediaConversionResult> Convert(string user)
            {
                using var scope = services.CreateScope();
                var conversions = scope.ServiceProvider.GetRequiredService<WebPConversions>();
                var encoded = await conversions.EncodeAsync(user, source, WebPConversions.DefaultFor(source), default);
                return await conversions.CreateAsync(source, encoded, default);
            }
            var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Convert("staff-" + i)));
            Assert.All(results, r => Assert.Equal(MediaChange.Saved, r.Status));
            Assert.Single(results.Select(r => r.Id).Distinct());
            Assert.Single(results, r => !r.Existing);
            // Only the source and the one draft remain; losing attempts removed their files.
            Assert.Equal(2, stored.Files.Count);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }

    [Fact]
    public void IneligibleFilesExplainWhy()
    {
        MediaAsset File(string type, int w = 100, int h = 100, bool animated = false) =>
            new(Guid.NewGuid(), "f", type, 1, "", "", null, false, DateTimeOffset.UnixEpoch, 1, w, h, animated);
        Assert.Null(WebPConversions.Ineligible(File("image/jpeg")));
        Assert.Equal("Already WebP.", WebPConversions.Ineligible(File("image/webp")));
        Assert.Equal("PDFs stay as documents.", WebPConversions.Ineligible(File("application/pdf", 0, 0)));
        Assert.Contains("still move", WebPConversions.Ineligible(File("image/gif", animated: true)));
        Assert.Contains("16,383", WebPConversions.Ineligible(File("image/png", 20000, 100)));
        Assert.Contains("25 megapixels", WebPConversions.Ineligible(File("image/png", 6000, 5000), new(true, 95)));
        Assert.True(WebPConversions.DefaultFor(File("image/png")).Lossless);
        Assert.Equal(WebPSettings.Default, WebPConversions.DefaultFor(File("image/jpeg")));
    }
}

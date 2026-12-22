using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore.Pages;

public sealed partial class MediaLibraryModel
{
    public static string Bytes(long bytes) =>
        bytes < 1024 ? $"{bytes} B" : bytes < 1048576 ? $"{bytes / 1024d:0.#} KB" : $"{bytes / 1048576d:0.##} MB";

    /// <summary>"274 KB · 83% smaller" or "2.1 MB · 31% larger than the original".</summary>
    public static string Comparison(long output, long source)
    {
        if (source <= 0) return Bytes(output);
        var change = (output - source) * 100d / source;
        return Math.Abs(change) < 0.5 ? $"{Bytes(output)} · about the same size"
            : change < 0 ? $"{Bytes(output)} · {-change:0}% smaller"
            : $"{Bytes(output)} · {change:0}% larger than the original";
    }

    private string Viewer => User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "";
    private WebPConversions Conversions => HttpContext.RequestServices.GetRequiredService<WebPConversions>();
    private static JsonResult Reply(object value) => new(value) { StatusCode = 200 };

    /// <summary>"auto" picks per file: Lossless for PNG and GIF graphics, Photo at the given quality otherwise.</summary>
    private static WebPSettings? Choose(MediaAsset asset, string? mode, int? quality) => mode == "auto"
        ? WebPConversions.DefaultFor(asset) is { Lossless: true } lossless ? lossless : WebPSettings.Parse("photo", quality)
        : WebPSettings.Parse(mode, quality);

    /// <summary>Encodes at full size so an editor can compare before creating a draft. Only staff reach /admin.</summary>
    public async Task<IActionResult> OnPostWebPCompareAsync(Guid id, int version, string? mode, int? quality)
    {
        if (mode is not ("auto" or "photo" or "lossless") || quality is < 0 or > 100) return BadRequest();
        if (library.Get(id) is not { } asset) return Reply(new { ok = false, message = "File no longer available." });
        var settings = Choose(asset, mode, quality)!;
        if (asset.Version != version) return Reply(new { ok = false, message = "File changed. Reload before converting." });
        if (WebPConversions.Ineligible(asset, settings) is string reason) return Reply(new { ok = false, message = reason });
        try
        {
            var preview = await Conversions.EncodeAsync(Viewer, asset, settings, HttpContext.RequestAborted);
            return Reply(new
            {
                ok = true, token = WebPConversions.Remember(Viewer, preview), bytes = preview.Bytes.Length,
                larger = preview.Bytes.Length > asset.Length, message = Comparison(preview.Bytes.Length, asset.Length),
                settings = settings.Describe(WebPConversions.Version!)
            });
        }
        catch (Exception e) when (e is InvalidDataException or InsufficientMemoryException)
        {
            return Reply(new { ok = false, message = e.Message });
        }
    }

    public IActionResult OnGetWebPPreview(string? token)
    {
        if (WebPConversions.Recall(Viewer, token) is not { } preview) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        return File(preview.Bytes, "image/webp");
    }

    /// <summary>
    /// Creates a separate WebP draft. The source and every page using it stay unchanged. A repeat for the same source
    /// version and settings returns the earlier draft, so retrying a batch never duplicates successes.
    /// </summary>
    public async Task<IActionResult> OnPostConvertAsync(Guid id, int version, string? mode, int? quality, string? token)
    {
        var json = Request.Headers.Accept.ToString().Contains("application/json", StringComparison.Ordinal);
        IActionResult Fail(string message) => json ? Reply(new { saved = false, message }) : Show(error: message, selected: id);
        if (mode is not ("auto" or "photo" or "lossless") || quality is < 0 or > 100) return BadRequest();
        if (library.Get(id) is not { } asset) return Fail("File no longer available.");
        var settings = Choose(asset, mode, quality)!;
        if (asset.Version != version) return Fail("File changed. Reload and reselect it.");
        if (WebPConversions.Ineligible(asset, settings) is string reason) return Fail(reason);

        MediaConversionResult result;
        WebPPreview? encoded = null;
        if (library.FindConversion(id, settings.Describe(WebPConversions.Version!)) is Guid earlier)
            result = new(MediaChange.Saved, earlier, true);
        else
        {
            encoded = WebPConversions.Recall(Viewer, token) is { } kept && kept.SourceId == id &&
                kept.SourceVersion == version && kept.Settings == settings ? kept : null;
            try
            {
                encoded ??= await Conversions.EncodeAsync(Viewer, asset, settings, HttpContext.RequestAborted);
            }
            catch (Exception e) when (e is InvalidDataException or InsufficientMemoryException)
            {
                return Fail(e.Message);
            }
            result = await Conversions.CreateAsync(asset, encoded, HttpContext.RequestAborted);
        }
        if (result.Status != MediaChange.Saved || result.Id is not Guid created)
            return Fail(result.Status == MediaChange.NotFound ? "File no longer available." : "File changed. Reload and reselect it.");

        var message = result.Existing ? "Already converted with these settings."
            : $"WebP draft created · {Comparison(encoded!.Bytes.Length, asset.Length)}.";
        var url = QueryHelpers.AddQueryString("/admin/media", "selected", created.ToString());
        return json
            ? Reply(new { saved = true, message, id = created, url, existing = result.Existing })
            : LocalRedirect(QueryHelpers.AddQueryString(url, "notice", message + " The original is unchanged."));
    }
}

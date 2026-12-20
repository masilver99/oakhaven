using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore.Pages;

public sealed class MediaModel(IMediaLibrary library, IMediaFiles files, MediaRenditions renditions) : PageModel
{
    public async Task<IActionResult> OnGetAsync(Guid id, int? w)
    {
        // Drafts and unknown IDs look the same, so a guessed ID reveals nothing.
        if (library.Get(id) is not { Published: true } asset) return NotFound();
        switch (await HttpContext.DecideAsync(asset.Access))
        {
            case AccessOutcome.SignIn: return Challenge(MemberAccess.Scheme);
            case AccessOutcome.Denied: return StatusCode(StatusCodes.Status403Forbidden);
        }
        return await ServeAsync(Response, files, renditions, asset, w) ?? NotFound();
    }

    /// <summary>The original file, or a resized copy at one of the asset's offered widths.</summary>
    internal static async Task<IActionResult?> ServeAsync(HttpResponse response, IMediaFiles files,
        MediaRenditions renditions, MediaAsset asset, int? width)
    {
        var stream = width is { } w
            ? await renditions.OpenAsync(asset, w, response.HttpContext.RequestAborted)
            : files.Open(asset.Id);
        if (stream is null) return null;
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'self'; sandbox";
        // Documents download rather than render in the site's origin.
        return new FileStreamResult(stream, width is null ? asset.ContentType : "image/webp")
        {
            FileDownloadName = asset.IsImage ? null : asset.FileName, EnableRangeProcessing = true
        };
    }
}

public sealed class MediaFileModel(IMediaLibrary library, IMediaFiles files, MediaRenditions renditions) : PageModel
{
    // Staff preview, including drafts. The /admin cookie path and Staff policy protect it.
    public async Task<IActionResult> OnGetAsync(Guid id, int? w) =>
        library.Get(id) is { } asset
            ? await MediaModel.ServeAsync(Response, files, renditions, asset, w) ?? NotFound()
            : NotFound();
}

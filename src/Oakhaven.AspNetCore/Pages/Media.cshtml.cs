using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore.Pages;

public sealed class MediaModel(IMediaLibrary library, IMediaFiles files, MediaRenditions renditions) : PageModel
{
    public async Task<IActionResult> OnGetAsync(Guid id, int? w, int? h)
    {
        // Drafts and unknown IDs look the same, so a guessed ID reveals nothing.
        if (library.Get(id) is not { Published: true } asset) return NotFound();
        switch (await HttpContext.DecideAsync(asset.Access))
        {
            case AccessOutcome.SignIn: return Challenge(MemberAccess.Scheme);
            case AccessOutcome.Denied: return StatusCode(StatusCodes.Status403Forbidden);
        }
        return await ServeAsync(Response, files, renditions, asset, w, h) ?? NotFound();
    }

    /// <summary>
    /// The original file, or the resized copy nearest a requested width or height. Any size is accepted and answered
    /// with the best fit, without a redirect; Content-Location names the copy that was sent, such as <c>?w=640</c>.
    /// </summary>
    internal static async Task<IActionResult?> ServeAsync(HttpResponse response, IMediaFiles files,
        MediaRenditions renditions, MediaAsset asset, int? width, int? height)
    {
        var sized = width is not null || height is not null;
        var chosen = sized ? asset.NearestRendition(width, height) : null;
        var stream = chosen is { } w
            ? await renditions.OpenAsync(asset, w, response.HttpContext.RequestAborted)
            : files.Open(asset.Id);
        if (stream is null) return null;
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'self'; sandbox";
        if (sized)
        {
            var request = response.HttpContext.Request;
            response.Headers.ContentLocation = (request.PathBase + request.Path).ToUriComponent()
                + (chosen is { } c ? $"?w={c}" : "");
        }
        // Documents download rather than render in the site's origin.
        return new FileStreamResult(stream, chosen is null ? asset.ContentType : "image/webp")
        {
            FileDownloadName = asset.IsImage ? null : asset.FileName, EnableRangeProcessing = true
        };
    }
}

public sealed class MediaFileModel(IMediaLibrary library, IMediaFiles files, MediaRenditions renditions) : PageModel
{
    // Staff preview, including drafts. The /admin cookie path and Staff policy protect it.
    public async Task<IActionResult> OnGetAsync(Guid id, int? w, int? h, bool trash = false) =>
        (trash && User.CanPublish() ? library.GetTrashed(id) : trash ? null : library.Get(id)) is { } asset
            ? await MediaModel.ServeAsync(Response, files, renditions, asset, w, h) ?? NotFound()
            : NotFound();
}

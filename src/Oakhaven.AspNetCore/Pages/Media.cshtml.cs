using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore.Pages;

public sealed class MediaModel(IMediaLibrary library, IMediaFiles files) : PageModel
{
    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        // Drafts and unknown IDs look the same, so a guessed ID reveals nothing.
        if (library.Get(id) is not { Published: true } asset) return NotFound();
        switch (await HttpContext.DecideAsync(asset.Access))
        {
            case AccessOutcome.SignIn: return Challenge(MemberAccess.Scheme);
            case AccessOutcome.Denied: return StatusCode(StatusCodes.Status403Forbidden);
        }
        return Serve(Response, files, asset) ?? NotFound();
    }

    internal static IActionResult? Serve(HttpResponse response, IMediaFiles files, MediaAsset asset)
    {
        if (files.Open(asset.Id) is not { } stream) return null;
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'self'; sandbox";
        // Documents download rather than render in the site's origin.
        return new FileStreamResult(stream, asset.ContentType)
        {
            FileDownloadName = asset.IsImage ? null : asset.FileName, EnableRangeProcessing = true
        };
    }
}

public sealed class MediaFileModel(IMediaLibrary library, IMediaFiles files) : PageModel
{
    // Staff preview, including drafts. The /admin cookie path and Staff policy protect it.
    public IActionResult OnGet(Guid id) =>
        library.Get(id) is { } asset ? MediaModel.Serve(Response, files, asset) ?? NotFound() : NotFound();
}

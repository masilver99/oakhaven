using Microsoft.AspNetCore.Mvc;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore.Pages;

/// <summary>
/// Cached copies are disposable: clearing one frees disk space and nothing else. The original, its metadata and every
/// URL stay as they were, and the next request for that size renders the copy again. Any staff member may clear them,
/// since the page's Staff policy already lets them request every size.
/// </summary>
public sealed partial class MediaLibraryModel
{
    public IReadOnlyList<CachedCopy> Copies(MediaAsset asset) => renditions.Inspect(asset);
    public (int Count, long Bytes) CachedTotal(MediaAsset asset) => renditions.Total(asset.Id);

    public IActionResult OnPostClearCopy(Guid id, int width, int p = 1)
    {
        if (library.Get(id) is not { } asset) return NotFound();
        if (!asset.Renditions.Contains(width))
            return Show(p, $"{asset.FileName} has no {width} px copy.", id);
        long? freed;
        try { freed = renditions.Forget(id, width); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Show(p, "The copy could not be removed. Check the data folder permissions and retry.", id);
        }
        var notice = freed is { } bytes
            ? $"Cleared the {width} px copy ({Bytes(bytes)}). The original and other copies are unchanged."
            : $"The {width} px copy was not cached. Nothing to clear.";
        // The library's thumbnail asks for ?w=320 and the inspector preview for ?w=1280.
        if (freed is not null && (width == asset.NearestRendition(320, null) || width == asset.NearestRendition(1280, null)))
            notice += " This page shows that size, so viewing it makes the copy again.";
        return LocalRedirect(Link(id, p, notice: notice) + "#copies");
    }

    public IActionResult OnPostClearCopies(Guid id, int p = 1)
    {
        if (library.Get(id) is null) return NotFound();
        (int Count, long Bytes) freed;
        try { freed = renditions.Forget(id); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Show(p, "Some copies could not be removed. Check the data folder permissions and retry.", id);
        }
        var notice = freed.Count == 0
            ? "No copies were cached. Nothing to clear."
            : $"Cleared {freed.Count} cached {(freed.Count == 1 ? "copy" : "copies")} ({Bytes(freed.Bytes)}). The original is unchanged.";
        return LocalRedirect(Link(id, p, notice: notice) + "#copies");
    }
}

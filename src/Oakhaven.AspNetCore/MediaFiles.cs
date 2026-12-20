using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore;

/// <summary>Stores each asset as one file named by its ID in a private folder outside the web root.</summary>
public sealed class FolderMediaFiles(string folder) : IMediaFiles
{
    private string PathFor(Guid id) => Path.Combine(folder, id.ToString("N"));

    public async Task SaveAsync(Guid id, Stream content, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        // Write beside the target and rename, so a failed upload never leaves a partial file under the asset's name.
        var temporary = PathFor(id) + ".partial";
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await content.CopyToAsync(file, cancellationToken);
            File.Move(temporary, PathFor(id));
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public Stream? Open(Guid id) =>
        File.Exists(PathFor(id)) ? new FileStream(PathFor(id), FileMode.Open, FileAccess.Read, FileShare.Read) : null;

    public void Delete(Guid id) => File.Delete(PathFor(id));
}

public static class MediaHtml
{
    /// <summary>
    /// Renders an image for a media field value, or nothing when the asset is missing, unpublished, not an image or
    /// outside the visitor's audience. The /media endpoint enforces the same rules for direct requests.
    /// </summary>
    public static async Task<IHtmlContent> CmsImageAsync(this IHtmlHelper html, string? value, string? cssClass = null)
    {
        if (!Guid.TryParseExact(value, "D", out var id)) return HtmlString.Empty;
        var context = html.ViewContext.HttpContext;
        if (context.RequestServices.GetRequiredService<IMediaLibrary>().Get(id) is not { Published: true, IsImage: true } asset ||
            await context.DecideAsync(asset.Access) != AccessOutcome.Allowed) return HtmlString.Empty;
        var image = new TagBuilder("img") { TagRenderMode = TagRenderMode.SelfClosing };
        image.Attributes["src"] = asset.Url;
        image.Attributes["alt"] = asset.Alt;
        image.Attributes["loading"] = "lazy";
        if (cssClass != null) image.AddCssClass(cssClass);
        return image;
    }
}

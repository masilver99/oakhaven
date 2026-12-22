using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore;

/// <summary>
/// Named crops are drawn by the browser. A generated stylesheet gives each registered crop its shape, and positions
/// are composed from classes for whole percents, tenths and hundredths, because the site's Content-Security-Policy
/// refuses inline style attributes. The position is a share of the spare width or height, which can be several times
/// the box, so it is kept to a hundredth of a percent: a subject lands within a fraction of a pixel of its place.
/// </summary>
public static class MediaCrops
{
    public const string Path = "/media/crops.css";

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PageDefinitions, Sheet> Sheets = new();

    private sealed record Sheet(string Css, string Version);

    private static Sheet For(PageDefinitions definitions) => Sheets.GetValue(definitions, d =>
    {
        var css = new StringBuilder(".oak-crop{object-fit:cover;height:auto;object-position:" +
            "calc(var(--oak-fx,50%) + var(--oak-fxt,0%) + var(--oak-fxh,0%)) " +
            "calc(var(--oak-fy,50%) + var(--oak-fyt,0%) + var(--oak-fyh,0%))}\n");
        foreach (var crop in d.ImageCrops)
            css.Append(CultureInfo.InvariantCulture, $".{crop.CssClass}{{aspect-ratio:{crop.RatioWidth}/{crop.RatioHeight}}}\n");
        foreach (var axis in new[] { "x", "y" })
        {
            for (var i = 0; i <= 100; i++) css.Append(CultureInfo.InvariantCulture, $".oak-f{axis}-{i}{{--oak-f{axis}:{i}%}}");
            for (var i = 1; i <= 9; i++) css.Append(CultureInfo.InvariantCulture, $".oak-f{axis}t-{i}{{--oak-f{axis}t:.{i}%}}");
            for (var i = 1; i <= 9; i++) css.Append(CultureInfo.InvariantCulture, $".oak-f{axis}h-{i}{{--oak-f{axis}h:.0{i}%}}");
            css.Append('\n');
        }
        var text = css.ToString();
        return new(text, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12]);
    });

    /// <summary>The classes that show an image in a crop, centered on its focus point.</summary>
    public static string Classes(MediaAsset asset, ImageCrop crop)
    {
        if (!asset.Croppable || asset.Focus is not { } focus) return $"oak-crop {crop.CssClass}";
        var (x, y) = FocusCrop.Position(asset.Width!.Value, asset.Height!.Value, crop.Ratio, focus);
        return $"oak-crop {crop.CssClass} {Axis("x", x)} {Axis("y", y)}";
    }

    // 43.57% becomes oak-fy-43 oak-fyt-5 oak-fyh-7; zero tenths and hundredths need no class.
    private static string Axis(string axis, double percent)
    {
        var hundredths = (int)Math.Round(Math.Clamp(percent, 0, 100) * 100);
        var classes = $"oak-f{axis}-{hundredths / 100}";
        if (hundredths / 10 % 10 is var tenth and > 0) classes += $" oak-f{axis}t-{tenth}";
        if (hundredths % 10 is var hundredth and > 0) classes += $" oak-f{axis}h-{hundredth}";
        return classes;
    }

    /// <summary>Links the crop stylesheet. Place it in the head of templates that show named crops.</summary>
    public static IHtmlContent CmsCropStyles(this IHtmlHelper html)
    {
        var definitions = html.ViewContext.HttpContext.RequestServices.GetRequiredService<PageDefinitions>();
        return new HtmlString($"<link rel=\"stylesheet\" href=\"{Path}?v={For(definitions).Version}\">");
    }

    internal static void Map(IEndpointRouteBuilder routes) =>
        routes.MapGet(Path, (HttpContext context, PageDefinitions definitions) =>
        {
            var sheet = For(definitions);
            // The link carries the version, so a changed registry is fetched again after a deploy.
            context.Response.Headers.CacheControl = context.Request.Query["v"] == sheet.Version
                ? "public, max-age=31536000, immutable" : "no-cache";
            context.Response.Headers.ETag = $"\"{sheet.Version}\"";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.Text(sheet.Css, "text/css; charset=utf-8");
        });
}

using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Core;
using Oakhaven.Delivery;

namespace Oakhaven.AspNetCore;

/// <summary>Render the layout already resolved for the current public page or preview.</summary>
public static class OakhavenHtml
{
    public static async Task<IHtmlContent> CmsLayoutPositionAsync(this IHtmlHelper html, string position, SiteView page)
    {
        var output = new HtmlContentBuilder();
        foreach (var section in page.At(position))
            output.AppendHtml(await html.PartialAsync(section.View, section));
        return output;
    }

    public static Task<IHtmlContent> CmsWidgetsAsync(this IHtmlHelper html, SectionView section) =>
        Render(html, section.Widgets);

    /// <summary>The page body's blocks in order, each through its registered partial.</summary>
    public static Task<IHtmlContent> CmsBodyAsync(this IHtmlHelper html, SiteView page) => Render(html, page.Body);

    /// <summary>
    /// Renders a rich text field value. Output is rebuilt from the validated format, and links to pages resolve to their
    /// current published address. A link to a page that is not published keeps its text.
    /// </summary>
    public static IHtmlContent CmsRichText(this IHtmlHelper html, string? value)
    {
        if (string.IsNullOrEmpty(value)) return HtmlString.Empty;
        var pages = html.ViewContext.HttpContext.RequestServices.GetRequiredService<IPublishedPageStore>();
        return new HtmlString(RichText.ToHtml(value, id => pages.ById(id)?.Path));
    }

    private static async Task<IHtmlContent> Render(IHtmlHelper html, IEnumerable<WidgetView> widgets)
    {
        var output = new HtmlContentBuilder();
        foreach (var widget in widgets)
            output.AppendHtml(await html.PartialAsync(widget.View, widget.Model));
        return output;
    }
}

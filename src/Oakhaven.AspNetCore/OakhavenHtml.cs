using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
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

    public static async Task<IHtmlContent> CmsWidgetsAsync(this IHtmlHelper html, SectionView section)
    {
        var output = new HtmlContentBuilder();
        foreach (var widget in section.Widgets)
            output.AppendHtml(await html.PartialAsync(widget.View, widget.Model));
        return output;
    }
}

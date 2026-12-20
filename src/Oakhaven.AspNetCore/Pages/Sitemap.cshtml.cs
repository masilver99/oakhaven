using System.Text;
using System.Xml;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Core;
using Oakhaven.Delivery;

namespace Oakhaven.AspNetCore.Pages;

/// <summary>Lists public, published, canonical URLs only. Restricted branches, drafts, Trash and content items never appear.</summary>
public sealed class SitemapModel(IPublishedPageStore store, PageDefinitions definitions, IPublishedRecords records) : PageModel
{
    // The sitemap protocol allows at most 50,000 URLs in one file.
    public const int Limit = 50_000;
    private const int Batch = 500;

    public IReadOnlyList<string> Paths()
    {
        var pages = store.Routed().ToDictionary(page => page.Id);
        var access = PublishedAudience.Resolver(pages);
        var paths = new List<string>();
        foreach (var page in pages.Values.OrderBy(p => p.Path, StringComparer.Ordinal))
        {
            if (paths.Count >= Limit) break;
            if (!access(page.Id).IsPublic) continue;
            paths.Add(page.Path);
            if (page.Path == "/" || !definitions.Contains(page.Page.Type) ||
                definitions.Get(page.Page.Type).Collection is not string key) continue;
            for (var offset = 0; paths.Count < Limit; offset += Batch)
            {
                var rows = records.List(key, offset, Batch);
                paths.AddRange(rows.Take(Limit - paths.Count).Select(row => page.Path + "/" + row.Slug));
                if (rows.Count < Batch) break;
            }
        }
        return paths;
    }

    public IActionResult OnGet()
    {
        var origin = $"{Request.Scheme}://{Request.Host}";
        var text = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
        using (var xml = XmlWriter.Create(text, new XmlWriterSettings { Indent = true, OmitXmlDeclaration = true }))
        {
            xml.WriteStartElement("urlset", "http://www.sitemaps.org/schemas/sitemap/0.9");
            foreach (var path in Paths())
            {
                xml.WriteStartElement("url");
                xml.WriteElementString("loc", origin + path);
                xml.WriteEndElement();
            }
            xml.WriteEndElement();
        }
        return Content(text.ToString(), "application/xml; charset=utf-8");
    }
}

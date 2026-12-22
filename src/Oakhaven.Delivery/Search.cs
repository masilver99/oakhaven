using Oakhaven.Core;

namespace Oakhaven.Delivery;

public sealed record SearchResult(string Title, string Path, string Excerpt);

/// <summary>Computes page audiences over a set of published routed pages, the same way page delivery does.</summary>
public static class PublishedAudience
{
    public static Func<int, AccessRequirement> Resolver(IReadOnlyDictionary<int, PublishedDescendant> pages)
    {
        var known = new Dictionary<int, AccessRequirement>();
        AccessRequirement Resolve(int id)
        {
            if (known.TryGetValue(id, out var access)) return access;
            var page = pages[id].Page;
            // Mirrors PageViewBuilder: the chain stops at the first ancestor without a published routed revision.
            var inherited = page.ParentId is int parent && pages.ContainsKey(parent) ? Resolve(parent) : AccessRequirement.Public;
            return known[id] = inherited.And(page.Content.Access);
        }
        return Resolve;
    }
}
public sealed record SearchResults(string Query, IReadOnlyList<SearchResult> Items, bool More)
{
    public static SearchResults Empty(string query) => new(query, [], false);
}

/// <summary>
/// Searches published website pages and published collection records. Results include only what the supplied
/// member groups can open, so restricted titles and excerpts never reach other visitors.
/// </summary>
public interface ISiteSearch
{
    const int MaxQueryLength = 100;
    SearchResults Search(string query, IReadOnlySet<string>? memberGroups, int limit = 20);
}

// Scans published revisions on each request. That keeps results consistent with publication and revocation without an
// index to invalidate, and suits club-sized sites. Large sites should replace ISiteSearch with an indexed implementation.
public sealed class SiteSearch(IPublishedPageStore store, PageDefinitions definitions, IPublishedRecords records) : ISiteSearch
{
    private const int ExcerptLength = 180;

    public static IReadOnlyList<string> Terms(string? query)
    {
        if (query is null) return [];
        var text = query.Trim();
        if (text.Length is < 2 or > ISiteSearch.MaxQueryLength) return [];
        return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray();
    }

    public SearchResults Search(string query, IReadOnlySet<string>? memberGroups, int limit = 20)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        var terms = Terms(query);
        if (terms.Count == 0) return SearchResults.Empty(query);

        var pages = store.Routed().ToDictionary(page => page.Id);
        var AccessOf = PublishedAudience.Resolver(pages);

        var hits = new List<(bool Title, SearchResult Result)>();
        foreach (var (id, entry) in pages.OrderBy(p => p.Value.Path, StringComparer.Ordinal))
        {
            if (!AccessOf(id).Allows(memberGroups)) continue;
            var content = entry.Page.Content;
            var schema = definitions.Types.FirstOrDefault(t => t.Key == entry.Page.Type);
            var texts = Texts(schema?.Fields.Where(f => f.Key != "title") ?? [], content.Fields).ToList();
            foreach (var block in content.Body)
                if (definitions.Layout.Widgets.FirstOrDefault(w => w.Key == block.Type) is { } widget)
                    texts.AddRange(Texts(widget.Fields, block.Values));
            if (Match(content.Title, texts, terms) is { } excerpt)
                hits.Add((ContainsAll(content.Title, terms), new(content.Title, entry.Path, excerpt)));

            // Record detail routes need a directory below the root, matching PublishedPages.Get.
            if (schema?.Collection is not string key || entry.Path == "/") continue;
            var collection = definitions.Collection(key);
            foreach (var record in records.Search(key, terms, limit + 1))
            {
                var recordTexts = Texts(collection.Fields, record.Fields).ToList();
                hits.Add((true, new(record.Name, entry.Path + "/" + record.Slug,
                    Match(record.Name, recordTexts, terms) ?? Excerpt(recordTexts.FirstOrDefault(t => t.Length > 0) ?? "", null))));
            }
        }

        var ordered = hits.OrderByDescending(h => h.Title).Select(h => h.Result).Take(limit + 1).ToList();
        return new(query.Trim(), ordered.Take(limit).ToList(), ordered.Count > limit);
    }

    // Words a visitor reads on the page. Structured values such as links and references are left out.
    private static IEnumerable<string> Texts(IEnumerable<Field> fields, IReadOnlyDictionary<string, string> values) =>
        fields.Where(f => f.Input is "text" or "textarea" or "richtext").Select(f =>
        {
            var value = values.GetValueOrDefault(f.Key, "");
            return f.Input == "richtext" ? RichText.PlainText(value) : value;
        });

    private static bool ContainsAll(string text, IReadOnlyList<string> terms) =>
        terms.All(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));

    private static string? Match(string title, IReadOnlyList<string> texts, IReadOnlyList<string> terms)
    {
        if (!terms.All(term => title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                               texts.Any(text => text.Contains(term, StringComparison.OrdinalIgnoreCase))))
            return null;
        var best = texts.Where(text => text.Length > 0)
            .OrderByDescending(text => terms.Count(term => text.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault() ?? "";
        return Excerpt(best, terms.FirstOrDefault(term => best.Contains(term, StringComparison.OrdinalIgnoreCase)));
    }

    private static string Excerpt(string text, string? term)
    {
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length <= ExcerptLength) return text;
        var at = term is null ? 0 : Math.Max(0, text.IndexOf(term, StringComparison.OrdinalIgnoreCase) - 60);
        var start = at == 0 ? 0 : text.LastIndexOf(' ', at) + 1;
        var end = Math.Min(text.Length, start + ExcerptLength);
        if (end < text.Length && text.LastIndexOf(' ', end) is var space && space > start) end = space;
        return (start > 0 ? "…" : "") + text[start..end] + (end < text.Length ? "…" : "");
    }
}

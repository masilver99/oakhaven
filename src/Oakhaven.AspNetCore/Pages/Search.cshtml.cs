using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Delivery;

namespace Oakhaven.AspNetCore.Pages;

/// <summary>Model for the host's _Search partial: results plus navigation already filtered for the visitor.</summary>
public sealed record SearchView(SearchResults Results, IReadOnlyList<PageLink> Links, bool Invalid);

public sealed class SearchModel(ISiteSearch search, IPublishedPageStore pages) : PageModel
{
    public SearchView View { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync([FromQuery] string? q)
    {
        // Results depend on the visitor's groups, so no shared cache may keep them.
        Response.Headers.CacheControl = "no-store";
        var member = await HttpContext.GetMemberAsync();
        var query = q?.Trim() ?? "";
        var invalid = query.Length > 0 && SiteSearch.Terms(query).Count == 0;
        var results = invalid || query.Length == 0
            ? SearchResults.Empty(query.Length > ISiteSearch.MaxQueryLength ? query[..ISiteSearch.MaxQueryLength] : query)
            : search.Search(query, member?.Groups);
        var links = pages.Navigation().Where(link => link.Access.Allows(member?.Groups)).ToList();
        View = new(results, links, invalid);
        return Page();
    }
}

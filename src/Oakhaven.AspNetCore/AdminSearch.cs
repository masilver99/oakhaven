using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Oakhaven.Authoring;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore;

public sealed record AdminSearchHit(string Title, string Url, string? Detail, int Score);
public sealed record AdminSearchGroup(string Kind, IReadOnlyList<AdminSearchHit> Hits, int Total);

/// <summary>One kind of admin search result. A source returns only what the user may open.</summary>
public interface IAdminSearchSource
{
    string Kind { get; }
    /// <summary>Returns every match with its score from <see cref="AdminSearchQuery.Score"/>.</summary>
    Task<IReadOnlyList<AdminSearchHit>> SearchAsync(ClaimsPrincipal user, AdminSearchQuery query, CancellationToken cancellationToken);
}

/// <summary>A normalized query. Every term must match somewhere in the item.</summary>
public sealed class AdminSearchQuery
{
    public const int MaxLength = 100;

    private AdminSearchQuery(string text)
    {
        Terms = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        Text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public string Text { get; }
    public IReadOnlyList<string> Terms { get; }

    /// <summary>Null when the query is too long.</summary>
    public static AdminSearchQuery? Parse(string? text) =>
        text?.Trim() is { Length: > MaxLength } ? null : new(text ?? "");

    /// <summary>
    /// Zero for no match. Otherwise exact titles rank first, then title prefixes, word starts in the title, other
    /// title matches, and finally matches that need the supporting text such as a path or type.
    /// </summary>
    public int Score(string title, params ReadOnlySpan<string?> supporting)
    {
        if (Terms.Count == 0) return 0;
        var inTitle = true;
        var atWords = true;
        foreach (var term in Terms)
        {
            if (title.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                atWords &= StartsWord(title, term);
                continue;
            }
            inTitle = false;
            var found = false;
            foreach (var text in supporting)
                found |= text?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
            if (!found) return 0;
        }
        if (!inTitle) return 20;
        if (title.Equals(Text, StringComparison.OrdinalIgnoreCase)) return 100;
        if (title.StartsWith(Text, StringComparison.OrdinalIgnoreCase)) return 80;
        return atWords ? 60 : 40;
    }

    private static bool StartsWord(string text, string term)
    {
        for (var at = text.IndexOf(term, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = at + 1 < text.Length ? text.IndexOf(term, at + 1, StringComparison.OrdinalIgnoreCase) : -1)
            if (at == 0 || !char.IsLetterOrDigit(text[at - 1])) return true;
        return false;
    }
}

public sealed class AdminSearch(IEnumerable<IAdminSearchSource> sources, AdminNavigation navigation)
{
    // Below /api/ so an expired session answers 401 rather than redirecting the script to a sign-in page.
    public const string Path = "/admin/api/search";
    public const int GroupLimit = 5;

    /// <summary>Matching groups, best first. An empty query lists the screens the user can open.</summary>
    public async Task<IReadOnlyList<AdminSearchGroup>> SearchAsync(ClaimsPrincipal user, AdminSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        if (query.Terms.Count == 0)
        {
            var links = (await navigation.LinksAsync(user)).Where(l => l.Header)
                .Select(l => new AdminSearchHit(l.Label, l.Path, null, 0)).ToArray();
            return [new(NavigationSearch.Name, links, links.Length)];
        }
        var groups = new List<AdminSearchGroup>();
        // One after another: sources share the request's database context.
        foreach (var source in sources)
        {
            var hits = await source.SearchAsync(user, query, cancellationToken);
            if (hits.Count > 0)
                groups.Add(new(source.Kind, hits.OrderByDescending(h => h.Score)
                    .ThenBy(h => h.Title, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Url, StringComparer.Ordinal)
                    .Take(GroupLimit).ToArray(), hits.Count));
        }
        // The sort is stable, so equal groups keep registration order.
        return groups.OrderByDescending(g => g.Hits[0].Score).ToArray();
    }

    internal static void Map(IEndpointRouteBuilder routes) =>
        routes.MapGet(Path, async Task<IResult> (HttpContext context, AdminSearch search, string? q) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return AdminSearchQuery.Parse(q) is { } query
                ? Results.Json(await search.SearchAsync(context.User, query, context.RequestAborted))
                : Results.BadRequest();
        }).RequireAuthorization(StaffPermissions.Scheme);
}

internal sealed class NavigationSearch(AdminNavigation navigation) : IAdminSearchSource
{
    public const string Name = "Go to";
    public string Kind => Name;

    public async Task<IReadOnlyList<AdminSearchHit>> SearchAsync(ClaimsPrincipal user, AdminSearchQuery query, CancellationToken cancellationToken) =>
        (await navigation.LinksAsync(user))
            .Select(l => new AdminSearchHit(l.Label, l.Path, null, query.Score(l.Label, l.Keywords)))
            .Where(h => h.Score > 0).ToArray();
}

internal sealed class ContentSearch(IPageAuthoring authoring, PageDefinitions definitions) : IAdminSearchSource
{
    public string Kind => "Pages and content";

    public Task<IReadOnlyList<AdminSearchHit>> SearchAsync(ClaimsPrincipal user, AdminSearchQuery query, CancellationToken cancellationToken)
    {
        var hits = new List<AdminSearchHit>();
        foreach (var (page, title) in user.AccessibleTree(authoring.Tree()))
        {
            var type = definitions.Get(page.Type).Label;
            if (query.Score(title, page.Path, type) is var score and > 0)
            {
                var state = page.Published == null ? " · Draft only" : page.Published != page.Draft ? " · Draft changes" : "";
                hits.Add(new(title, $"/admin/{page.Id}", $"{(page.Path == null ? "" : page.Path + " · ")}{type}{state}", score));
            }
        }
        return Task.FromResult<IReadOnlyList<AdminSearchHit>>(hits);
    }
}

/// <summary>Finds settings by name. Values are never searched or returned because some may be sensitive.</summary>
internal sealed class SettingsSearch(SettingsAccess access) : IAdminSearchSource
{
    public string Kind => "Settings";

    public async Task<IReadOnlyList<AdminSearchHit>> SearchAsync(ClaimsPrincipal user, AdminSearchQuery query, CancellationToken cancellationToken)
    {
        // The settings page requires this permission as well as each group's own policy.
        if (!user.HasClaim(StaffPermissions.Claim, StaffPermissions.Settings)) return [];
        var hits = new List<AdminSearchHit>();
        foreach (var group in await access.AllowedAsync(user))
        {
            var url = $"/admin/settings/{Uri.EscapeDataString(group.Key)}";
            hits.Add(new(group.Label, url, "Settings group", query.Score(group.Label)));
            foreach (var field in group.Fields)
                hits.Add(new(field.Label, $"{url}#setting-{Uri.EscapeDataString(field.Key)}",
                    field.Group.Length == 0 ? group.Label : $"{group.Label} · {field.Group}",
                    query.Score(field.Label, group.Label, field.Group, field.Hint)));
        }
        return hits.Where(h => h.Score > 0).ToArray();
    }
}

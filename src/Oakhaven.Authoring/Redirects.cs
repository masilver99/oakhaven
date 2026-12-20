using System.Text.RegularExpressions;
using Oakhaven.Core;

namespace Oakhaven.Authoring;

/// <summary>
/// Editorial redirect management. Moves add redirects automatically; this adds addresses from an older site or a
/// printed flyer and removes ones nobody needs. A redirect also covers addresses beneath it, like a moved branch.
/// </summary>
public sealed partial class RedirectAuthoring(IRedirectStore store, IAuthoringStore pages, PageDefinitions definitions)
{
    [GeneratedRegex(@"\A(/[a-z0-9]+(-[a-z0-9]+)*)+\z")]
    private static partial Regex Address();

    public IReadOnlyList<RedirectEntry> List() => store.List();

    public PageChange Add(string? path, int nodeId)
    {
        var normalized = (path ?? "").Trim().ToLowerInvariant();
        if (normalized.Length > 1 && normalized.EndsWith('/')) normalized = normalized.TrimEnd('/');
        if (normalized.Length > 255 || !Address().IsMatch(normalized))
            return new(ChangeStatus.Invalid, Error: "Enter an address such as /old-news, with lowercase letters, digits and hyphens.");
        if (definitions.IsReserved(normalized))
            return new(ChangeStatus.Invalid, Error: $"{normalized} is reserved by the website or an installed app.");
        if (pages.Find(nodeId) is not { Path: not null, Published: not null })
            return new(ChangeStatus.Invalid, Error: "Choose a published page as the destination.");
        return store.TryAdd(normalized, nodeId) switch
        {
            RedirectOutcome.Added => new(ChangeStatus.Success, nodeId),
            RedirectOutcome.PathTaken => new(ChangeStatus.Invalid, Error: $"{normalized} is already a page or a redirect."),
            _ => new(ChangeStatus.Invalid, Error: "Choose a published page as the destination.")
        };
    }

    public bool Remove(string path) => store.Remove(path);
}

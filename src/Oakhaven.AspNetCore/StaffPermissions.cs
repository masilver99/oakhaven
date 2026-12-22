using System.Security.Claims;
using Oakhaven.Core;
using Oakhaven.Authoring;

namespace Oakhaven.AspNetCore;

public static class StaffPermissions
{
    public const string Scheme = "Staff";
    public const string Manage = "staff.manage";
    public const string Publish = "content.publish";
    public const string Settings = "settings.manage";
    // Website member accounts, group grants and page audiences. Distinct from page-editing rights.
    public const string Members = "members.manage";
    // Irreversible deletion from Trash.
    public const string Purge = "content.purge";
    public const string Claim = "oakhaven.permission";

    public static IEnumerable<string> For(StaffRole role) => role switch
    {
        StaffRole.Administrator => [Manage, Settings, Publish, Members, Purge],
        StaffRole.Publisher => [Publish],
        _ => []
    };

    private const string Site = "oakhaven.site";
    private const string Branch = "oakhaven.branch";
    private const string Collection = "oakhaven.collection";

    public static void AddScope(this ClaimsIdentity identity, StaffScope? scope)
    {
        if (scope == null)
        {
            identity.AddClaim(new Claim(Site, "all"));
            return;
        }
        foreach (var id in scope.Branches) identity.AddClaim(new Claim(Branch, id.ToString()));
        foreach (var key in scope.Collections) identity.AddClaim(new Claim(Collection, key));
    }

    internal static bool HasWholeSite(this ClaimsPrincipal user) => user.HasClaim(Site, "all");

    public static bool CanManageCollection(this ClaimsPrincipal user, string key) =>
        user.HasClaim(Site, "all") || user.HasClaim(Collection, key);

    public static IReadOnlyList<TreeEntry> AccessibleTree(this ClaimsPrincipal user, IReadOnlyList<TreeEntry> tree)
    {
        if (user.HasClaim(Site, "all")) return tree;
        var children = tree.ToLookup(t => t.Page.ParentId);
        var pending = new Stack<int>(tree.Where(t => user.HasClaim(Branch, t.Page.Id.ToString())).Select(t => t.Page.Id));
        var allowed = new HashSet<int>();
        while (pending.TryPop(out var id))
        {
            if (!allowed.Add(id)) continue;
            foreach (var child in children[id]) pending.Push(child.Page.Id);
        }
        return tree.Where(t => allowed.Contains(t.Page.Id)).ToArray();
    }

    /// <summary>Trashed branches the user could edit before the move: assigned directly or beneath an accessible parent.</summary>
    public static IReadOnlyList<TrashEntry> AccessibleTrash(this ClaimsPrincipal user, IReadOnlyList<TreeEntry> live,
        IReadOnlyList<TrashEntry> trash)
    {
        if (user.HasClaim(Site, "all")) return trash;
        var parents = user.AccessibleTree(live).Select(t => t.Page.Id).ToHashSet();
        return trash.Where(t => user.HasClaim(Branch, t.Page.Id.ToString()) ||
            t.Page.ParentId is int parent && parents.Contains(parent)).ToArray();
    }

    public static bool CanPublish(this ClaimsPrincipal user) => user.HasClaim(Claim, Publish);
    public static bool CanDeleteForever(this ClaimsPrincipal user) => user.HasClaim(Claim, Purge);
    /// <summary>Redirects answer for any address, so only site-wide publishers manage them.</summary>
    public static bool CanManageRedirects(this ClaimsPrincipal user) => user.CanPublish() && user.HasClaim(Site, "all");
    public static bool CanManageMembers(this ClaimsPrincipal user) => user.HasClaim(Claim, Members);
}

using System.Security.Claims;
using Oakhaven.Authoring;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore;

/// <summary>A backoffice screen or shortcut. Those with Header false appear only in admin search.</summary>
public sealed record AdminLink(string Label, string Path, bool Header = true, string Keywords = "");

/// <summary>The backoffice destinations one staff account may open. The header and admin search share this list.</summary>
public sealed class AdminNavigation(PageDefinitions definitions, SettingsAccess settings, AdminTools tools, IPageAuthoring content)
{
    public async Task<IReadOnlyList<AdminLink>> LinksAsync(ClaimsPrincipal user)
    {
        var collections = definitions.Collections.Where(c => user.CanManageCollection(c.Key)).ToArray();
        // Only a collection-only account lacks the content tree, so other accounts skip reading it.
        var hasContent = user.HasWholeSite() || collections.Length == 0 || user.AccessibleTree(content.Tree()).Count > 0;
        var links = new List<AdminLink>();
        if (hasContent) links.Add(new("Content", "/admin", Keywords: "pages tree editor"));
        if (collections.Length > 0) links.Add(new("Database", "/admin/database", Keywords: "collections records"));
        if (user.HasClaim(StaffPermissions.Claim, StaffPermissions.Settings) && (await settings.AllowedAsync(user)).Count > 0)
            links.Add(new("Settings", "/admin/settings", Keywords: "configuration options"));
        if (user.CanManageMembers()) links.Add(new("Members", "/admin/members", Keywords: "website accounts groups"));
        var managesStaff = user.HasClaim(StaffPermissions.Claim, StaffPermissions.Manage);
        if (managesStaff) links.Add(new("Staff", "/admin/staff", Keywords: "accounts roles invite permissions"));
        foreach (var tool in await tools.AllowedAsync(user)) links.Add(new(tool.Label, tool.Path));
        links.Add(new("Media", "/admin/media", Keywords: "images photos files library"));
        if (user.CanManageRedirects()) links.Add(new("Redirects", "/admin/redirects", Keywords: "old addresses urls"));
        links.Add(new("Trash", "/admin/trash", Keywords: "deleted restore bin"));

        if (managesStaff) links.Add(new("Audit history", "/admin/audit", false, "staff activity log"));
        links.Add(new("Media Trash", "/admin/media?Trash=true", false, "deleted files restore bin"));
        if (hasContent) links.Add(new("Add content", "/admin#add", false, "new create page"));
        links.Add(new("Upload files", "/admin/media#upload", false, "add new media images photos"));
        foreach (var collection in collections)
        {
            links.Add(new(collection.Label, $"/admin/database/{collection.Key}", false, "collection database records"));
            links.Add(new($"Add record to {collection.Label}", $"/admin/database/{collection.Key}?create=true", false, "new create"));
        }
        return links;
    }
}

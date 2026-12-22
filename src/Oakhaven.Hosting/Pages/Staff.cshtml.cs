using System.Net.Mail;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Core;
using Oakhaven.Authoring;

namespace Oakhaven.Hosting.Pages;

public sealed record ScopeOptions(IReadOnlyList<TreeEntry> Tree, IReadOnlyList<CollectionDefinition> Collections,
    StaffScope? Selected = null);

public sealed class StaffModel(IStaffDirectory directory, StaffInvitations invitations,
    IPageAuthoring authoring, PageDefinitions definitions) : PageModel
{
    private AccountId<StaffAccount> Actor => new(Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!));
    public IReadOnlyList<StaffEntry> Accounts => directory.Accounts();
    public IReadOnlyList<StaffInvite> Pending => directory.Invitations();
    public string? Error { get; private set; }

    private ScopeOptions? options;
    public ScopeOptions Options => options ??= new(authoring.Tree(), definitions.Collections);

    private bool TryScope(StaffRole role, out StaffScope? scope)
    {
        scope = null;
        if (Request.Form["access"] == "site") return true;
        if (Request.Form["access"] != "selected" || role == StaffRole.Administrator) return false;
        var branches = new HashSet<int>();
        foreach (var value in Request.Form["branch"])
        {
            if (!int.TryParse(value, out var id) || !Options.Tree.Any(t => t.Page.Id == id)) return false;
            branches.Add(id);
        }
        var collections = new HashSet<string>();
        foreach (var key in Request.Form["collection"])
        {
            if (key == null || !Options.Collections.Any(c => c.Key == key)) return false;
            collections.Add(key);
        }
        scope = new(branches.Order().ToArray(), collections.Order(StringComparer.Ordinal).ToArray());
        return scope.IsValid;
    }

    private IActionResult InvalidScope()
    {
        Response.StatusCode = StatusCodes.Status400BadRequest;
        Error = "Choose at least one existing branch or collection. Administrators require the whole site.";
        return Page();
    }

    public async Task<IActionResult> OnPostInviteAsync(string email, StaffRole role)
    {
        if (!ModelState.IsValid || !Enum.IsDefined(role) || string.IsNullOrWhiteSpace(email) || email.Length > 254 || email.Any(char.IsControl) ||
            !MailAddress.TryCreate(email, out var address) || address.Address != email)
            return BadRequest();
        if (!TryScope(role, out var scope)) return InvalidScope();
        Error = await invitations.SendAsync(Actor, email, role, scope, HttpContext.RequestAborted);
        return Error == null ? RedirectToPage() : Page();
    }

    public IActionResult OnPostRevoke(Guid id) =>
        directory.Revoke(Actor, id) ? RedirectToPage() : NotFound();

    public IActionResult OnPostChange(Guid id, StaffRole role, bool? active)
    {
        if (!ModelState.IsValid || !Enum.IsDefined(role) || active == null) return BadRequest();
        if (!TryScope(role, out var scope)) return InvalidScope();
        if (directory.Change(Actor, new(id), role, active.Value, scope)) return RedirectToPage();
        Error = "No changes saved. Keep at least one active administrator.";
        return Page();
    }
}

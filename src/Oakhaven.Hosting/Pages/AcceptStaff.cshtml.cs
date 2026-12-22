using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Oakhaven.Core;

namespace Oakhaven.Hosting.Pages;

[EnableRateLimiting(SiteAccess.Invitations)]
public sealed class AcceptStaffModel(StaffInvitations invitations, IStaffDirectory directory,
    Credentials<StaffAccount> credentials) : PageModel
{
    public string? Code { get; private set; }
    public StaffInvite? Invite { get; private set; }
    public string? Error { get; private set; }

    public void OnGet(string? code)
    {
        Invite = invitations.Resolve(code);
        if (Invite != null) Code = code;
    }

    public IActionResult OnPost([FromForm] string? code, [FromForm] string? password, [FromForm] string? confirm)
    {
        if (invitations.Resolve(code) is not { } invite) return Page();
        if (password is not { Length: >= 15 and <= 256 } || string.IsNullOrWhiteSpace(password) || password != confirm)
        {
            Error = "Enter matching passwords of 15 to 256 characters.";
            Code = code;
            Invite = invite;
            return Page();
        }
        if (!directory.Accept(invite.Id, credentials.Hash(password))) return Page();
        return RedirectToPage("/StaffLogin");
    }
}

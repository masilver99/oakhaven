using System.Net.Mail;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Oakhaven.Hosting.Pages;

[EnableRateLimiting(SiteAccess.Enrollment)]
public sealed class MemberRegistrationModel(MemberVerification verification) : PageModel
{
    public bool Sent { get; private set; }
    public bool Invalid { get; private set; }

    public async Task<IActionResult> OnPostAsync(string? email)
    {
        email = email?.Trim();
        if (email is not { Length: > 0 and <= 254 } || email.Any(char.IsControl) ||
            !MailAddress.TryCreate(email, out var address) || address.Address != email)
        {
            Invalid = true;
            return Page();
        }
        await verification.RequestAsync(email, HttpContext.RequestAborted);
        Sent = true;
        return Page();
    }
}

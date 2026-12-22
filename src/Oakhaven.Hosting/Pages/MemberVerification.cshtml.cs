using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Oakhaven.Core;

namespace Oakhaven.Hosting.Pages;

[EnableRateLimiting(SiteAccess.Enrollment)]
public sealed class MemberVerificationModel(MemberVerification verification, IMemberEnrollment enrollment,
    Credentials<MemberAccount> credentials) : PageModel
{
    public string? Code { get; private set; }
    public string? Error { get; private set; }

    public void OnGet(string? code)
    {
        if (verification.Resolve(code) != null) Code = code;
    }

    public IActionResult OnPost([FromForm] string? code, [FromForm] string? password, [FromForm] string? confirm)
    {
        if (verification.Resolve(code) is not { } pending) return Page();
        if (password is not { Length: >= 15 and <= 256 } || string.IsNullOrWhiteSpace(password))
            Error = "Use a password of 15 to 256 characters.";
        else if (password != confirm)
            Error = "Passwords must match.";
        if (Error != null)
        {
            Code = code;
            return Page();
        }
        if (!enrollment.Activate(pending, credentials.Hash(password!))) return Page();
        return RedirectToPage("/MemberLogin", new { verified = true });
    }
}

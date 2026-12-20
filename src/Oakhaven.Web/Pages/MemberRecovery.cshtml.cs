using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Oakhaven.Core;

namespace Oakhaven.Web.Pages;

[EnableRateLimiting(SiteAccess.MemberRecovery)]
public sealed class MemberRecoveryModel(IAccountDirectory<MemberAccount> accounts, IMemberEnrollment enrollment,
    IDataProtectionProvider protection, IAccountMail mail, IConfiguration configuration,
    Credentials<MemberAccount> credentials, ILogger<MemberRecoveryModel> logger) : PageModel
{
    internal sealed record Reset(Guid Id, Guid Stamp);

    public static TimeSpan Lifetime => TimeSpan.FromMinutes(30);

    // Distinct from staff recovery and member verification, so no other link can be replayed here.
    private ITimeLimitedDataProtector Protector =>
        protection.CreateProtector("Oakhaven.Member.PasswordReset.v1").ToTimeLimitedDataProtector();

    public string? Code { get; private set; }
    public string? Message { get; private set; }

    private Reset? Resolve(string? code)
    {
        if (code is not { Length: > 0 and <= 4096 }) return null;
        try
        {
            var reset = JsonSerializer.Deserialize<Reset>(Protector.Unprotect(code));
            return reset != null && accounts.IsActive(new(reset.Id), reset.Stamp) ? reset : null;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException)
        {
            return null;
        }
    }

    public void OnGet(string? code)
    {
        if (code == null) return;
        if (Resolve(code) != null) Code = code;
        else Message = "This reset link is unavailable. Request another link.";
    }

    public async Task<IActionResult> OnPostAsync([FromForm] string? email)
    {
        Message = "If the address belongs to an active member, check your email for a reset link.";
        if (email is not { Length: > 0 and <= 254 } || accounts.Find(email) is not { Active: true } account)
            return Page();

        var token = Protector.Protect(JsonSerializer.Serialize(new Reset(account.Id.Value, account.Stamp)), Lifetime);
        // Use the configured loopback origin, never the request's Host header.
        var port = configuration.GetValue("Oakhaven:Port", 5188);
        var link = $"http://127.0.0.1:{port}/members/recovery?code={token}";
        try
        {
            await mail.SendAsync(account.Email, "Reset your member password",
                $"Reset your member password within 30 minutes.\n\n{link}\n\nIgnore this if you did not request it.",
                HttpContext.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError("Member reset delivery failed ({ErrorType})", ex.GetType().Name);
        }
        return Page();
    }

    public IActionResult OnPostReset([FromForm] string? code, [FromForm] string? password, [FromForm] string? confirm)
    {
        if (Resolve(code) is not { } reset) return BadRequest();
        if (password is not { Length: >= 15 and <= 256 } || string.IsNullOrWhiteSpace(password) || password != confirm)
        {
            Code = code;
            Message = "Enter matching passwords of 15 to 256 characters.";
            return Page();
        }
        if (!enrollment.ResetPassword(new(reset.Id), reset.Stamp, credentials.Hash(password))) return BadRequest();
        return LocalRedirect("/members/login?reset=True");
    }
}

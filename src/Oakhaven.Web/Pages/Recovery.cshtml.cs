using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Oakhaven.Core;

namespace Oakhaven.Web.Pages;

[EnableRateLimiting("Recovery")]
public sealed class RecoveryModel(IAccountDirectory<StaffAccount> accounts, StaffTokens tokens, IStaffSecurity security,
    IAccountMail mail, IConfiguration configuration, Credentials<StaffAccount> credentials, ILogger<RecoveryModel> logger) : PageModel
{
    public string? Code { get; private set; }
    public string? Message { get; private set; }

    private StaffTokens.Reset? Resolve(string? code) =>
        tokens.Open<StaffTokens.Reset>(code) is { } reset && accounts.IsActive(new(reset.Id), reset.Stamp) ? reset : null;

    public void OnGet(string? code)
    {
        if (code == null) return;
        if (Resolve(code) != null) Code = code;
        else Message = "This reset link is unavailable. Request another link.";
    }

    public async Task<IActionResult> OnPostAsync([FromForm] string? email)
    {
        Message = "If the address belongs to active staff, check your email for a reset link.";
        if (email is not { Length: > 0 and <= 254 } || accounts.Find(email) is not { Active: true } account)
            return Page();

        var token = tokens.Seal(new StaffTokens.Reset(account.Id.Value, account.Stamp), TimeSpan.FromMinutes(30));
        var port = configuration.GetValue("Oakhaven:Port", 5188);
        var link = $"http://127.0.0.1:{port}/admin/recovery?code={token}";
        security.Record(null, "Password reset requested", account.Id.Value.ToString());
        try
        {
            await mail.SendAsync(account.Email, "Reset your Oakhaven staff password",
                $"Reset your staff password within 30 minutes.\n\n{link}\n\nIgnore this if you did not request it.",
                HttpContext.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError("Staff reset delivery failed ({ErrorType})", ex.GetType().Name);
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
        if (!security.ResetPassword(reset.Id, reset.Stamp, credentials.Hash(password))) return BadRequest();
        return RedirectToPage("/StaffLogin");
    }
}

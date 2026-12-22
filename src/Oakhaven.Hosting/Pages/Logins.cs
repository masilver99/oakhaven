using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Oakhaven.AspNetCore;
using Oakhaven.Core;

namespace Oakhaven.Hosting.Pages;

public sealed record SignInView(string DirectoryName, bool Failed, bool OptionalMfa = false);

[EnableRateLimiting(SiteAccess.Member)]
public sealed class MemberLoginModel(IAccountDirectory<MemberAccount> accounts, Credentials<MemberAccount> credentials)
    : LoginModel<MemberAccount>(accounts, credentials, SiteAccess.Member, "/members");

public abstract class LoginModel<T>(IAccountDirectory<T> accounts, Credentials<T> credentials, string scheme, string home)
    : PageModel where T : class, new()
{
    public bool Failed { get; private set; }
    public string DirectoryName => scheme;

    public async Task<IActionResult> OnPostAsync(string? email, string? password, string? returnUrl)
    {
        var account = email is { Length: > 0 and <= 254 } ? accounts.Find(email) : null;
        if (password is not { Length: > 0 and <= 256 } || !credentials.Matches(account, password))
        {
            Failed = true;
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Page();
        }
        var identity = new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, account!.Id.Value.ToString()),
            new Claim(ClaimTypes.Name, account.Email),
            new Claim("directory", scheme),
            new Claim("stamp", account.Stamp.ToString())
        ], scheme);
        await HttpContext.SignInAsync(scheme, new ClaimsPrincipal(identity));
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : home);
    }
}

public sealed class MemberHubModel(PageDefinitions definitions, MemberApps apps, IOptions<AdminOptions> site) : PageModel
{
    public string SiteName => site.Value.SiteName;
    public IReadOnlyList<string> Groups { get; private set; } = [];
    public IReadOnlyList<MemberApp> Apps { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Groups = User.FindAll(MemberAccess.GroupClaim)
            .Select(c => definitions.MemberGroups.FirstOrDefault(g => g.Key == c.Value)?.Label ?? c.Value).ToList();
        Apps = await apps.AllowedAsync(User);
    }

    public async Task<IActionResult> OnPostLogoutAsync()
    {
        await HttpContext.SignOutAsync(SiteAccess.Member);
        return LocalRedirect("/");
    }
}

public sealed class StaffLogoutModel(IStaffSecurity security) : PageModel
{
    public IActionResult OnGet() => StatusCode(405);

    public async Task<IActionResult> OnPostAsync()
    {
        security.Record(Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!), "Staff sign-out", "Session");
        await HttpContext.SignOutAsync(SiteAccess.Staff);
        return LocalRedirect("/");
    }
}

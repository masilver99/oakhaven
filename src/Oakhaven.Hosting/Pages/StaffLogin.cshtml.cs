using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Oakhaven.Core;
using OtpNet;
using static Oakhaven.Hosting.StaffTokens;

namespace Oakhaven.Hosting.Pages;

[EnableRateLimiting(SiteAccess.Staff)]
public sealed class StaffLoginModel(IAccountDirectory<StaffAccount> accounts, Credentials<StaffAccount> credentials,
    IStaffDirectory directory, IStaffSecurity security, StaffTokens tokens, StaffMfaPolicy policy) : PageModel
{
    public bool OptionalMfa => policy.Optional;
    public bool Failed { get; private set; }
    public string? Ticket { get; private set; }
    public string? Setup { get; private set; }
    public string[]? Codes { get; private set; }
    public string Destination { get; private set; } = "/admin";

    private static string NewKey() => Base32Encoding.ToString(RandomNumberGenerator.GetBytes(20));
    private static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

    private IActionResult Prompt(Challenge challenge)
    {
        Setup = challenge.Setup;
        Ticket = tokens.Seal(challenge, TimeSpan.FromMinutes(5));
        return Page();
    }

    public async Task<IActionResult> OnPostAsync([FromForm] string? email, [FromForm] string? password,
        string? returnUrl, [FromForm] bool useMfa)
    {
        var account = email is { Length: > 0 and <= 254 } ? accounts.Find(email) : null;
        if (password is not { Length: > 0 and <= 256 } || !credentials.Matches(account, password) ||
            security.Read(account!.Id.Value, account.Stamp) is not { } factor)
        {
            security.Record(null, "Staff sign-in failed", account?.Id.Value.ToString() ?? "Unknown");
            Failed = true;
            Response.StatusCode = 401;
            return Page();
        }
        var destination = returnUrl?.Length <= 1024 && Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        if (policy.Optional && !useMfa)
        {
            security.Record(account.Id.Value, "Password-only test sign-in", account.Id.Value.ToString());
            await IssueCookieAsync(account.Id.Value, account.Email, account.Stamp, mfa: false);
            return LocalRedirect(destination ?? "/admin");
        }
        return Prompt(new(account.Id.Value, account.Stamp, factor.Version, factor.ProtectedData == null ? NewKey() : null,
            destination));
    }

    public async Task<IActionResult> OnPostVerifyAsync([FromForm] string? ticket, [FromForm] string? code,
        [FromForm] bool replace)
    {
        if (tokens.Open<Challenge>(ticket) is not { } auth ||
            security.Read(auth.Id, auth.Stamp) is not { } state || state.Version != auth.Version ||
            directory.Current(new(auth.Id), auth.Stamp) is not { } account) return Unauthorized();

        var enrolling = auth.Setup != null;
        var current = enrolling ? new Factor(auth.Setup!, -1, []) : tokens.Read(auth.Id, state.ProtectedData!);
        var input = code?.Trim().ToUpperInvariant() ?? "";
        var backup = input.Length == 24 && current.Hashes.Contains(Hash(input));
        var step = current.Step;
        if (!backup && (replace || input.Length != 6 || !input.All(char.IsAsciiDigit) ||
            !new Totp(Base32Encoding.ToBytes(current.Key)).VerifyTotp(input, out step, new VerificationWindow(1, 1)) ||
            step <= current.Step))
        {
            security.Record(null, "Second factor rejected", auth.Id.ToString());
            Ticket = ticket;
            Setup = auth.Setup;
            Failed = true;
            Response.StatusCode = 401;
            return Page();
        }
        if (backup && replace) return Prompt(auth with { Setup = NewKey() });

        if (enrolling)
        {
            Codes = Enumerable.Range(0, 10).Select(_ => Convert.ToHexString(RandomNumberGenerator.GetBytes(12))).ToArray();
            current = current with { Hashes = Codes.Select(Hash).ToArray() };
        }
        if (backup) current = current with { Hashes = current.Hashes.Where(h => h != Hash(input)).ToArray() };
        var data = tokens.Protect(auth.Id, current with { Step = step });
        if (security.Verify(auth.Id, auth.Stamp, auth.Version, data, enrolling, backup) is not Guid stamp)
            return Unauthorized();

        await IssueCookieAsync(auth.Id, account.Email, stamp, mfa: true);
        if (Url.IsLocalUrl(auth.Destination)) Destination = auth.Destination!;
        return enrolling ? Page() : LocalRedirect(Destination);
    }

    private async Task IssueCookieAsync(Guid id, string email, Guid stamp, bool mfa)
    {
        var identity = new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, id.ToString()),
            new Claim(ClaimTypes.Name, email),
            new Claim("directory", SiteAccess.Staff),
            new Claim("stamp", stamp.ToString()),
            new Claim("amr", mfa ? "mfa" : "pwd")
        ], SiteAccess.Staff);
        if (!mfa) identity.AddClaim(new Claim("test-run", policy.RunId));
        await HttpContext.SignInAsync(SiteAccess.Staff, new ClaimsPrincipal(identity));
    }
}

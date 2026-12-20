using System.Net.Mail;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Oakhaven.Core;
using Oakhaven.AspNetCore;

namespace Oakhaven.Web;

public sealed class StaffMfaPolicy(IConfiguration configuration)
{
    public bool Optional { get; } = configuration.GetValue<bool>("Oakhaven:OptionalStaffMfa");
    internal string RunId { get; } = Guid.NewGuid().ToString("N");

    internal bool Accepts(ClaimsPrincipal user) => user.HasClaim("amr", "mfa") ||
        (Optional && user.HasClaim("amr", "pwd") && user.HasClaim("test-run", RunId));
}

internal static class SiteAccess
{
    internal const string Invitations = "StaffInvitations";
    internal const string Enrollment = "MemberEnrollment";
    internal const string MemberRecovery = "MemberRecovery";
    internal const string Staff = "Staff";
    internal const string Member = MemberAccess.Scheme;

    public static void AddSiteAccess(this IServiceCollection services)
    {
        services.AddSingleton<StaffMfaPolicy>();
        var auth = services.AddAuthentication();
        AddDirectory<StaffAccount>(auth, Staff, "/admin");
        // The member cookie covers the whole site so restricted pages anywhere in the tree can read it.
        AddDirectory<MemberAccount>(auth, Member, "/members", cookiePath: "/");
        services.AddAuthorization(options =>
        {
            foreach (var scheme in new[] { Staff, Member })
                options.AddPolicy(scheme, policy => policy.AddAuthenticationSchemes(scheme)
                    .RequireAuthenticatedUser().RequireClaim("directory", scheme));
            foreach (var permission in new[] { StaffPermissions.Manage, StaffPermissions.Settings, StaffPermissions.Publish, StaffPermissions.Members })
                options.AddPolicy(permission, policy => policy.AddAuthenticationSchemes(Staff)
                    .RequireAuthenticatedUser().RequireClaim("directory", Staff).RequireClaim(StaffPermissions.Claim, permission));
            options.AddPolicy("club.settings.edit", policy => policy.AddAuthenticationSchemes(Staff)
                .RequireAuthenticatedUser().RequireClaim("directory", Staff)
                .RequireClaim(StaffPermissions.Claim, StaffPermissions.Settings));
        });
        services.AddScoped<StaffTokens>();
        services.AddRazorPages(options =>
        {
            foreach (var page in new[] { "/Admin", "/Database", "/Trash", "/Redirects", "/MediaLibrary", "/MediaFile", "/StaffLogout" })
                options.Conventions.AuthorizePage(page, Staff);
            options.Conventions.AuthorizePage("/Settings", StaffPermissions.Settings);
            options.Conventions.AuthorizePage("/Audit", StaffPermissions.Manage);
            options.Conventions.AuthorizePage("/Staff", StaffPermissions.Manage);
            options.Conventions.AuthorizePage("/Members", StaffPermissions.Members);
            options.Conventions.AuthorizePage("/MemberHub", Member);
        });
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            foreach (var scheme in new[] { Staff, Member, Enrollment, Invitations, "Recovery", MemberRecovery })
                options.AddFixedWindowLimiter(scheme, limiter =>
                {
                    limiter.PermitLimit = 30;
                    limiter.Window = TimeSpan.FromMinutes(1);
                });
        });
    }

    private static void AddDirectory<T>(AuthenticationBuilder auth, string scheme, string path, string? cookiePath = null) where T : class, new()
    {
        auth.Services.AddSingleton<Credentials<T>>();
        auth.AddCookie(scheme, options =>
        {
            options.Cookie.Name = "Oakhaven." + scheme;
            options.Cookie.Path = cookiePath ?? path;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.LoginPath = path + "/login";
            options.ExpireTimeSpan = TimeSpan.FromHours(4);
            options.SlidingExpiration = false;
            options.Events.OnValidatePrincipal = async context =>
            {
                var user = context.Principal;
                if (user?.FindFirstValue("directory") == scheme &&
                    Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) &&
                    Guid.TryParse(user.FindFirstValue("stamp"), out var stamp))
                {
                    var services = context.HttpContext.RequestServices;
                    if (scheme == Staff)
                    {
                        var entry = services.GetRequiredService<IStaffDirectory>().Current(new(id), stamp);
                        if (services.GetRequiredService<StaffMfaPolicy>().Accepts(user) &&
                            entry is { Role: var current } && Enum.IsDefined(current) && user.Identity is ClaimsIdentity identity)
                        {
                            identity.AddClaim(new Claim(ClaimTypes.Role, current.ToString()));
                            identity.AddScope(entry.Scope);
                            services.GetRequiredService<StaffActor>().Id = id;
                            foreach (var permission in StaffPermissions.For(current))
                                identity.AddClaim(new Claim(StaffPermissions.Claim, permission));
                            return;
                        }
                    }
                    else if (services.GetRequiredService<IMemberDirectory>().ActiveGroups(new(id), stamp) is { } groups &&
                             user.Identity is ClaimsIdentity member)
                    {
                        // Groups come from current grants on every request, never from the cookie.
                        foreach (var claim in member.FindAll(MemberAccess.GroupClaim).ToList()) member.RemoveClaim(claim);
                        foreach (var group in groups) member.AddClaim(new Claim(MemberAccess.GroupClaim, group));
                        return;
                    }
                }
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(scheme);
            };
            options.Events.OnRedirectToAccessDenied = async context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                if (scheme == Member && !IsApi(context.Request))
                {
                    context.Response.ContentType = "text/html; charset=utf-8";
                    await context.Response.WriteAsync("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\">" +
                        "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>Access denied</title>" +
                        "<link rel=\"stylesheet\" href=\"/site.css\"></head><body><main><section class=\"hero\"><h1>Access denied</h1>" +
                        "</section><section><p>Your membership does not include this area.</p><p><a href=\"/members\">Member hub</a></p>" +
                        "</section></main></body></html>");
                }
            };
            options.Events.OnRedirectToLogin = context =>
            {
                if (IsApi(context.Request)) context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                else context.Response.Redirect(context.RedirectUri);
                return Task.CompletedTask;
            };
        });
    }

    // Module APIs answer 401 or 403 rather than redirecting to a sign-in form.
    private static bool IsApi(HttpRequest request) => request.Path.Value?.Contains("/api/", StringComparison.Ordinal) == true;

    internal static bool IsCommand(string command) => command is
        "--create-staff" or "--create-member" or "--suspend-staff" or "--suspend-member";

    internal static int Run(IServiceProvider services, string[] args)
    {
        if (args.Length != 2 || !IsCommand(args[0]) || args[1].Length > 254 ||
            !MailAddress.TryCreate(args[1], out var address) || address.Address != args[1])
        {
            Console.Error.WriteLine("Supply one account command and an email address.");
            return 2;
        }
        var suspend = args[0].StartsWith("--suspend-", StringComparison.Ordinal);
        var password = suspend ? "" : ReadPassword();
        if (!suspend && (password.Length is < 15 or > 256 || string.IsNullOrWhiteSpace(password)))
        {
            Console.Error.WriteLine("Use a password of 15 to 256 characters.");
            return 2;
        }
        bool Apply<T>() where T : class, new()
        {
            var directory = services.GetRequiredService<IAccountDirectory<T>>();
            return suspend ? directory.Suspend(address.Address) :
                directory.Create(address.Address, services.GetRequiredService<Credentials<T>>().Hash(password));
        }
        var success = args[0].EndsWith("-staff", StringComparison.Ordinal) ? Apply<StaffAccount>() : Apply<MemberAccount>();
        Console.WriteLine(success ? (suspend ? "Account suspended." : "Account created.") :
            (suspend ? "No eligible account found. The last administrator cannot be suspended." :
                "Account already exists or staff setup is complete. Invite additional staff from the editor."));
        return success ? 0 : 1;
    }

    private static string ReadPassword()
    {
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        Console.Write("New password (15–256 characters): ");
        var text = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace && text.Length > 0) text.Length--;
            else if (!char.IsControl(key.KeyChar)) text.Append(key.KeyChar);
        }
        Console.WriteLine();
        return text.ToString();
    }
}

public sealed class Credentials<T> where T : class, new()
{
    private readonly PasswordHasher<T> hasher = new();
    private readonly T subject = new();
    private readonly string dummy;

    public Credentials() => dummy = Hash(Guid.NewGuid().ToString());
    public string Hash(string password) => hasher.HashPassword(subject, password);

    public bool Matches(LoginAccount<T>? account, string password) =>
        hasher.VerifyHashedPassword(subject, account is { Active: true } ? account.PasswordHash : dummy, password) != PasswordVerificationResult.Failed
        && account is { Active: true };
}

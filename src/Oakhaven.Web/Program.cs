using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Oakhaven.AspNetCore;
using Oakhaven.Core;
using Oakhaven.Persistence.Sqlite;
using Oakhaven.Persistence.SqlServer;
using Oakhaven.Persistence.Postgres;
using Oakhaven.Persistence.MySql;
using Oakhaven.TeamPlanner;
using Oakhaven.Web;

var check = Array.IndexOf(args, "--check-manifest");
if (check >= 0 && (args.Length != 2 || check != 0 || string.IsNullOrWhiteSpace(args[1]) || args[1].StartsWith("--")))
{
    Console.Error.WriteLine("Usage: Oakhaven.Web --check-manifest <previous.json>");
    Environment.ExitCode = 2;
    return;
}
var accountCommand = args.Any(SiteAccess.IsCommand);
var archive = args.Any(SiteArchive.IsCommand);
if (archive && !SiteArchive.Valid(args))
{
    Console.Error.WriteLine("Usage: Oakhaven.Web --backup <new.zip> | --restore <backup.zip>");
    Environment.ExitCode = 2;
    return;
}
var builder = WebApplication.CreateBuilder(check >= 0 || accountCommand || archive ? [] : args);

// Preserve the original repository-relative data directory when running from source.
var root = builder.Environment.ContentRootPath;
if (File.Exists(Path.Combine(root, "Oakhaven.Web.csproj")) && File.Exists(Path.Combine(root, "../../Oakhaven.slnx")))
    root = Path.GetFullPath("../..", root);
var data = Path.GetFullPath(builder.Configuration["Oakhaven:Data"] ?? "App_Data", root);
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(data, "keys")));
builder.Services.AddOakhaven(Portside.Register, new RosterModule(), new TeamPlannerModule("players"));
builder.Services.AddSiteAccess();
builder.Services.AddScoped<MemberVerification>();
builder.Services.AddSingleton<IMediaFiles>(new FolderMediaFiles(Path.Combine(data, "media")));
builder.Services.AddSingleton(services => new MediaRenditions(services.GetRequiredService<IMediaFiles>(),
    Path.Combine(data, "renditions"), services.GetRequiredService<ILogger<MediaRenditions>>()));
builder.Services.AddScoped<StaffInvitations>();
var smtp = builder.Configuration.GetSection("Oakhaven:Smtp");
if (string.IsNullOrWhiteSpace(smtp["Host"]))
    builder.Services.AddSingleton<IAccountMail>(new LocalVerificationSender(Path.Combine(data, "mail")));
else
    builder.Services.AddSingleton<IAccountMail>(new SmtpVerificationSender(smtp));
builder.Services.Configure<AdminOptions>(admin =>
{
    admin.SiteName = "Portside FC";
    admin.InitialPath = "/fixtures";
});
var provider = builder.Configuration["Oakhaven:Provider"] ?? "Sqlite";
string Connection() => builder.Configuration.GetConnectionString("Oakhaven")
    ?? throw new InvalidOperationException("Set ConnectionStrings__Oakhaven for a server database.");
switch (provider.ToLowerInvariant())
{
    case "sqlite": builder.Services.AddOakhavenSqlite(Path.Combine(data, "oakhaven.db")); break;
    case "sqlserver": builder.Services.AddOakhavenSqlServer(Connection()); break;
    case "postgres": builder.Services.AddOakhavenPostgres(Connection()); break;
    case "mysql": builder.Services.AddOakhavenMySql(Connection()); break;
    default: throw new InvalidOperationException("Unknown Oakhaven provider.");
}
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.WebHost.UseStaticWebAssets();
builder.WebHost.UseUrls($"http://127.0.0.1:{builder.Configuration.GetValue("Oakhaven:Port", 5188)}");

var app = builder.Build();
var stage = "module and view validation";
try
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.ValidateOakhaven();
    var catalog = scope.ServiceProvider.GetRequiredService<PageDefinitions>();
    if (check >= 0)
    {
        try
        {
            catalog.CheckCompatibility(File.ReadAllText(args[1]));
            Console.WriteLine("Definition manifest is compatible.");
        }
        catch (InvalidOperationException error)
        {
            Console.Error.WriteLine(error.Message);
            Environment.ExitCode = 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine("Cannot read the baseline manifest. Check its path and JSON format.");
            Environment.ExitCode = 2;
        }
        return;
    }
    if (args.Contains("--manifest"))
    {
        Console.WriteLine(catalog.Manifest);
        return;
    }
    stage = "data directory creation";
    Directory.CreateDirectory(Path.Combine(data, "keys"));
    if (archive && args[0] == "--restore")
    {
        stage = "restore";
        Environment.ExitCode = await SiteArchive.RestoreAsync(scope.ServiceProvider, Path.GetFullPath(args[1]),
            Path.Combine(data, "keys"), Portside.SeedPages);
        return;
    }
    stage = "database migration and content compatibility";
    scope.ServiceProvider.GetRequiredService<ISiteInitializer>().Initialize(Portside.SeedPages);
    stage = "media measurement";
    if (MediaImages.MeasureExisting(scope.ServiceProvider) is > 0 and var measured)
        app.Logger.LogInformation("Recorded the size of {Count} existing images", measured);
    if (archive)
    {
        stage = "backup";
        Environment.ExitCode = SiteArchive.Backup(scope.ServiceProvider, Path.GetFullPath(args[1]), Path.Combine(data, "keys"));
        return;
    }
    if (accountCommand)
    {
        stage = "account administration";
        Environment.ExitCode = SiteAccess.Run(scope.ServiceProvider, args);
        return;
    }
    app.Logger.LogInformation("Site initialized with {Provider} and {PageCount} page types", provider, catalog.Pages.Count);
}
catch (Exception error)
{
    app.Logger.LogCritical("Site initialization failed during {Stage} with {Provider} and {ErrorType}",
        stage, provider, error.GetType().Name);
    Environment.ExitCode = 1;
    return;
}

app.Use(async (ctx, next) =>
{
    if (ctx.Connection.RemoteIpAddress is not { } ip || !IPAddress.IsLoopback(ip)
        || ctx.Request.Host.Host is not ("127.0.0.1" or "localhost"))
    {
        ctx.Response.StatusCode = 403;
        return;
    }
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; frame-ancestors 'self'; base-uri 'none'; form-action 'self'";
    await next();
});
app.UseMiddleware<RequestDiagnostics>();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapOakhavenModules();
app.MapRazorPages();
app.Run();

using System.Net;
using Oakhaven.AspNetCore;
using Oakhaven.Hosting;
using Oakhaven.Persistence.Sqlite;
using Oakhaven.Persistence.SqlServer;
using Oakhaven.Persistence.Postgres;
using Oakhaven.Persistence.MySql;
using Oakhaven.TeamPlanner;
using Oakhaven.Web;

if (SiteCommand.Parse(args) is not { } command) return;
var builder = WebApplication.CreateBuilder(command.HostArguments);

// Preserve the original repository-relative data directory when running from source.
var root = builder.Environment.ContentRootPath;
if (File.Exists(Path.Combine(root, "Oakhaven.Web.csproj")) && File.Exists(Path.Combine(root, "../../Oakhaven.slnx")))
    root = Path.GetFullPath("../..", root);
var data = Path.GetFullPath(builder.Configuration["Oakhaven:Data"] ?? "App_Data", root);

builder.AddOakhavenHosting(data);
builder.Services.AddOakhaven(Portside.Register, new RosterModule(), new TeamPlannerModule("players"));
builder.Services.AddAuthorization(options =>
    options.AddPolicy("club.settings.edit", policy => policy.AddAuthenticationSchemes(StaffPermissions.Scheme)
        .RequireAuthenticatedUser().RequireClaim("directory", StaffPermissions.Scheme)
        .RequireClaim(StaffPermissions.Claim, StaffPermissions.Settings)));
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
builder.WebHost.UseUrls($"http://127.0.0.1:{builder.Configuration.GetValue("Oakhaven:Port", 5188)}");

var app = builder.Build();
if (!await app.InitializeOakhavenAsync(command, Portside.SeedPages)) return;

// The sample site is for this machine only.
app.Use(async (context, next) =>
{
    if (context.Connection.RemoteIpAddress is not { } ip || !IPAddress.IsLoopback(ip)
        || context.Request.Host.Host is not ("127.0.0.1" or "localhost"))
    {
        context.Response.StatusCode = 403;
        return;
    }
    await next();
});
app.UseOakhavenHosting();
app.MapOakhavenModules();
app.MapRazorPages();
app.Run();

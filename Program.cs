using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Oakhaven;
using System.Net;

var builder = WebApplication.CreateBuilder(args);
var data = Path.GetFullPath(builder.Configuration["Oakhaven:Data"] ?? "App_Data", builder.Environment.ContentRootPath);
Directory.CreateDirectory(data);
builder.Services.AddDataProtection().PersistKeysToFileSystem(Directory.CreateDirectory(Path.Combine(data,"keys")));
var connection = new SqliteConnectionStringBuilder { DataSource = Path.Combine(data,"oakhaven.db") };
builder.Services.AddDbContext<SiteDb>(o => o.UseSqlite(connection.ToString()));
builder.Services.AddScoped<ContentService>();
builder.Services.AddRazorPages();
builder.WebHost.UseUrls($"http://127.0.0.1:{builder.Configuration.GetValue("Oakhaven:Port", 5188)}");
var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<SiteDb>();
    db.Database.Migrate();
    scope.ServiceProvider.GetRequiredService<ContentService>().Seed();
}
app.Use(async (ctx, next) =>
{
    if (ctx.Connection.RemoteIpAddress is not { } ip || !IPAddress.IsLoopback(ip)
        || ctx.Request.Host.Host is not ("127.0.0.1" or "localhost"))
    {
        ctx.Response.StatusCode = 403;
        return;
    }
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; frame-ancestors 'self'; base-uri 'none'; form-action 'self'";
    await next();
});
app.UseStaticFiles();
app.UseRouting();
app.MapRazorPages();
app.Run();

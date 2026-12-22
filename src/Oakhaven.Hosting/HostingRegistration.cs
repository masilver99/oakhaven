using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Oakhaven.AspNetCore;
using Oakhaven.Core;
using Oakhaven.Persistence.EntityFrameworkCore;

namespace Oakhaven.Hosting;

internal sealed record SiteData(string Folder)
{
    public string Keys => Path.Combine(Folder, "keys");
}

public static class HostingRegistration
{
    /// <summary>
    /// Adds staff and member sign-in, account mail, media storage and backup. The site also calls
    /// <c>AddOakhaven</c> and registers one database provider.
    /// </summary>
    /// <param name="builder">The site's application builder.</param>
    /// <param name="dataFolder">A private writable folder for keys, media and local mail. It must not be served.</param>
    public static WebApplicationBuilder AddOakhavenHosting(this WebApplicationBuilder builder, string dataFolder)
    {
        var data = new SiteData(Path.GetFullPath(dataFolder, builder.Environment.ContentRootPath));
        var services = builder.Services;
        services.AddSingleton(data);
        // The default name is the content root path, which would make authenticator secrets unreadable after a move or a
        // restore elsewhere. The key folder already isolates one site from another. Never change this name.
        services.AddDataProtection().SetApplicationName("Oakhaven").PersistKeysToFileSystem(new DirectoryInfo(data.Keys));
        services.AddSiteAccess();
        services.AddSingleton(new AccountLinks(builder.Configuration));
        services.AddScoped<MemberVerification>();
        services.AddScoped<StaffInvitations>();
        services.AddSingleton<IMediaFiles>(new FolderMediaFiles(Path.Combine(data.Folder, "media")));
        services.AddSingleton(sp => new MediaRenditions(sp.GetRequiredService<IMediaFiles>(),
            Path.Combine(data.Folder, "renditions"), sp.GetRequiredService<ILogger<MediaRenditions>>()));
        var smtp = builder.Configuration.GetSection("Oakhaven:Smtp");
        services.AddSingleton<IAccountMail>(string.IsNullOrWhiteSpace(smtp["Host"])
            ? new LocalAccountMail(Path.Combine(data.Folder, "mail"))
            : new SmtpAccountMail(smtp));

        // These categories can log content values and the single-use codes in account links.
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        builder.WebHost.UseStaticWebAssets();
        return builder;
    }

    /// <summary>
    /// Validates the site, then runs its maintenance command or prepares the database. Returns false when the process
    /// should exit without serving requests, with the exit code already set.
    /// </summary>
    public static async Task<bool> InitializeOakhavenAsync(this WebApplication app, SiteCommand command,
        IReadOnlyList<SeedPage> seeds)
    {
        var data = app.Services.GetRequiredService<SiteData>();
        var provider = "no database provider";
        var stage = "module and view validation";
        try
        {
            using var scope = app.Services.CreateScope();
            var services = scope.ServiceProvider;
            provider = services.GetRequiredService<ModuleDatabase>().Provider;
            services.ValidateOakhaven();
            var catalog = services.GetRequiredService<PageDefinitions>();
            if (command.Name == "--check-manifest")
            {
                Environment.ExitCode = CheckManifest(catalog, command.Value);
                return false;
            }
            if (command.Name == "--manifest")
            {
                Console.WriteLine(catalog.Manifest);
                return false;
            }
            stage = "data directory creation";
            Directory.CreateDirectory(data.Keys);
            if (command.Name == "--restore")
            {
                stage = "restore";
                Environment.ExitCode = await SiteArchive.RestoreAsync(services, Path.GetFullPath(command.Value), data.Keys, seeds);
                return false;
            }
            stage = "database migration and content compatibility";
            services.GetRequiredService<ISiteInitializer>().Initialize(seeds);
            if (command.Name == "--backup")
            {
                stage = "backup";
                Environment.ExitCode = SiteArchive.Backup(services, Path.GetFullPath(command.Value), data.Keys);
                return false;
            }
            if (command.Name != null)
            {
                stage = "account administration";
                Environment.ExitCode = SiteAccess.Run(services, command.Name, command.Value);
                return false;
            }
            app.Logger.LogInformation("Site initialized with {Provider} and {PageCount} page types", provider, catalog.Pages.Count);
            return true;
        }
        catch (Exception error)
        {
            app.Logger.LogCritical("Site initialization failed during {Stage} with {Provider} and {ErrorType}",
                stage, provider, error.GetType().Name);
            Environment.ExitCode = 1;
            return false;
        }
    }

    private static int CheckManifest(PageDefinitions catalog, string path)
    {
        try
        {
            catalog.CheckCompatibility(File.ReadAllText(path));
            Console.WriteLine("Definition manifest is compatible.");
            return 0;
        }
        catch (InvalidOperationException error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine("Cannot read the baseline manifest. Check its path and JSON format.");
            return 2;
        }
    }

    /// <summary>
    /// Adds the security headers, error handling, static files, routing, sign-in limits and authorization in the order
    /// they rely on. Call it before mapping endpoints. Host or proxy checks belong before it.
    /// </summary>
    public static WebApplication UseOakhavenHosting(this WebApplication app)
    {
        app.Use((context, next) =>
        {
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["Content-Security-Policy"] =
                "default-src 'self'; frame-ancestors 'self'; base-uri 'none'; form-action 'self'";
            return next();
        });
        app.UseMiddleware<RequestDiagnostics>();
        app.UseStaticFiles();
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        return app;
    }
}

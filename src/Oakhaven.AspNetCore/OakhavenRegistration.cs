using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Delivery;

namespace Oakhaven.AspNetCore;

public sealed class AdminOptions
{
    public string SiteName { get; set; } = "Website";
    public string InitialPath { get; set; } = "/";
}

public static class OakhavenRegistration
{
    public static void ValidateOakhaven(this IServiceProvider services)
    {
        foreach (var module in services.GetServices<IOakhavenModule>())
            foreach (var type in module.RequiredServices)
                services.GetRequiredService(type);

        var views = services.GetRequiredService<Microsoft.AspNetCore.Mvc.Razor.IRazorViewEngine>();
        var definitions = services.GetRequiredService<PageDefinitions>();
        foreach (var component in definitions.Layout.Sections.Select(s => s.View)
            .Concat(definitions.Layout.Widgets.Select(w => w.View)))
            if (!views.GetView(null, component, isMainPage: false).Success)
                throw new InvalidOperationException($"Missing layout partial '{component}'.");
        foreach (var page in definitions.Pages)
            if (!views.GetView(null, page.View!, isMainPage: false).Success)
                throw new InvalidOperationException($"Missing Razor partial for '{page.Key}'.");
    }

    /// <summary>
    /// Maps module endpoints such as app APIs, the image crop stylesheet and admin search. Call after routing and authorization
    /// middleware.
    /// </summary>
    public static Microsoft.AspNetCore.Routing.IEndpointRouteBuilder MapOakhavenModules(
        this Microsoft.AspNetCore.Routing.IEndpointRouteBuilder routes)
    {
        MediaCrops.Map(routes);
        AdminSearch.Map(routes);
        foreach (var module in routes.ServiceProvider.GetServices<IOakhavenModule>())
            module.MapEndpoints(routes);
        return routes;
    }

    public static IServiceCollection AddOakhaven(
        this IServiceCollection services, Action<PageDefinitionsBuilder> register, params IOakhavenModule[] modules)
    {
        var definitions = new PageDefinitionsBuilder();
        register(definitions);
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in modules)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(module.Key);
            if (!keys.Add(module.Key) || module.Version is null)
                throw new InvalidOperationException($"Duplicate module or missing version for '{module.Key}'.");
            module.Register(definitions, services);
            services.AddSingleton<IOakhavenModule>(module);
        }
        services.AddSingleton(definitions.Build());
        services.AddScoped<RecordAuthoring>();
        services.AddScoped<WebPConversions>();
        services.AddScoped<SiteSettings>();
        services.AddScoped<ISiteSettings>(sp => sp.GetRequiredService<SiteSettings>());
        services.AddAuthorization(AddAccessPolicies);
        services.AddScoped<SettingsAccess>();
        services.AddScoped<AdminTools>();
        services.AddScoped<AdminNavigation>();
        services.AddScoped<AdminSearch>();
        services.AddScoped<IAdminSearchSource, NavigationSearch>();
        services.AddScoped<IAdminSearchSource, ContentSearch>();
        services.AddScoped<IAdminSearchSource, SettingsSearch>();
        services.AddScoped<MemberApps>();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentMember, CurrentMember>();
        services.AddScoped<IPageAuthoring, PageAuthoring>();
        services.AddScoped<RedirectAuthoring>();
        services.AddScoped<IPublishedCollections, PublishedCollections>();
        services.AddScoped<IPublishedPages, PublishedPages>();
        services.AddScoped<ISiteSearch, SiteSearch>();
        services.AddScoped<PageViewBuilder>();
        services.AddScoped<IPagePreview>(sp => sp.GetRequiredService<PageViewBuilder>());
        // The editor protects itself so a host cannot expose it by omission. Each page model still checks the
        // finer permission and scope for its own actions. A host that registers no Staff scheme fails closed.
        services.AddRazorPages(options =>
        {
            foreach (var page in EditorPages)
                options.Conventions.AuthorizePage(page, StaffPermissions.Scheme);
            options.Conventions.AuthorizePage("/Settings", StaffPermissions.Settings);
        });
        return services;
    }

    private static readonly string[] EditorPages = ["/Admin", "/Database", "/Trash", "/Redirects", "/MediaLibrary", "/MediaFile"];

    /// <summary>
    /// The named policies Oakhaven pages and modules rely on: <c>Staff</c> and <c>Member</c> require a signed-in
    /// account from that directory, and each staff permission also requires its permission claim. Hosts sign
    /// principals in with a matching <c>directory</c> claim and add their own policies alongside these.
    /// </summary>
    private static void AddAccessPolicies(Microsoft.AspNetCore.Authorization.AuthorizationOptions options)
    {
        foreach (var scheme in new[] { StaffPermissions.Scheme, MemberAccess.Scheme })
            options.AddPolicy(scheme, policy => policy.AddAuthenticationSchemes(scheme)
                .RequireAuthenticatedUser().RequireClaim("directory", scheme));
        foreach (var permission in new[] { StaffPermissions.Manage, StaffPermissions.Settings, StaffPermissions.Publish, StaffPermissions.Members })
            options.AddPolicy(permission, policy => policy.AddAuthenticationSchemes(StaffPermissions.Scheme)
                .RequireAuthenticatedUser().RequireClaim("directory", StaffPermissions.Scheme)
                .RequireClaim(StaffPermissions.Claim, permission));
    }
}

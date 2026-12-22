using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.AspNetCore;

namespace Oakhaven.IntegrationTests;

/// <summary>
/// A site built from the packages gets the editor through <c>AddOakhaven</c> alone, so the editor must carry its
/// own authorization rather than rely on conventions the Portside host happens to add.
/// </summary>
public sealed class EditorAccessTests
{
    private static IReadOnlyList<RouteEndpoint> PageEndpoints()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(OakhavenRegistration).Assembly.GetName().Name,
            EnvironmentName = "Testing"
        });
        builder.Services.AddOakhaven(cms => cms.Page("standard", "Content page", []));
        var app = builder.Build();
        app.MapRazorPages();
        return ((IEndpointRouteBuilder)app).DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>().ToList();
    }

    private static string[] Policies(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy ?? "").ToArray();

    [Fact]
    public void Every_editor_route_requires_a_staff_policy_without_host_conventions()
    {
        var editor = PageEndpoints().Where(e => e.RoutePattern.RawText?.StartsWith("admin", StringComparison.Ordinal) == true).ToList();
        Assert.Contains(editor, e => e.RoutePattern.RawText == "admin/media");
        Assert.Contains(editor, e => e.RoutePattern.RawText == "admin/trash");
        Assert.All(editor, e => Assert.NotEmpty(Policies(e)));
        Assert.All(editor, e => Assert.All(Policies(e), p =>
            Assert.Contains(p, new[] { StaffPermissions.Scheme, StaffPermissions.Settings })));
        Assert.Equal([StaffPermissions.Settings],
            Policies(editor.Single(e => e.RoutePattern.RawText == "admin/settings/{key?}")));
    }

    [Fact]
    public void Public_routes_stay_anonymous()
    {
        var endpoints = PageEndpoints();
        foreach (var route in new[] { "{**slug}", "search", "sitemap.xml", "robots.txt", "media/{id:guid}/{name?}" })
            Assert.Empty(Policies(endpoints.Single(e => e.RoutePattern.RawText == route)));
    }

    [Fact]
    public void Access_policies_are_defined_by_the_library()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddOakhaven(cms => cms.Page("standard", "Content page", []));
        var options = services.BuildServiceProvider()
            .GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthorizationOptions>>().Value;
        foreach (var name in new[] { StaffPermissions.Scheme, MemberAccess.Scheme, StaffPermissions.Manage,
                     StaffPermissions.Settings, StaffPermissions.Publish, StaffPermissions.Members })
            Assert.NotNull(options.GetPolicy(name));
    }
}

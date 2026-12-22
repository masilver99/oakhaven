using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.AspNetCore;
using Oakhaven.Authoring;
using Oakhaven.Core;

namespace Oakhaven.IntegrationTests;

public sealed class AdminSearchTests
{
    private static int Score(string query, string title, params string?[] supporting) =>
        AdminSearchQuery.Parse(query)!.Score(title, supporting);

    [Fact]
    public void Better_title_matches_rank_higher_and_every_term_must_match()
    {
        int[] scores = [Score("match day", "Match Day"), Score("match", "Match day"), Score("day", "Match day"),
            Score("atch", "Match day"), Score("news", "Match day", "/news/match")];
        Assert.Equal(scores.OrderDescending(), scores);
        Assert.Equal(scores.Length, scores.Distinct().Count());
        Assert.All(scores, s => Assert.True(s > 0));
        Assert.True(Score("match news", "Match day", "/news") > 0);
        Assert.Equal(0, Score("match shop", "Match day", "/news", null));
        Assert.Equal(0, Score("  ", "Match day"));
        Assert.Null(AdminSearchQuery.Parse(new string('x', 101)));
    }

    private static ServiceProvider Host()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddOakhaven(cms =>
        {
            cms.Page("page", "Content page", []);
            cms.Collection<string>("players", "Players", [new("position", "Position", "Player")], record => record.Name);
            cms.Settings("mail", "Mail", "mail.edit", [new("key", "Delivery key", "Server")],
                new Dictionary<string, string> { ["key"] = "topsecret" }, v => v["key"]);
        });
        services.AddAuthorization(o => o.AddPolicy("mail.edit", p => p.RequireClaim("mail")));
        services.AddScoped<IPageAuthoring, Tree>();
        return services.BuildServiceProvider();
    }

    private static ClaimsPrincipal User(StaffScope? scope, params Claim[] claims)
    {
        var identity = new ClaimsIdentity(claims, "test");
        identity.AddScope(scope);
        return new(identity);
    }

    private static async Task<AdminSearchHit[]> Find(ClaimsPrincipal user, string query)
    {
        using var host = Host();
        using var scope = host.CreateScope();
        var groups = await scope.ServiceProvider.GetRequiredService<AdminSearch>().SearchAsync(user, AdminSearchQuery.Parse(query)!);
        Assert.All(groups, g => Assert.InRange(g.Hits.Count, 1, AdminSearch.GroupLimit));
        return groups.SelectMany(g => g.Hits).ToArray();
    }

    [Fact]
    public async Task Pages_outside_the_staff_scope_are_never_returned()
    {
        Assert.Equal(["/admin/3", "/admin/2"], (await Find(User(null), "club")).Select(h => h.Url));
        Assert.Equal(["/admin/3"], (await Find(User(new([3], [])), "club")).Select(h => h.Url));
        Assert.Empty(await Find(User(new([], ["players"])), "club"));
    }

    [Fact]
    public async Task Settings_need_both_permissions_and_values_stay_private()
    {
        var permission = new Claim(StaffPermissions.Claim, StaffPermissions.Settings);
        var allowed = User(null, permission, new Claim("mail", "yes"));
        Assert.Contains(await Find(allowed, "delivery"), h => h.Url == "/admin/settings/mail#setting-key");
        Assert.Empty(await Find(allowed, "topsecret"));
        Assert.Empty(await Find(User(null, permission), "delivery"));
        Assert.Empty(await Find(User(null, new Claim("mail", "yes")), "delivery"));
    }

    [Fact]
    public async Task Screens_and_shortcuts_follow_permissions()
    {
        var editor = await Find(User(null), "");
        Assert.Contains(editor, h => h.Url == "/admin/media");
        Assert.DoesNotContain(editor, h => h.Url is "/admin/staff" or "/admin/members" or "/admin/settings" or "/admin/redirects");
        Assert.Empty(await Find(User(null), "audit"));
        Assert.Contains(await Find(User(null, new Claim(StaffPermissions.Claim, StaffPermissions.Manage)), "audit"),
            h => h.Url == "/admin/audit");

        var collectionOnly = User(new([], ["players"]));
        Assert.DoesNotContain(await Find(collectionOnly, "content"), h => h.Url.StartsWith("/admin#"));
        Assert.Contains(await Find(collectionOnly, "add record"), h => h.Url == "/admin/database/players?create=true");
        Assert.Empty(await Find(User(new([3], [])), "players"));
    }

    [Fact]
    public void Endpoint_requires_the_staff_policy()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Services.AddOakhaven(cms => cms.Page("page", "Content page", []));
        var app = builder.Build();
        app.MapOakhavenModules();
        var endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == AdminSearch.Path);
        Assert.Equal([StaffPermissions.Scheme], endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy));
    }

    /// <summary>Home, with "Our club" and its child "Club shop" beneath it.</summary>
    private sealed class Tree : IPageAuthoring
    {
        IReadOnlyList<TreeEntry> IPageAuthoring.Tree() =>
        [
            new(new PageInfo(1, null, "/", "page", 1, 1), "Home"),
            new(new PageInfo(2, 1, "/about", "page", 1, 1), "Our club"),
            new(new PageInfo(3, 2, "/about/shop", "page", 1, null), "Club shop")
        ];
        PageDraft? IPageAuthoring.GetDraft(int id) => throw new NotSupportedException();
        PageChange IPageAuthoring.CreateDraft(int parentId, string title, string? slug, string type) => throw new NotSupportedException();
        PageChange IPageAuthoring.PublishLayout(int id, int expected, Document content) => throw new NotSupportedException();
        PageChange IPageAuthoring.Save(int id, int expected, Document content, bool publish) => throw new NotSupportedException();
        PageChange IPageAuthoring.MoveToTrash(int id, int expected) => throw new NotSupportedException();
        IReadOnlyList<TrashEntry> IPageAuthoring.Trash() => throw new NotSupportedException();
        PageChange IPageAuthoring.Restore(int id) => throw new NotSupportedException();
        PageChange IPageAuthoring.DeleteForever(int id) => throw new NotSupportedException();
        PageChange IPageAuthoring.Move(int id, int expected, int parentId, string? segment) => throw new NotSupportedException();
        PageChange IPageAuthoring.Unpublish(int id, int expected) => throw new NotSupportedException();
        PageChange IPageAuthoring.Duplicate(int id) => throw new NotSupportedException();
    }
}

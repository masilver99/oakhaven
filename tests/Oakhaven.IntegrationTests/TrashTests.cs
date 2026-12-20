using Microsoft.Extensions.DependencyInjection;
using Oakhaven.AspNetCore;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Delivery;
using Oakhaven.Persistence.Sqlite;

namespace Oakhaven.IntegrationTests;

public sealed class TrashTests : IDisposable
{
    private readonly string file = Path.Combine(Path.GetTempPath(), "oak-trash-" + Guid.NewGuid().ToString("N") + ".db");
    private readonly ServiceProvider services;

    public TrashTests()
    {
        var builder = new ServiceCollection().AddOakhaven(cms =>
        {
            cms.Page("page", "Page", new Field("related", "Related page", "Links", "link"));
            cms.Collection("players", "Players", [new("club", "Club page", "Links", "link")], row => row.Name);
            cms.Settings("site.footer", "Footer", "settings.manage", [new("legal", "Legal page", "Footer", "link")],
                new Dictionary<string, string> { ["legal"] = "" }, values => values["legal"]);
        });
        builder.AddOakhavenSqlite(file);
        services = builder.BuildServiceProvider(validateScopes: true);
        Initialize();
    }

    private void Initialize()
    {
        using var scope = services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ISiteInitializer>().Initialize(
            [new("/", "page", new(new Dictionary<string, string> { ["title"] = "Home" }, []))]);
    }

    public void Dispose()
    {
        services.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(file);
    }

    private static Document Page(string title, string related = "") =>
        new(new Dictionary<string, string> { ["title"] = title, ["related"] = related }, []);

    [Fact]
    public void ReferencesBlockTheMoveUntilRemovedAndRestoreBringsTheBranchBack()
    {
        int about, team, news;
        Guid player;
        using (var scope = services.CreateScope())
        {
            var author = scope.ServiceProvider.GetRequiredService<IPageAuthoring>();
            about = author.CreateDraft(1, "About", "about", "page").PageId!.Value;
            Assert.Equal(ChangeStatus.Success, author.Save(about, 1, Page("About"), true).Status);
            team = author.CreateDraft(about, "Team", "team", "page").PageId!.Value;
            Assert.Equal(ChangeStatus.Success, author.Save(team, 1, Page("Team"), true).Status);
            news = author.CreateDraft(1, "News", "news", "page").PageId!.Value;
            Assert.Equal(ChangeStatus.Success, author.Save(news, 1, Page("News", $"page:{team}"), true).Status);

            var blocked = author.MoveToTrash(about, 2);
            Assert.Equal(ChangeStatus.Invalid, blocked.Status);
            Assert.Contains("News (/news)", blocked.Error);
            // A draft-only reference does not block, because it cannot reach the website.
            Assert.Equal(ChangeStatus.Success, author.Save(news, 2, Page("News"), true).Status);
            Assert.Equal(ChangeStatus.Success, author.Save(news, 3, Page("News", $"page:{team}"), false).Status);

            var settings = scope.ServiceProvider.GetRequiredService<ISettingsStore>();
            Assert.True(settings.TryAppend("site.footer", 0, new Dictionary<string, string> { ["legal"] = $"page:{about}" }));
            Assert.Contains("Settings · Footer", author.MoveToTrash(about, 2).Error);
            Assert.True(settings.TryAppend("site.footer", 1, new Dictionary<string, string>()));

            var records = scope.ServiceProvider.GetRequiredService<IRecordStore>();
            var write = records.Write("players", new(Guid.Empty, "Sam", "sam",
                new Dictionary<string, string> { ["club"] = $"page:{team}" }), true);
            player = write.Id;
            Assert.Contains("Sam (Players)", author.MoveToTrash(about, 2).Error);
            Assert.Equal(ChangeStatus.Success, records.Write("players", new(player, "Sam", "sam",
                new Dictionary<string, string>(), 1), true).Status);

            Assert.Equal(ChangeStatus.Conflict, author.MoveToTrash(about, 1).Status);
            Assert.Equal(ChangeStatus.Success, author.MoveToTrash(about, 2).Status);
        }

        // A restart validates trashed revisions and still starts.
        Initialize();
        using (var scope = services.CreateScope())
        {
            var sp = scope.ServiceProvider;
            var author = sp.GetRequiredService<IPageAuthoring>();
            var entry = Assert.Single(author.Trash());
            Assert.Equal((about, 2), (entry.Page.Id, entry.Count));
            Assert.Equal(["/about", "/about/team"], entry.Paths);
            Assert.Null(sp.GetRequiredService<IPublishedPages>().Get("/about/team"));
            Assert.Equal(ChangeStatus.Invalid, author.CreateDraft(1, "About", "about", "page").Status);
            Assert.Equal(ChangeStatus.NotFound, author.Restore(team).Status);
            Assert.Equal(new PageChange(ChangeStatus.Success, about), author.Restore(about));
            Assert.Empty(author.Trash());
            Assert.Equal("Team", sp.GetRequiredService<IPublishedPages>().Get("/about/team")!.Content.Title);
            Assert.Equal(2, author.GetDraft(team)!.Page.Draft);
        }
    }

    [Fact]
    public void RestoringAChildOfATrashedBranchWaitsForItsParent()
    {
        using var scope = services.CreateScope();
        var author = scope.ServiceProvider.GetRequiredService<IPageAuthoring>();
        var parent = author.CreateDraft(1, "Parent", "parent", "page").PageId!.Value;
        var child = author.CreateDraft(parent, "Child", "child", "page").PageId!.Value;
        Assert.Equal(ChangeStatus.Success, author.MoveToTrash(child, 1).Status);
        Assert.Equal(ChangeStatus.Success, author.MoveToTrash(parent, 1).Status);
        Assert.Equal(2, author.Trash().Count);
        Assert.Contains("parent page first", author.Restore(child).Error);
        Assert.Equal(ChangeStatus.Success, author.Restore(parent).Status);
        Assert.Equal(ChangeStatus.Success, author.Restore(child).Status);
        Assert.Equal(ChangeStatus.Invalid, author.MoveToTrash(1, 1).Status);
    }

    [Fact]
    public void TrashedDescendantsMoveWithTheirBranch()
    {
        using var scope = services.CreateScope();
        var author = scope.ServiceProvider.GetRequiredService<IPageAuthoring>();
        var parent = author.CreateDraft(1, "Parent", "parent", "page").PageId!.Value;
        var child = author.CreateDraft(parent, "Child", "child", "page").PageId!.Value;
        Assert.Equal(ChangeStatus.Success, author.MoveToTrash(child, 1).Status);
        Assert.Equal(ChangeStatus.Success, author.Move(parent, 1, 1, "renamed").Status);
        Assert.Equal(["/renamed/child"], Assert.Single(author.Trash()).Paths);
        Assert.Equal(ChangeStatus.Success, author.Restore(child).Status);
        Assert.Equal("/renamed/child", author.GetDraft(child)!.Page.Path);
        // The old prefix is free for new pages, and a live page there wins over the redirect.
        Assert.Equal(ChangeStatus.Success, author.CreateDraft(1, "Parent again", "parent", "page").Status);
    }
}

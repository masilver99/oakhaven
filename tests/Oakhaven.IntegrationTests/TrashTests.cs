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

    [Fact]
    public void UnpublishTakesTheBranchOfflineAndKeepsDrafts()
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var author = sp.GetRequiredService<IPageAuthoring>();
        var pages = sp.GetRequiredService<IPublishedPages>();
        var about = author.CreateDraft(1, "About", "about", "page").PageId!.Value;
        Assert.Equal(ChangeStatus.Success, author.Save(about, 1, Page("About"), true).Status);
        var team = author.CreateDraft(about, "Team", "team", "page").PageId!.Value;
        Assert.Equal(ChangeStatus.Success, author.Save(team, 1, Page("Team"), true).Status);
        var news = author.CreateDraft(1, "News", "news", "page").PageId!.Value;
        Assert.Equal(ChangeStatus.Success, author.Save(news, 1, Page("News", $"page:{team}"), true).Status);

        Assert.Equal(ChangeStatus.Invalid, author.Unpublish(1, 2).Status);
        Assert.Contains("News (/news)", author.Unpublish(about, 2).Error);
        Assert.Equal(ChangeStatus.Success, author.Save(news, 2, Page("News"), true).Status);
        Assert.Equal(ChangeStatus.Conflict, author.Unpublish(about, 1).Status);
        Assert.Equal(new PageChange(ChangeStatus.Success, about), author.Unpublish(about, 2));

        Assert.Null(pages.Get("/about"));
        Assert.Null(pages.Get("/about/team"));
        Assert.Equal((2, (int?)null), (author.GetDraft(about)!.Page.Draft, author.GetDraft(about)!.Page.Published));
        Assert.Null(author.GetDraft(team)!.Page.Published);
        Assert.Contains("not published", author.Unpublish(about, 2).Error);
        // The child waits for its parent again.
        Assert.Contains("parent first", author.Save(team, 2, Page("Team"), true).Error);
        Assert.Equal(ChangeStatus.Success, author.Save(about, 2, Page("About"), true).Status);
        Assert.Equal("About", pages.Get("/about")!.Content.Title);
    }

    [Fact]
    public void DuplicateCopiesTheDraftBesideTheOriginal()
    {
        using var scope = services.CreateScope();
        var author = scope.ServiceProvider.GetRequiredService<IPageAuthoring>();
        var about = author.CreateDraft(1, "About", "about", "page").PageId!.Value;
        Assert.Equal(ChangeStatus.Success, author.Save(about, 1, Page("About us", "page:1"), true).Status);
        var child = author.CreateDraft(about, "Child", "child", "page").PageId!.Value;

        var first = author.Duplicate(about);
        Assert.Equal(ChangeStatus.Success, first.Status);
        var copy = author.GetDraft(first.PageId!.Value)!;
        Assert.Equal(("/about-copy", 1, (int?)null, (int?)1), (copy.Page.Path, copy.Page.Draft, copy.Page.Published, copy.Page.ParentId));
        Assert.Equal(("About us (copy)", "page:1"), (copy.Content.Title, copy.Content.Value("related")));
        Assert.DoesNotContain(author.Tree(), t => t.Page.ParentId == copy.Page.Id);

        Assert.Equal("/about-copy-2", author.GetDraft(author.Duplicate(about).PageId!.Value)!.Page.Path);
        Assert.Equal("/about/child-copy", author.GetDraft(author.Duplicate(child).PageId!.Value)!.Page.Path);
        Assert.Equal(ChangeStatus.Invalid, author.Duplicate(1).Status);
        Assert.Equal(ChangeStatus.NotFound, author.Duplicate(999).Status);
    }

    [Fact]
    public void DeletingForeverRemovesTheBranchAndItsGrants()
    {
        using var scope = services.CreateScope();
        var staff = scope.ServiceProvider.GetRequiredService<IAccountDirectory<StaffAccount>>();
        Assert.True(staff.Create("admin@example.test", "hash"));
        PurgeAndRedirects(scope.ServiceProvider, staff.Find("admin@example.test")!.Id);
    }

    /// <summary>Runs on every provider: MySQL checks the self-referencing key row by row.</summary>
    internal static void PurgeAndRedirects(IServiceProvider sp, AccountId<StaffAccount> admin)
    {
        static Document Titled(string title) => new(new Dictionary<string, string> { ["title"] = title }, []);
        var author = sp.GetRequiredService<IPageAuthoring>();
        var club = author.CreateDraft(1, "Club", "club", "page").PageId!.Value;
        Assert.Equal(ChangeStatus.Success, author.Save(club, 1, Titled("Club"), true).Status);
        var squad = author.CreateDraft(club, "Squad", "squad", "page").PageId!.Value;
        var keeper = author.CreateDraft(squad, "Keeper", "keeper", "page").PageId!.Value;
        Assert.Equal(ChangeStatus.Success, author.Save(squad, 1, Titled("Squad"), true).Status);
        Assert.Equal(ChangeStatus.Success, author.Move(club, 2, 1, "club-house").Status);

        var redirects = sp.GetRequiredService<RedirectAuthoring>();
        var pages = sp.GetRequiredService<IPublishedPages>();
        Assert.Contains("lowercase", redirects.Add("Old News!", club).Error);
        Assert.Contains("reserved", redirects.Add("/search", club).Error);
        Assert.Contains("published page", redirects.Add("/old-keeper", keeper).Error);
        Assert.Contains("already", redirects.Add("/club-house", club).Error);
        Assert.Contains("already", redirects.Add("/club", club).Error);
        Assert.Equal(ChangeStatus.Success, redirects.Add(" /Old-Club/ ", club).Status);
        Assert.Equal("/club-house/squad?", pages.Redirect("/old-club/squad") + "?");
        Assert.Equal(["/club", "/old-club"], redirects.List().Where(r => r.NodeId == club).Select(r => r.Path));
        Assert.True(redirects.Remove("/old-club"));
        Assert.False(redirects.Remove("/old-club"));
        Assert.Null(pages.Redirect("/old-club"));

        var team = sp.GetRequiredService<IStaffDirectory>();
        var accepted = team.Invite(admin, "scoped-purge@example.test", StaffRole.Editor, new StaffScope([squad, 1], []))!;
        Assert.True(team.Accept(accepted.Id, "hash"));
        var pending = team.Invite(admin, "pending-purge@example.test", StaffRole.Editor, new StaffScope([keeper, 1], []))!;
        var lone = team.Invite(admin, "lone-purge@example.test", StaffRole.Editor, new StaffScope([keeper], []))!;
        var blocker = team.Invite(admin, "blocker-purge@example.test", StaffRole.Editor, new StaffScope([club], []))!;
        Assert.True(team.Accept(blocker.Id, "hash"));

        Assert.Equal(ChangeStatus.Success, author.MoveToTrash(club, author.GetDraft(club)!.Page.Draft).Status);
        Assert.Equal(ChangeStatus.NotFound, author.DeleteForever(squad).Status);
        Assert.Contains("blocker-purge@example.test", author.DeleteForever(club).Error);
        Assert.Single(author.Trash(), t => t.Page.Id == club);
        var blocked = sp.GetRequiredService<IAccountDirectory<StaffAccount>>().Find("blocker-purge@example.test")!;
        Assert.True(team.Change(admin, blocked.Id, StaffRole.Editor, true, new StaffScope([1], [])));
        Assert.Equal(new PageChange(ChangeStatus.Success, club), author.DeleteForever(club));
        Assert.Equal(ChangeStatus.NotFound, author.DeleteForever(club).Status);
        Assert.DoesNotContain(author.Trash(), t => t.Page.Id == club);
        Assert.Null(pages.Redirect("/club/squad"));
        Assert.DoesNotContain(redirects.List(), r => r.NodeId == club);
        var account = sp.GetRequiredService<IAccountDirectory<StaffAccount>>().Find("scoped-purge@example.test")!;
        Assert.Equal([1], team.Current(account.Id, account.Stamp)!.Scope!.Branches);
        Assert.Equal([1], team.Invitations().Single(i => i.Id == pending.Id).Scope!.Branches);
        Assert.DoesNotContain(team.Invitations(), i => i.Id == lone.Id);
        // The addresses are free again, and IDs are never reused, so a stale link cannot reach the new page.
        var again = author.CreateDraft(1, "Club", "club", "page").PageId!.Value;
        Assert.True(again > keeper);
    }
}

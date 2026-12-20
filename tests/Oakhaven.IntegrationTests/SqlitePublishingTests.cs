using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.AspNetCore;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Delivery;
using Oakhaven.Persistence.EntityFrameworkCore;
using Oakhaven.Persistence.Sqlite;

namespace Oakhaven.IntegrationTests;

public sealed class SqlitePublishingTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("oakhaven-sqlite-");
    private readonly ServiceProvider services;

    public SqlitePublishingTests()
    {
        services = new ServiceCollection()
            .AddOakhaven(cms => cms.Page("standard", "Page"))
            .AddOakhavenSqlite(Path.Combine(directory.FullName, "site.db"))
            .BuildServiceProvider(validateScopes: true);
    }

    private static Document Page(string title) => new(new Dictionary<string, string> { ["title"] = title }, []);

    private void Initialize()
    {
        using var scope = services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ISiteInitializer>().Initialize([
            new("/", "standard", Page("Home") with { BannerMode = "custom", Banner = "Live banner" }),
            new("/news", "standard", Page("News"), "/")
        ]);
    }

    [Fact]
    public void StaffUpgradePreservesExistingAdministratorAndStamp()
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SiteDb>();
        db.GetService<IMigrator>().Migrate("MemberVerification");
        var id = Guid.NewGuid();
        var stamp = Guid.NewGuid();
        db.Database.ExecuteSqlInterpolated($"""
            INSERT INTO StaffAccounts (Id, Email, PasswordHash, Stamp, Active)
            VALUES ({id}, 'OWNER@EXAMPLE.TEST', 'hash', {stamp}, 1)
            """);
        db.Database.Migrate();
        var team = scope.ServiceProvider.GetRequiredService<IStaffDirectory>();
        Assert.Equal(StaffRole.Administrator, team.Current(new(id), stamp)?.Role);
    }

    [Fact]
    public void UpgradeFromOriginalMigrationKeepsBothPointersAndHistoricalJson()
    {
        using (var old = services.CreateScope())
        {
            var db = old.ServiceProvider.GetRequiredService<SiteDb>();
            db.GetService<IMigrator>().Migrate("20261219000000_Initial");
            db.Database.ExecuteSqlRaw("""
                INSERT INTO Nodes (Id, ParentId, Path, Type, Draft, Published)
                VALUES (7, NULL, '/', 'standard', 2, 1);
                INSERT INTO Revisions (NodeId, Number, Payload, CreatedUtc) VALUES
                (7, 1, '{{"Fields":{{"title":"Original"}},"Blocks":[],"BannerMode":"custom","Banner":"Live","Title":"Original"}}', '2026-12-19 10:00:00'),
                (7, 2, '{{"Fields":{{"title":"Draft"}},"Blocks":[],"BannerMode":"inherit","Banner":"","Title":"Draft"}}', '2026-12-19 10:01:00');
                """);
        }
        Initialize();
        Initialize();
        using var scope = services.CreateScope();
        var current = scope.ServiceProvider.GetRequiredService<SiteDb>();
        Assert.False(current.Database.HasPendingModelChanges());
        Assert.Empty(current.Database.GetPendingMigrations());
        Assert.Equal(1, current.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM sqlite_master WHERE name = 'IX_Nodes_ParentId'").Single());
        var author = scope.ServiceProvider.GetRequiredService<IPageAuthoring>();
        var page = Assert.Single(author.Tree());
        Assert.Equal(new PageInfo(7, null, "/", "standard", 2, 1), page.Page);
        Assert.Equal("Draft", page.Title);
        var live = scope.ServiceProvider.GetRequiredService<IPublishedPages>().Get("/");
        Assert.Equal("Original", live?.Content.Title);
        Assert.Equal("Live", live?.Banner);
    }

    [Fact]
    public void RouteMigrationPreservesHierarchyAndAllowsMultipleUnroutedItems()
    {
        using (var old = services.CreateScope())
        {
            var db = old.ServiceProvider.GetRequiredService<SiteDb>();
            db.GetService<IMigrator>().Migrate("DefinitionManifest");
            db.Database.ExecuteSqlRaw("""
                INSERT INTO Nodes (Id, ParentId, Path, Type, Draft, Published) VALUES
                    (1, NULL, '/', 'standard', 1, 1), (2, 1, '/news', 'standard', 1, 1);
                INSERT INTO Revisions (NodeId, Number, Payload, CreatedUtc)
                    SELECT Id, 1, '{{"Fields":{{"title":"Legacy"}},"Blocks":[]}}', '2026-12-19 10:00:00' FROM Nodes;
                """);
        }
        using var site = new ServiceCollection().AddOakhaven(cms =>
        {
            cms.Page("standard", "Page");
            cms.Content("notice", "Notice", new Field("message", "Message", "General", Required: true));
            cms.AllowChildren("notice");
        }).AddOakhavenSqlite(Path.Combine(directory.FullName, "site.db")).BuildServiceProvider();
        using var scope = site.CreateScope();
        var sp = scope.ServiceProvider;
        sp.GetRequiredService<ISiteInitializer>().Initialize([]);
        var author = sp.GetRequiredService<IPageAuthoring>();
        var live = sp.GetRequiredService<IPublishedPages>();
        Assert.Equal(1, author.GetDraft(2)!.Page.ParentId);
        Assert.Equal("Legacy", live.Get("/news")!.Content.Title);
        Assert.Equal(ChangeStatus.BadRequest, author.CreateDraft(1, "Alert", "alert", "notice").Status);
        var id = author.CreateDraft(1, "Alert", null, "notice").PageId!.Value;
        Assert.Equal(ChangeStatus.Success, author.CreateDraft(1, "More", null, "notice").Status);
        Assert.Equal(ChangeStatus.BadRequest, author.CreateDraft(id, "Child", null, "notice").Status);
        var draft = author.GetDraft(id)!;
        Assert.Null(draft.Page.Path);
        var content = draft.Content with { Fields = new Dictionary<string, string> { ["message"] = "Hello" } };
        Assert.Equal(ChangeStatus.Success, author.Save(id, 1, content, true).Status);
        Assert.Equal(ChangeStatus.Success, author.Save(id, 2, draft.Content, false).Status);
        Assert.Equal("Hello", sp.GetRequiredService<IPublishedContent>().Get(id, "notice")!.Fields["message"]);
        Assert.Equal(2, live.Get("/")!.Links.Count);
        Assert.Null(live.Get("/alert"));
    }

    [Fact]
    public void MissingPageRegistrationStopsStartupWithoutReseeding()
    {
        Initialize();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SiteDb>();
        db.Database.ExecuteSqlRaw("UPDATE Nodes SET Type = 'legacy' WHERE Id = 2");

        var error = Assert.Throws<InvalidOperationException>(Initialize);
        Assert.Contains("legacy", error.Message);
        var author = scope.ServiceProvider.GetRequiredService<IPageAuthoring>();
        Assert.Equal(2, author.Tree().Count);
        var draft = author.GetDraft(2)!;
        Assert.Equal("legacy", draft.Page.Type);
        Assert.Equal("News", draft.Content.Title);
    }

    [Fact]
    public void SavingAndPreviewingKeepDraftDataOutOfRoutesNavigationAndInheritedLayouts()
    {
        Initialize();
        using var scope = services.CreateScope();
        var author = scope.ServiceProvider.GetRequiredService<IPageAuthoring>();
        var live = scope.ServiceProvider.GetRequiredService<IPublishedPages>();
        var preview = scope.ServiceProvider.GetRequiredService<IPagePreview>();
        var edit = Page("Private title") with { BannerMode = "custom", Banner = "Private banner" };
        Assert.Equal(ChangeStatus.Success, author.Save(1, 1, edit, publish: false).Status);
        Assert.Equal("Private title", author.GetDraft(1)?.Content.Title);
        Assert.Equal("Home", live.Get("/")?.Content.Title);
        Assert.Equal("Home", live.Get("/news")?.Links[0].Title);
        Assert.Equal("Live banner", preview.Build("standard", 1, Page("Working")).Banner);
        Assert.Equal("Live banner", live.Get("/news")?.Banner);
        Assert.Equal(ChangeStatus.Success, author.Save(1, 2, edit, publish: true).Status);
        Assert.Equal("Private banner", live.Get("/news")?.Banner);
        Assert.Equal("Private title", live.Get("/news")?.Links[0].Title);
    }

    [Fact]
    public void CreationReservesOneRouteAndKeepsItPrivateUntilPublication()
    {
        Initialize();
        using var scope = services.CreateScope();
        var author = scope.ServiceProvider.GetRequiredService<IPageAuthoring>();
        var live = scope.ServiceProvider.GetRequiredService<IPublishedPages>();
        var result = author.CreateDraft(1, " Events ", "events", "standard");
        Assert.Equal(ChangeStatus.Success, result.Status);
        Assert.Equal(ChangeStatus.Invalid, author.CreateDraft(1, "Other", "events", "standard").Status);
        Assert.Null(live.Get("/events"));
        Assert.DoesNotContain(live.Get("/")!.Links, link => link.Path == "/events");
        var draft = author.GetDraft(result.PageId!.Value)!;
        Assert.Equal(ChangeStatus.Success, author.Save(draft.Page.Id, draft.Page.Draft, draft.Content, true).Status);
        Assert.Equal("Events", live.Get("/events")?.Content.Title);
        Assert.Equal(3, author.Tree().Count);
    }

    [Fact]
    public async Task TwoPublishersWithTheSameRevisionProduceOnlyOneNewRevision()
    {
        Initialize();
        Task<PageChange> Publish(string title) => Task.Run(() =>
        {
            using var scope = services.CreateScope();
            return scope.ServiceProvider.GetRequiredService<IPageAuthoring>().Save(2, 1, Page(title), true);
        });

        var results = await Task.WhenAll(Publish("A"), Publish("B"));
        Assert.Single(results, r => r.Status == ChangeStatus.Success);
        Assert.Single(results, r => r.Status == ChangeStatus.Conflict);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SiteDb>();
        Assert.Equal([1, 2], db.Database.SqlQueryRaw<int>(
            "SELECT Number FROM Revisions WHERE NodeId=2 ORDER BY Number").ToList());
        var title = scope.ServiceProvider.GetRequiredService<IPublishedPages>().Get("/news")?.Content.Title;
        Assert.Equal(results[0].Status == ChangeStatus.Success ? "A" : "B", title);
    }

    [Fact]
    public void IncompatibleDeploymentLeavesManifestAndContentIntact()
    {
        Initialize();
        using var incompatible = new ServiceCollection()
            .AddOakhaven(cms => cms.Page("standard", "Changed", new Field("added", "Added", "Custom", Required: true)))
            .AddOakhavenSqlite(Path.Combine(directory.FullName, "site.db"))
            .BuildServiceProvider();
        using var scope = incompatible.CreateScope();
        var initializer = scope.ServiceProvider.GetRequiredService<ISiteInitializer>();
        Assert.Contains("standard.added", Assert.Throws<InvalidOperationException>(() => initializer.Initialize([])).Message);
        Initialize();
        using var reader = services.CreateScope();
        Assert.Equal("News", reader.ServiceProvider.GetRequiredService<IPublishedPages>().Get("/news")?.Content.Title);
    }

    [Fact]
    public void FailedRevisionInsertRollsBackDraftAndPublishedPointers()
    {
        Initialize();
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SiteDb>();
            db.Database.ExecuteSqlRaw("""
                CREATE TRIGGER RejectRevision BEFORE INSERT ON Revisions
                BEGIN SELECT RAISE(ABORT, 'test failure'); END;
                """);
            var author = scope.ServiceProvider.GetRequiredService<IPageAuthoring>();
            Assert.Throws<DbUpdateException>(() => author.Save(2, 1, Page("Failed"), true));
        }
        using var reader = services.CreateScope();
        var page = reader.ServiceProvider.GetRequiredService<IPageAuthoring>().GetDraft(2)!;
        Assert.Equal(1, page.Page.Draft);
        Assert.Equal(1, page.Page.Published);
        Assert.Equal("News", page.Content.Title);
    }

    public void Dispose()
    {
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SiteDb>();
            SqliteConnection.ClearPool((SqliteConnection)db.Database.GetDbConnection());
        }
        services.Dispose();
        directory.Delete(recursive: true);
    }
}

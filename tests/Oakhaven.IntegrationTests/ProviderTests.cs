using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.AspNetCore;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Delivery;
using Oakhaven.Persistence.EntityFrameworkCore;
using Oakhaven.Persistence.MySql;
using Oakhaven.Persistence.Postgres;
using Oakhaven.Persistence.SqlServer;
using Oakhaven.Persistence.Sqlite;

namespace Oakhaven.IntegrationTests;

public sealed class ProviderTests
{
    private sealed class ServerFactAttribute : FactAttribute
    {
        public ServerFactAttribute(string name)
        {
            if (Environment.GetEnvironmentVariable("OAKHAVEN_REQUIRE_SERVERS") != "1" &&
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OAKHAVEN_TEST_" + name)))
                Skip = $"Set OAKHAVEN_TEST_{name} to run this database trial.";
        }
    }

    [ServerFact("SQLSERVER")]
    public Task SqlServer() => ServerProvider("SqlServer");

    [ServerFact("POSTGRES")]
    public Task Postgres() => ServerProvider("Postgres");

    [ServerFact("MYSQL")]
    public Task MySql() => ServerProvider("MySql");

    private static async Task ServerProvider(string provider)
    {
        var template = Environment.GetEnvironmentVariable("OAKHAVEN_TEST_" + provider.ToUpperInvariant());
        Assert.False(string.IsNullOrWhiteSpace(template), $"Missing {provider} test connection");

        const string placeholder = "Database={database}";
        Assert.Contains(placeholder, template);
        var name = "oak_test_" + Guid.NewGuid().ToString("N");
        var connection = template.Replace(placeholder, "Database=" + name);
        static ServiceCollection Site(string provider, string connection)
        {
            var builder = new ServiceCollection();
            builder.AddOakhaven(cms =>
            {
                cms.Page("page", "Page");
                cms.Collection("players", "Players", [], r => r.Name);
                cms.Settings("identity", "Identity", "edit", [new("name", "Name", "General")],
                    new Dictionary<string, string> { ["name"] = "Default" }, v => v["name"]);
                cms.Position("before", "Above");
                cms.Widget("shared", "Shared", "Widget", [], sourceType: "notice");
                cms.Section("panel", "Panel", "Panel", ["shared"]);
                cms.Content("notice", "Notice", new Field("message", "Message", "General", Required: true));
            }, new Oakhaven.TeamPlanner.TeamPlannerModule("players"));
            switch (provider)
            {
                case "SqlServer": builder.AddOakhavenSqlServer(connection); break;
                case "Postgres": builder.AddOakhavenPostgres(connection); break;
                case "MySql": builder.AddOakhavenMySql(connection); break;
                case "Sqlite": builder.AddOakhavenSqlite(connection); break;
            }
            return builder;
        }
        var builder = Site(provider, connection);
        using var services = builder.BuildServiceProvider(validateScopes: true);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SiteDb>();
        Assert.Equal(name, db.Database.GetDbConnection().Database);
        Assert.False(db.Database.CanConnect());
        try
        {
            db.GetService<IMigrator>().Migrate("Initial");
            var init = scope.ServiceProvider.GetRequiredService<ISiteInitializer>();
            init.Initialize([new("/", "page", Content("Home"))]);
            Assert.Empty(db.Database.GetPendingMigrations());
            Assert.False(db.Database.HasPendingModelChanges());
            var staff = scope.ServiceProvider.GetRequiredService<IAccountDirectory<StaffAccount>>();
            var members = scope.ServiceProvider.GetRequiredService<IAccountDirectory<MemberAccount>>();
            const string email = "same@example.test";
            Assert.True(staff.Create(email, "staff-test-hash"));
            Assert.True(members.Create(email, "member-test-hash"));
            Assert.False(staff.Create(email.ToUpperInvariant(), "replacement"));
            var editor = staff.Find(email)!;
            var team = scope.ServiceProvider.GetRequiredService<IStaffDirectory>();
            Assert.Equal(StaffRole.Administrator, team.Current(editor.Id, editor.Stamp)?.Role);
            Assert.False(staff.Create("extra@example.test", "hash"));
            Assert.False(staff.Suspend(email));
            Assert.False(team.Change(editor.Id, editor.Id, StaffRole.Editor, true, null));
            const string writer = "writer@example.test";
            var first = team.Invite(editor.Id, writer, StaffRole.Administrator)!;
            Assert.True(team.Revoke(editor.Id, first.Id));
            var selected = new StaffScope([1], ["players"]);
            Assert.Null(team.Invite(editor.Id, writer, StaffRole.Administrator, selected));
            var invitation = team.Invite(editor.Id, writer, StaffRole.Editor, selected)!;
            Assert.False(team.Accept(first.Id, "hash"));
            var pendingInvite = Assert.Single(team.Invitations());
            Assert.Equal(invitation.Id, pendingInvite.Id);
            Assert.Equal(selected.Branches, pendingInvite.Scope!.Branches);
            Assert.True(team.Accept(invitation.Id, "hash"));
            Assert.False(team.Accept(invitation.Id, "replay"));
            var invited = staff.Find(writer)!;
            Assert.Equal(StaffRole.Editor, team.Current(invited.Id, invited.Stamp)?.Role);
            Assert.Equal(selected.Collections, team.Current(invited.Id, invited.Stamp)!.Scope!.Collections);
            Assert.True(team.Change(editor.Id, invited.Id, StaffRole.Editor, true, new StaffScope([], ["players"])));
            Assert.Null(team.Current(invited.Id, invited.Stamp));
            invited = staff.Find(writer)!;
            Assert.Empty(team.Current(invited.Id, invited.Stamp)!.Scope!.Branches);
            Assert.False(team.Change(invited.Id, invited.Id, StaffRole.Administrator, true, null));
            Assert.Null(team.Invite(invited.Id, "unauthorized@example.test", StaffRole.Editor));
            Assert.True(team.Change(editor.Id, invited.Id, StaffRole.Administrator, true, null));
            Assert.Null(team.Current(invited.Id, invited.Stamp));
            var stale = team.Invite(invited.Id, "other@example.test", StaffRole.Publisher)!;
            Assert.True(team.Change(editor.Id, invited.Id, StaffRole.Publisher, true, null));
            Assert.False(team.Accept(stale.Id, "hash"));
            Assert.Empty(team.Invitations());
            var security = scope.ServiceProvider.GetRequiredService<IStaffSecurity>();
            var writerAccount = staff.Find(writer)!;
            var writerId = writerAccount.Id.Value;
            var stamp = security.Verify(writerId, writerAccount.Stamp, null, "protected", true, false)!.Value;
            Assert.Null(security.Read(writerId, writerAccount.Stamp));
            var factor = security.Read(writerId, stamp)!;
            Assert.Equal("protected", factor.ProtectedData);
            Assert.Equal(stamp, security.Verify(writerId, stamp, factor.Version, "updated", false, true));
            Assert.Null(security.Verify(writerId, stamp, factor.Version, "replay", false, true));
            Assert.True(security.ResetPassword(writerId, stamp, "new-hash"));
            Assert.False(security.ResetPassword(writerId, stamp, "replay"));
            Assert.Equal("updated", security.Read(writerId, staff.Find(writer)!.Stamp)!.ProtectedData);
            var latestEvent = security.History(null).First();
            Assert.Equal("Staff password reset", latestEvent.Action);
            Assert.Equal("Backup code sign-in", security.History(latestEvent.Id).First().Action);
            var member = members.Find(email)!;
            Assert.NotEqual(editor.Id.Value, member.Id.Value);
            Assert.True(members.IsActive(member.Id, member.Stamp));
            Assert.False(staff.IsActive(editor.Id, member.Stamp));
            Assert.True(members.Suspend(email));
            Assert.False(members.IsActive(member.Id, member.Stamp));
            Assert.True(staff.IsActive(editor.Id, editor.Stamp));

            var enrollment = scope.ServiceProvider.GetRequiredService<IMemberEnrollment>();
            Assert.Null(enrollment.Request(email)); // Suspended accounts cannot self-reactivate.
            const string applicant = "new@example.test";
            var pending = enrollment.Request(applicant)!.Value;
            Assert.False(members.Find(applicant)!.Active);
            Assert.True(enrollment.IsPending(pending));
            Assert.Null(enrollment.Request(applicant));
            Assert.True(enrollment.Activate(pending, "test-hash"));
            Assert.False(enrollment.Activate(pending, "replacement"));
            Assert.Equal("test-hash", members.Find(applicant)!.PasswordHash);
            Assert.Null(staff.Find(applicant));
            Assert.Null(enrollment.Request(applicant));

            var recordWriter = scope.ServiceProvider.GetRequiredService<RecordAuthoring>();
            var records = scope.ServiceProvider.GetRequiredService<IPublishedRecords>();
            var player = new CollectionRecord(Guid.Empty, "Maya", "maya", new Dictionary<string, string>());
            var saved = recordWriter.Save("players", player, true);
            Assert.Equal(ChangeStatus.Success, saved.Status);
            Assert.Equal(saved.Id, records.BySlug("players", "maya")!.Id);
            var renamed = player with { Id = saved.Id, Version = 1, Slug = "maya-ortiz" };
            Assert.Equal(ChangeStatus.Success, recordWriter.Save("players", renamed, false).Status);
            Assert.Null(records.BySlug("players", "maya-ortiz"));
            Assert.Equal(ChangeStatus.Conflict, recordWriter.Save("players", renamed, true).Status);
            Assert.Equal(ChangeStatus.Success, recordWriter.Save("players", renamed with { Version = 2 }, true).Status);
            Assert.Equal("maya-ortiz", records.BySlug("players", "maya")!.Slug);
            Assert.Equal(ChangeStatus.Invalid, recordWriter.Save("players", player, true).Status);
            Assert.Equal(saved.Id, Assert.Single(records.List("players", 0, 10)).Id);
            var settings = scope.ServiceProvider.GetRequiredService<SiteSettings>();
            Assert.Equal("Default", settings.Get<string>("identity"));
            var overrides = new Dictionary<string, string> { ["name"] = "Club ⚽" };
            Assert.Equal(ChangeStatus.Success, settings.Save("identity", 0, overrides).Status);
            Assert.Equal(ChangeStatus.Conflict, settings.Save("identity", 0, overrides).Status);
            Assert.Equal("Club ⚽", settings.Get<string>("identity"));
            var author = scope.ServiceProvider.GetRequiredService<IPageAuthoring>();
            var reader = scope.ServiceProvider.GetRequiredService<IPublishedPages>();
            var id = author.CreateDraft(1, "Café ⚽", "news", "page").PageId!.Value;
            Assert.Null(reader.Get("/news"));
            Assert.Equal(ChangeStatus.Invalid, author.CreateDraft(1, "Other", "news", "page").Status);
            Assert.Equal("Café ⚽", author.GetDraft(id)!.Content.Title);
            Assert.Equal(ChangeStatus.Success, author.Save(id, 1, Content("Live"), true).Status);
            Assert.Equal(ChangeStatus.Success, author.Save(id, 2, Content("Private"), false).Status);
            init.Initialize([]);
            Assert.Equal("Live", reader.Get("/NEWS")!.Content.Title);
            Assert.Equal("Live", reader.Get("/")!.Links.Last().Title);
            Assert.Equal("Private", author.GetDraft(id)!.Content.Title);
            Assert.Equal(ChangeStatus.Invalid, author.CreateDraft(1, "Too long", new string('x', 255), "page").Status);
            var child = author.CreateDraft(id, "Child", "child", "page").PageId!.Value;
            Assert.Equal(ChangeStatus.Success, author.Save(child, 1, Content("Child"), true).Status);
            Assert.Equal("Child", reader.Get("/news/child")!.Content.Title);
            Assert.DoesNotContain(reader.Get("/")!.Links, link => link.Path == "/news/child");
            Assert.Equal(["/", "/news", "/news/child"], author.Tree().Select(x => x.Page.Path));
            var shared = scope.ServiceProvider.GetRequiredService<IPublishedContent>();
            var note = author.CreateDraft(1, "Notice", null, "notice").PageId!.Value;
            Assert.Equal(ChangeStatus.Success, author.CreateDraft(1, "Second", null, "notice").Status);
            Assert.Null(shared.Get(note, "notice"));
            var draft = author.GetDraft(note)!;
            Assert.Null(draft.Page.Path);
            var panel = new SectionInstance(Guid.NewGuid(), "panel", 1, "before", "Label",
                [new(Guid.NewGuid(), "shared", 1, new Dictionary<string, string>(), note)]);
            var layout = Content("Home") with { Sections = [panel] };
            Assert.Equal(ChangeStatus.Invalid, author.Save(1, 1, layout, true).Status);
            Assert.Equal(ChangeStatus.Success, author.Save(1, 1, layout, false).Status);
            Assert.Empty(reader.Get("/")!.Sections);
            var release = draft.Content with { Fields = new Dictionary<string, string> { ["message"] = "Live" } };
            Assert.Equal(ChangeStatus.Success, author.Save(note, 1, release, true).Status);
            Assert.Equal(ChangeStatus.Success, author.Save(note, 2, draft.Content, false).Status);
            Assert.Equal("Live", shared.Get(note, "notice")!.Fields["message"]);
            Assert.Equal(ChangeStatus.Success, author.Save(1, 2, layout, true).Status);
            init.Initialize([]);
            var home = reader.Get("/")!;
            Assert.Equal(panel.Id, Assert.Single(home.Content.Sections!).Id);
            var rendered = Assert.Single(Assert.Single(home.At("before")).Widgets);
            Assert.Equal("Live", Assert.IsType<WidgetData>(rendered.Model).Source!["message"]);
            Assert.Empty(reader.Get("/news")!.Sections);
            Assert.Null(shared.Get(note, "page"));
            Assert.Null(scope.ServiceProvider.GetRequiredService<IPublishedPageStore>().ById(note));
            Assert.Equal(2, reader.Get("/")!.Links.Count);

            var branch = Content("Pending title") with { Sections = [panel with { Descendants = true }] };
            var preview = scope.ServiceProvider.GetRequiredService<IPagePreview>();
            Assert.Equal(["/news", "/news/child"], preview.Affected(1, branch, "/"));
            Assert.Equal(ChangeStatus.Success, author.PublishLayout(1, 3, branch).Status);
            Assert.Equal(ChangeStatus.Conflict, author.PublishLayout(1, 3, branch).Status);
            Assert.Equal("Pending title", author.GetDraft(1)!.Content.Title);
            Assert.Equal("Home", reader.Get("/")!.Content.Title);
            Assert.Single(reader.Get("/news/child")!.Sections);

            Task<PageChange> Publish(string title) => Task.Run(() =>
            {
                using var writer = services.CreateScope();
                return writer.ServiceProvider.GetRequiredService<IPageAuthoring>().Save(id, 3, Content(title), true);
            });
            var results = await Task.WhenAll(Publish("A"), Publish("B"));
            Assert.Single(results, r => r.Status == ChangeStatus.Success);
            Assert.Single(results, r => r.Status == ChangeStatus.Conflict);
            Assert.Equal(results[0].Status == ChangeStatus.Success ? "A" : "B", reader.Get("/news")!.Content.Title);

            Task<PageChange> Create() => Task.Run(() =>
            {
                using var writer = services.CreateScope();
                return writer.ServiceProvider.GetRequiredService<IPageAuthoring>().CreateDraft(1, "Race", "race", "page");
            });
            var creates = await Task.WhenAll(Create(), Create());
            Assert.Single(creates, r => r.Status == ChangeStatus.Success);
            Assert.Single(creates, r => r.Status == ChangeStatus.Invalid);

            using (var membership = services.CreateScope())
                MembershipTests.Verify(membership.ServiceProvider);
            using (var purge = services.CreateScope())
                TrashTests.PurgeAndRedirects(purge.ServiceProvider, staff.Find(email)!.Id);

            // Restore into a second database on the same server, with explicit identity values, then into SQLite.
            var backup = BackupTests.Take(services);
            var copy = Site(provider, template.Replace(placeholder, "Database=" + name + "_copy"))
                .BuildServiceProvider(validateScopes: true);
            try
            {
                await BackupTests.Restore(copy, backup);
                BackupTests.AssertSame(backup, BackupTests.Take(copy));
                BackupTests.ContinuesIds(copy);
            }
            finally
            {
                using (var cleanup = copy.CreateScope())
                    cleanup.ServiceProvider.GetRequiredService<SiteDb>().Database.EnsureDeleted();
                await copy.DisposeAsync();
            }
            var file = Path.Combine(Path.GetTempPath(), name + ".db");
            var local = Site("Sqlite", file).BuildServiceProvider(validateScopes: true);
            try
            {
                await BackupTests.Restore(local, backup);
                BackupTests.AssertSame(backup, BackupTests.Take(local));
                BackupTests.ContinuesIds(local);
            }
            finally
            {
                await local.DisposeAsync();
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                File.Delete(file);
            }
        }
        finally
        {
            db.Database.EnsureDeleted();
        }
    }

    private static Document Content(string title) => new(new Dictionary<string, string> { ["title"] = title }, []);
}

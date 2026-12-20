using Microsoft.Extensions.DependencyInjection;
using Oakhaven.AspNetCore;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Delivery;
using Oakhaven.Persistence.Sqlite;
using Oakhaven.TeamPlanner;

namespace Oakhaven.IntegrationTests;

public sealed class MembershipTests
{
    [Fact]
    public void SqliteMembershipAccessAndPlanner()
    {
        var file = Path.Combine(Path.GetTempPath(), "oak-membership-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            var builder = new ServiceCollection().AddOakhaven(cms =>
            {
                cms.Page("page", "Page");
                cms.Collection("players", "Players", [], r => r.Name);
            }, new TeamPlannerModule("players"));
            builder.AddOakhavenSqlite(file);
            using var services = builder.BuildServiceProvider(validateScopes: true);
            using (var setup = services.CreateScope())
                setup.ServiceProvider.GetRequiredService<ISiteInitializer>().Initialize(
                    [new("/", "page", new(new Dictionary<string, string> { ["title"] = "Home" }, []))]);
            using var scope = services.CreateScope();
            Verify(scope.ServiceProvider);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }

    /// <summary>Runs on every provider after the site and planner schemas have been migrated.</summary>
    internal static void Verify(IServiceProvider sp)
    {
        var accounts = sp.GetRequiredService<IAccountDirectory<MemberAccount>>();
        Assert.True(accounts.Create("coach@example.test", "member-hash"));
        var coach = accounts.Find("coach@example.test")!;
        var directory = sp.GetRequiredService<IMemberDirectory>();
        var actor = new AccountId<StaffAccount>(Guid.NewGuid());

        Assert.Empty(directory.ActiveGroups(coach.Id, coach.Stamp)!);
        Assert.False(directory.SetGrants(actor, coach.Id, [new("staff", null)]));
        Assert.False(directory.SetGrants(actor, coach.Id, [new("coaches", 1)]));
        Assert.True(directory.SetGrants(actor, coach.Id, [new("coaches", null)]));
        Assert.Contains("coaches", directory.ActiveGroups(coach.Id, coach.Stamp)!);
        Assert.Null(directory.ActiveGroups(coach.Id, Guid.NewGuid()));
        Assert.Equal("coaches", Assert.Single(directory.Search("COACH@", 0, 10)).Grants.Single().Group);

        // Page audiences: every published ancestor rule applies, and a missing child reveals nothing.
        var author = sp.GetRequiredService<IPageAuthoring>();
        var reader = sp.GetRequiredService<IPublishedPages>();
        Document Page(string title, PageAccess? access) =>
            new(new Dictionary<string, string> { ["title"] = title }, [], Access: access);
        Assert.Equal(ChangeStatus.Invalid, author.CreateDraft(1, "Clash", "members", "page").Status);
        var room = author.CreateDraft(1, "Club room", "club-room", "page").PageId!.Value;
        Assert.Equal(ChangeStatus.BadRequest, author.Save(room, 1, Page("Club room", new(["unknown"])), true).Status);
        Assert.Equal(ChangeStatus.Success, author.Save(room, 1, Page("Club room", new([])), true).Status);
        var notes = author.CreateDraft(room, "Notes", "notes", "page").PageId!.Value;
        Assert.Equal(ChangeStatus.Success, author.Save(notes, 1, Page("Notes", new(["coaches"])), true).Status);
        var access = reader.Get("/club-room/notes")!.Access;
        Assert.Equal(2, access.Rules.Count);
        Assert.False(access.Allows(null));
        Assert.False(access.Allows(new HashSet<string>()));
        Assert.True(access.Allows(directory.ActiveGroups(coach.Id, coach.Stamp)));
        Assert.True(reader.AccessFor("/club-room/missing").MembersOnly);
        Assert.True(reader.Get("/")!.Access.IsPublic);
        Assert.True(reader.Get("/")!.Links.Single(l => l.Path == "/club-room").Access.MembersOnly);
        Assert.Equal(ChangeStatus.Success, author.Save(room, 2, Page("Club room", null), true).Status);
        Assert.Single(reader.Get("/club-room/notes")!.Access.Rules);

        // Search reads published revisions only and filters by audience before matching.
        var search = sp.GetRequiredService<ISiteSearch>();
        Assert.Equal(ChangeStatus.Success, author.Save(notes, 2, Page("Notes draft wording", new(["coaches"])), false).Status);
        Assert.Empty(search.Search("notes", null).Items);
        Assert.Empty(search.Search("notes", new HashSet<string>()).Items);
        Assert.Equal("/club-room/notes", Assert.Single(search.Search("NOTES", new HashSet<string> { "coaches" }).Items).Path);
        Assert.Empty(search.Search("wording", new HashSet<string> { "coaches" }).Items);
        // Trash takes the branch off every read path, keeps its paths reserved and restores it intact.
        var roomVersion = author.GetDraft(room)!.Page.Draft;
        Assert.Equal(ChangeStatus.Conflict, author.MoveToTrash(room, roomVersion - 1).Status);
        Assert.Equal(ChangeStatus.Success, author.MoveToTrash(room, roomVersion).Status);
        Assert.Null(reader.Get("/club-room/notes"));
        Assert.DoesNotContain(reader.Get("/")!.Links, l => l.Path.StartsWith("/club-room", StringComparison.Ordinal));
        Assert.Empty(search.Search("notes", new HashSet<string> { "coaches" }).Items);
        Assert.DoesNotContain(author.Tree(), t => t.Page.Id == notes);
        Assert.Equal(ChangeStatus.Invalid, author.CreateDraft(1, "Club room", "club-room", "page").Status);
        Assert.Equal(ChangeStatus.NotFound, author.Save(notes, 2, Page("Notes", new(["coaches"])), true).Status);
        Assert.Equal(["/club-room", "/club-room/notes"], Assert.Single(author.Trash()).Paths);
        Assert.Equal(ChangeStatus.Success, author.Restore(room).Status);
        Assert.Equal("/club-room/notes", Assert.Single(search.Search("NOTES", new HashSet<string> { "coaches" }).Items).Path);

        // Moves rewrite the branch, leave a redirect at the old address and refuse cycles and reserved paths.
        var noteVersion = author.GetDraft(notes)!.Page.Draft;
        Assert.Contains("inside itself", author.Move(room, author.GetDraft(room)!.Page.Draft, notes).Error);
        Assert.Contains("reserved", author.Move(notes, noteVersion, 1, "members").Error);
        Assert.Contains("already in use", author.Move(notes, noteVersion, 1, "club-room").Error);
        Assert.Equal(ChangeStatus.Success, author.Move(notes, noteVersion, 1, "team-notes").Status);
        Assert.Null(reader.Get("/club-room/notes"));
        Assert.Equal("/team-notes", reader.Redirect("/club-room/notes"));
        Assert.Equal("/team-notes", Assert.Single(search.Search("notes", new HashSet<string> { "coaches" }).Items).Path);
        Assert.Equal(ChangeStatus.Conflict, author.Move(notes, noteVersion - 1, room).Status);
        Assert.Equal(ChangeStatus.Success, author.Move(notes, noteVersion, room, "notes").Status);
        Assert.Null(reader.Redirect("/club-room/notes"));
        Assert.Equal("/club-room/notes", reader.Redirect("/team-notes"));
        Assert.Equal(room, author.GetDraft(notes)!.Page.ParentId);

        var records = sp.GetRequiredService<IRecordStore>();
        Assert.Equal(ChangeStatus.Success, records.Write("players", new(Guid.Empty, "Ana Brooks", "ana-brooks",
            new Dictionary<string, string>()), true).Status);
        Assert.Equal(ChangeStatus.Success, records.Write("players", new(Guid.Empty, "Draft Brooks", "draft-brooks",
            new Dictionary<string, string>()), false).Status);
        // Media: drafts stay private, and published use blocks unpublishing and deletion on every provider.
        var media = sp.GetRequiredService<IMediaLibrary>();
        var photo = new MediaAsset(Guid.NewGuid(), "squad-photo.png", "image/png", 68, new string('a', 64), "Squad ⚽",
            null, false, DateTimeOffset.FromUnixTimeSeconds(1_800_000_000), 1, 1600, 900);
        media.Add(photo);
        Assert.Equal(photo, media.Get(photo.Id));
        var older = photo with { Id = Guid.NewGuid(), FileName = "older.jpg", Width = null, Height = null };
        var leaflet = older with { Id = Guid.NewGuid(), FileName = "leaflet.pdf", ContentType = "application/pdf" };
        media.Add(older);
        media.Add(leaflet);
        Assert.Equal([older.Id], media.Unmeasured(10).Select(m => m.Id));
        media.Measure(older.Id, 640, 480);
        Assert.Empty(media.Unmeasured(10));
        Assert.Equal(older with { Width = 640, Height = 480 }, media.Get(older.Id));
        Assert.Equal(MediaChange.Saved, media.Delete(older.Id, 1));
        Assert.Equal(MediaChange.Saved, media.Delete(leaflet.Id, 1));
        Assert.Equal(MediaChange.Stale, media.Update(photo.Id, 9, "x", null, true));
        Assert.Equal(MediaChange.Saved, media.Update(photo.Id, 1, "Squad ⚽", new(["coaches"]), true));
        Assert.Equal((true, 2), (media.Get(photo.Id)!.Published, media.Get(photo.Id)!.Version));
        Assert.False(media.Get(photo.Id)!.Access.Allows(new HashSet<string>()));
        var holder = records.Write("players", new(Guid.Empty, "Photo Holder", "photo-holder",
            new Dictionary<string, string> { ["photo"] = photo.Id.ToString() }), true);
        Assert.Equal(["Photo Holder"], media.UsedBy(photo.Id));
        Assert.Equal(MediaChange.InUse, media.Update(photo.Id, 2, "Squad", null, false));
        Assert.Equal(MediaChange.InUse, media.Delete(photo.Id, 2));
        Assert.Equal(ChangeStatus.Success, records.Write("players", new(holder.Id, "Photo Holder", "photo-holder",
            new Dictionary<string, string>(), 1), true).Status);
        Assert.Empty(media.UsedBy(photo.Id));
        Assert.Equal(MediaChange.Saved, media.Delete(photo.Id, 2));
        Assert.Null(media.Get(photo.Id));

        var published = sp.GetRequiredService<IPublishedRecords>();
        Assert.Equal("Ana Brooks", Assert.Single(published.Search("players", ["brooks"], 10)).Name);
        Assert.Single(published.Search("players", ["BROOKS", "ana"], 10));
        Assert.Empty(published.Search("players", ["brooks", "draft"], 10));
        Assert.Empty(published.Search("players", ["100%_"], 10));

        // Team Planner: assignments decide which practices a coach may see or change.
        var planner = sp.GetRequiredService<PlannerStore>();
        var u12 = planner.CreateTeam("Under 12s")!.Value;
        Assert.Null(planner.CreateTeam("Under 12s"));
        var u14 = planner.CreateTeam("Under 14s ⚽")!.Value;
        Guid player = Guid.NewGuid(), rival = Guid.NewGuid(), member = coach.Id.Value;
        Assert.True(planner.Assign(u12, [member], [player]));
        Assert.True(planner.Assign(u14, [rival], [player]));
        var day = new DateOnly(2030, 3, 1);
        Assert.Null(planner.Schedule(member, u14, day, null, "Not my team"));
        var practice = planner.Schedule(member, u12, day, new TimeOnly(18, 30), "Passing ⚽")!.Value;
        var other = planner.Schedule(rival, u14, day, null, "Rival")!.Value;
        Assert.True(planner.Mark(member, practice, player, Attendance.In));
        Assert.False(planner.Mark(member, other, player, Attendance.In));
        Assert.False(planner.Mark(member, practice, Guid.NewGuid(), Attendance.In));
        Assert.Equal(Attendance.In, planner.AttendanceFor(practice)[player]);
        Assert.True(planner.Mark(member, practice, player, Attendance.Out));
        var row = planner.Report().Single(r => r.Practice.Id == practice);
        Assert.Equal((0, 1, "Under 12s"), (row.In, row.Out, row.Team));
        Assert.Equal(new TimeOnly(18, 30), planner.Find(practice)!.Time);
        Assert.Equal("Passing ⚽", planner.Practices(u12).Single().Focus);
        Assert.Equal([u12], planner.CoachedBy(member).Select(t => t.Id));
        Assert.True(planner.Mark(member, practice, player, null));
        Assert.Empty(planner.AttendanceFor(practice));

        // Suspension ends sessions; reactivation restores the verified account, with its grants intact.
        Assert.True(directory.SetActive(actor, coach.Id, false));
        Assert.Null(directory.ActiveGroups(coach.Id, coach.Stamp));
        Assert.False(directory.SetActive(actor, coach.Id, false));
        Assert.True(directory.SetActive(actor, coach.Id, true));
        var restored = accounts.Find("coach@example.test")!;
        Assert.Contains("coaches", directory.ActiveGroups(restored.Id, restored.Stamp)!);
        Assert.Equal(MemberStatus.Active, directory.Get(coach.Id)!.Status);

        // A password reset needs the current stamp, so each link works once and older sessions end.
        var enrollment = sp.GetRequiredService<IMemberEnrollment>();
        Assert.False(enrollment.ResetPassword(restored.Id, Guid.NewGuid(), "reset-hash"));
        Assert.True(enrollment.ResetPassword(restored.Id, restored.Stamp, "reset-hash"));
        Assert.False(enrollment.ResetPassword(restored.Id, restored.Stamp, "again-hash"));
        var reset = accounts.Find("coach@example.test")!;
        Assert.Equal("reset-hash", reset.PasswordHash);
        Assert.Null(directory.ActiveGroups(restored.Id, restored.Stamp));
        Assert.True(directory.SetActive(actor, coach.Id, false));
        Assert.False(enrollment.ResetPassword(reset.Id, accounts.Find("coach@example.test")!.Stamp, "suspended-hash"));
    }
}

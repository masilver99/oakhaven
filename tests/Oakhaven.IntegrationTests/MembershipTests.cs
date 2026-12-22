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
        var shot = photo with { Id = Guid.NewGuid(), CameraMake = "Canon", CameraModel = "EOS R6",
            Captured = "2026-05-19 23:59:59", CaptureOffset = "-04:00", OriginalName = "Summer ⚽.PNG" };
        media.Add(shot);
        var captureDay = new DateOnly(2026, 5, 19);
        foreach (var literal in new[] { "%", "_", "[" })
            Assert.Empty(media.Browse(new(Search: literal), 0, 10).Items);
        Assert.Equal(shot, Assert.Single(media.Browse(new(Search: "summer", Camera: "eos", TakenFrom: captureDay,
            TakenTo: captureDay, UploadedFrom: DateOnly.FromDateTime(shot.Created.UtcDateTime)), 0, 1).Items));
        Assert.Empty(media.Browse(new(TakenFrom: captureDay.AddDays(1)), 0, 1).Items);
        media.Add(photo);
        foreach (var direction in new[] { true, false })
            Assert.Equal(shot.Id, media.Browse(new(Sort: "Captured", Ascending: direction), 0, 2).Items.First().Id);
        Assert.Equal(MediaChange.Saved, media.Delete(shot.Id, 1));
        Assert.Equal(photo, media.Get(photo.Id));
        var older = photo with { Id = Guid.NewGuid(), FileName = "older.gif", ContentType = "image/gif", Animated = true };
        var leaflet = older with { Id = Guid.NewGuid(), FileName = "leaflet.pdf", ContentType = "application/pdf",
            Width = null, Height = null, Animated = false };
        media.Add(older);
        media.Add(leaflet);
        Assert.Equal(older, media.Get(older.Id));
        Assert.Equal(leaflet, media.Get(leaflet.Id));
        Assert.Equal(3, media.Browse(new(Sort: "Width", Ascending: true), 1, 1).Total);
        Assert.Equal(leaflet, media.Browse(new(Sort: "Width", Ascending: true), 0, 3).Items.Last());
        Assert.Equal(older, Assert.Single(media.Browse(new(Motion: "Animated"), 0, 10).Items));
        Assert.Equal(2, media.Browse(new(Shape: "Landscape", MinWidth: 1500, MaxHeight: 900), 0, 10).Total);
        Assert.Equal(MediaChange.Saved, media.Update(older.Id, 1, "", null, false, new("Final match", "Players at dusk")));
        Assert.Equal(older.Id, Assert.Single(media.Browse(new(Search: "DUSK", MissingAlt: true), 0, 1).Items).Id);
        foreach (var direction in new[] { true, false })
            Assert.Equal(older.Id, media.Browse(new(Sort: "Title", Ascending: direction), 0, 3).Items.First().Id);
        Assert.Equal(1, media.Browse(new(Search: "final", Audience: "Public", Status: "Draft"), 0, 10).Total);
        Assert.Equal(MediaChange.Saved, media.Delete(older.Id, 2));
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

        var rootFolder = media.SaveFolder(null, 0, null, "Photos").Id!.Value;
        var nested = media.SaveFolder(null, 0, rootFolder, "Matches").Id!.Value;
        Assert.NotNull(media.SaveFolder(null, 0, null, " photos ").Error);
        Assert.NotNull(media.SaveFolder(rootFolder, 1, nested, "Photos").Error);
        Assert.NotNull(media.DeleteFolder(rootFolder, 1).Error);
        Assert.Null(media.SaveFolder(nested, 1, rootFolder, "Finals").Error);
        Assert.NotNull(media.SaveFolder(nested, 1, null, "Old").Error);
        var banner = photo with { Id = Guid.NewGuid(), Title = "Banner", Description = "At sunset", Published = true, Audience = new(["coaches"]) };
        media.Add(banner);
        Assert.Equal(MediaChange.Saved, media.Update(banner.Id, 1, banner.Alt, banner.Audience, true,
            placement: new(nested, " Summer, Final, SUMMER ")));
        Assert.Equal(banner.Url, media.Get(banner.Id)!.Url);
        Assert.Equal("Banner", media.Get(banner.Id)!.Title);
        Assert.Equal("At sunset", media.Get(banner.Id)!.Description);
        Assert.Equal(1, media.Browse(new(Search: "sunset"), 0, 10).Total);
        Assert.Equal("coaches", Assert.Single(media.Get(banner.Id)!.Audience!.Groups));
        Assert.Equal(new[] { "Final", "Summer" }, media.TagsFor([banner.Id])[banner.Id]);
        Assert.Empty(media.Browse(new(Folder: rootFolder), 0, 10).Items);
        Assert.Equal(1, media.Browse(new(Folder: rootFolder, Recursive: true, ImagesOnly: true,
            Tags: "summer,Final", TagMode: "All"), 0, 10).Total);
        Assert.Equal(1, media.Browse(new(Search: "Summ", Tags: "summer,unknown"), 0, 10).Total);
        Assert.Equal(0, media.Browse(new(Tags: "summer,unknown", TagMode: "All"), 0, 10).Total);
        Assert.NotNull(media.DeleteFolder(nested, 2).Error);
        Assert.Equal(MediaChange.Stale, media.Update(banner.Id, 1, "", null, false, placement: new(null, "")));
        Assert.Equal(MediaChange.Saved, media.Update(banner.Id, 2, banner.Alt, banner.Audience, true,
            placement: new(null, "")));
        Assert.Equal(1, media.Browse(new(Folder: Guid.Empty, TagMode: "Untagged"), 0, 10).Total);
        Assert.Null(media.DeleteFolder(nested, 2).Error);
        Assert.Null(media.DeleteFolder(rootFolder, 1).Error);
        Assert.Equal(MediaChange.Saved, media.Delete(banner.Id, 3));
        Assert.Null(media.Get(banner.Id));
        Assert.Equal("Banner", media.GetTrashed(banner.Id)!.Title);
        Assert.Equal(MediaChange.Stale, media.Restore(banner.Id, 3));
        Assert.Equal(MediaChange.Saved, media.Restore(banner.Id, 4));
        Assert.False(media.Get(banner.Id)!.Published);
        Assert.Equal("coaches", Assert.Single(media.Get(banner.Id)!.Audience!.Groups));
        Assert.Equal(MediaChange.NotFound, media.Purge(banner.Id, 5));
        Assert.Equal(MediaChange.Saved, media.Delete(banner.Id, 5));

        // A folder holding only trashed files can go. Its files keep their history and restore to Unfiled.
        var archive = media.SaveFolder(null, 0, null, "Archive").Id!.Value;
        var poster = photo with { Id = Guid.NewGuid(), Title = "Poster", Published = false };
        media.Add(poster);
        Assert.Equal(MediaChange.Saved, media.Update(poster.Id, 1, poster.Alt, null, false, placement: new(archive, "Old")));
        Assert.Equal(MediaChange.Saved, media.Delete(poster.Id, 2));
        Assert.Null(media.DeleteFolder(archive, 1).Error);
        var orphan = media.GetTrashed(poster.Id)!;
        Assert.Null(orphan.FolderId);
        Assert.Equal(4, orphan.Version);
        Assert.Equal(MediaChange.Saved, media.Restore(poster.Id, 4));
        Assert.Equal("Old", Assert.Single(media.TagsFor([poster.Id])[poster.Id]));
        Assert.Equal(1, media.Browse(new(Folder: Guid.Empty, Search: "Poster"), 0, 10).Total);
        Assert.Equal(MediaChange.Saved, media.Delete(poster.Id, 5));

        // Conversion adds a separate draft that copies placement and text from the source, never its publication.
        var harbor = photo with { Id = Guid.NewGuid(), FileName = "harbor.png", Title = "Harbor", Published = true, Audience = new(["coaches"]) };
        media.Add(harbor);
        var dock = media.SaveFolder(null, 0, null, "Dock").Id!.Value;
        Assert.Equal(MediaChange.Saved, media.Update(harbor.Id, 1, "Boats at dusk", harbor.Audience, true, placement: new(dock, "Sea, Boats")));
        // The focus point is a new version of the asset; out-of-range, stale and animated requests change nothing.
        Assert.Null(media.Get(harbor.Id)!.Focus);
        Assert.Equal(MediaChange.Stale, media.SetFocus(harbor.Id, 1, new(4000, 7000)));
        Assert.Equal(MediaChange.InvalidPlacement, media.SetFocus(harbor.Id, 2, new(10001, 0)));
        Assert.Equal(MediaChange.Saved, media.SetFocus(harbor.Id, 2, new(4000, 7000)));
        Assert.Equal(MediaChange.Saved, media.SetFocus(harbor.Id, 3, null));
        Assert.Null(media.Get(harbor.Id)!.Focus);
        Assert.Equal(MediaChange.Saved, media.SetFocus(harbor.Id, 4, new(4000, 7000)));
        Assert.Equal((new MediaFocus(4000, 7000), 5), (media.Get(harbor.Id)!.Focus!.Value, media.Get(harbor.Id)!.Version));
        Assert.Equal(MediaChange.NotFound, media.SetFocus(Guid.NewGuid(), 1, null));
        var reel = photo with { Id = Guid.NewGuid(), FileName = "reel.gif", ContentType = "image/gif", Animated = true };
        media.Add(reel);
        Assert.Equal(MediaChange.InvalidPlacement, media.SetFocus(reel.Id, 1, new(1, 1)));
        Assert.Equal(MediaChange.Saved, media.Delete(reel.Id, 1));
        var output = new MediaConversion(Guid.NewGuid(), "harbor.webp", "image/webp", 10, new string('a', 64), 700, 350,
            "libwebp 1.6.0 · Lossless · effort 95 · method 6");
        Assert.Equal(MediaChange.Stale, media.AddConversion(harbor.Id, 2, output).Status);
        var made = media.AddConversion(harbor.Id, 5, output);
        Assert.Equal((MediaChange.Saved, (Guid?)output.Id, false), (made.Status, made.Id, made.Existing));
        var converted = media.Get(output.Id)!;
        Assert.False(converted.Published);
        Assert.Equal((harbor.Id, output.Settings), (converted.SourceId!.Value, converted.Conversion));
        Assert.Equal((dock, "Boats at dusk", "Harbor", "image/webp", 700), (converted.FolderId!.Value, converted.Alt, converted.Title, converted.ContentType, converted.Width!.Value));
        Assert.Equal("coaches", Assert.Single(converted.Audience!.Groups));
        Assert.Equal(new MediaFocus(4000, 7000), converted.Focus);
        Assert.Equal(new[] { "Boats", "Sea" }, media.TagsFor([output.Id])[output.Id]);
        Assert.True(media.Get(harbor.Id)!.Published);
        Assert.Equal(output.Id, media.FindConversion(harbor.Id, output.Settings));
        Assert.Null(media.FindConversion(harbor.Id, "libwebp 1.6.0 · Photo · quality 90 · method 6"));
        var retried = media.AddConversion(harbor.Id, 5, output with { Id = Guid.NewGuid() });
        Assert.Equal(((Guid?)output.Id, true), (retried.Id, retried.Existing));
        Assert.Equal(1, media.Browse(new(Converted: true), 0, 10).Total);
        Assert.Equal(1, media.Browse(new(Search: "harbor.webp"), 0, 10).Total);
        Assert.Equal(MediaChange.Saved, media.Delete(harbor.Id, 5));
        Assert.Equal(MediaChange.NotFound, media.AddConversion(harbor.Id, 6, output with { Id = Guid.NewGuid(), Settings = "other" }).Status);
        // The draft keeps its record of the source after the source goes to Trash.
        Assert.Equal(harbor.Id, media.Get(output.Id)!.SourceId);
        Assert.Equal(MediaChange.Saved, media.Delete(output.Id, 1));
        Assert.Null(media.DeleteFolder(dock, 1).Error);

        // These synthetic rows have no backing originals. Remove them before backup trials.
        foreach (var removed in media.Browse(new(Trash: true), 0, 10).Items)
        {
            Assert.Equal(MediaChange.Saved, media.Purge(removed.Id, removed.Version));
            Assert.Contains(removed.Id, media.PendingCleanup());
            media.CleanupCompleted(removed.Id);
        }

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

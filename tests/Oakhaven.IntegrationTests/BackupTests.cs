using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.AspNetCore;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Delivery;
using Oakhaven.Persistence.EntityFrameworkCore;
using Oakhaven.Persistence.Sqlite;
using Oakhaven.TeamPlanner;

namespace Oakhaven.IntegrationTests;

internal sealed class MemoryMediaFiles : IMediaFiles
{
    public ConcurrentDictionary<Guid, byte[]> Files { get; } = new();

    public async Task SaveAsync(Guid id, Stream content, CancellationToken cancellationToken)
    {
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        Files[id] = copy.ToArray();
    }

    public Stream? Open(Guid id) => Files.TryGetValue(id, out var bytes) ? new MemoryStream(bytes, false) : null;
    public void Delete(Guid id) => Files.TryRemove(id, out _);
}

public sealed class BackupTests : IDisposable
{
    private readonly List<string> files = [];

    private ServiceProvider Site(MemoryMediaFiles? media = null)
    {
        var file = Path.Combine(Path.GetTempPath(), "oak-backup-" + Guid.NewGuid().ToString("N") + ".db");
        files.Add(file);
        var builder = new ServiceCollection().AddOakhaven(cms =>
        {
            cms.Page("page", "Page");
            cms.Collection("players", "Players", [], r => r.Name);
        }, new TeamPlannerModule("players"));
        builder.AddOakhavenSqlite(file);
        if (media != null)
            builder.AddSingleton<IMediaFiles>(media);
        return builder.BuildServiceProvider(validateScopes: true);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var file in files)
            File.Delete(file);
    }

    private static Document Page(string title) => new(new Dictionary<string, string> { ["title"] = title }, []);

    [Fact]
    public async Task ABackupRestoresIntoAnEmptySiteAndCarriesOn()
    {
        var media = new MemoryMediaFiles();
        using var source = Site(media);
        using (var scope = source.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ISiteInitializer>().Initialize([new("/", "page", Page("Home"))]);
            MembershipTests.Verify(scope.ServiceProvider);
        }
        using (var scope = source.CreateScope())
        {
            var author = scope.ServiceProvider.GetRequiredService<IPageAuthoring>();
            // After this move the child has a lower id than its parent, so rows cannot load in id order.
            var child = author.CreateDraft(1, "Older", "older", "page").PageId!.Value;
            var parent = author.CreateDraft(1, "Newer", "newer", "page").PageId!.Value;
            Assert.Equal(ChangeStatus.Success, author.Save(parent, 1, Page("Newer ⚽"), true).Status);
            Assert.Equal(ChangeStatus.Success, author.Move(child, 1, parent).Status);
            var gone = author.CreateDraft(1, "Gone", "gone", "page").PageId!.Value;
            Assert.Equal(ChangeStatus.Success, author.MoveToTrash(gone, 1).Status);
            var asset = Guid.NewGuid();
            await media.SaveAsync(asset, new MemoryStream([1, 2, 3]), default);
            var library = scope.ServiceProvider.GetRequiredService<IMediaLibrary>();
            var top = library.SaveFolder(null, 0, null, "Club").Id;
            var logos = library.SaveFolder(null, 0, top, "Logos").Id;
            library.Add(new(asset, "crest.png", "image/png", 3,
                new string('a', 64), "Crest", null, true, DateTimeOffset.UnixEpoch, 1, 64, 32));
            Assert.Equal(MediaChange.Saved, library.Update(asset, 1, "Crest", null, true,
                placement: new(logos, "Brand,Club")));
            Assert.Equal(MediaChange.Saved, library.SetFocus(asset, 2, new(1250, 8750)));
            Assert.Equal(MediaChange.Saved, library.Delete(asset, 3));
        }

        var backup = Take(source);
        var restoredMedia = new MemoryMediaFiles();
        using var target = Site(restoredMedia);
        await Restore(target, backup);
        AssertSame(backup, Take(target));
        Assert.Equal([1, 2, 3], Assert.Single(restoredMedia.Files).Value);
        using (var scope = target.CreateScope())
        {
            var pages = scope.ServiceProvider.GetRequiredService<IPublishedPages>();
            var library = scope.ServiceProvider.GetRequiredService<IMediaLibrary>();
            var club = library.Folders().Single(f => f.Name == "Club");
            var deleted = Assert.Single(library.Browse(new(Trash: true), 0, 10).Items);
            Assert.Null(library.Get(deleted.Id));
            Assert.Equal(MediaChange.Saved, library.Restore(deleted.Id, deleted.Version));
            Assert.False(library.Get(deleted.Id)!.Published);
            Assert.Equal(new MediaFocus(1250, 8750), library.Get(deleted.Id)!.Focus);
            Assert.Equal("crest.png", Assert.Single(library.Browse(new(Folder: club.Id, Recursive: true,
                Tags: "brand,club", TagMode: "All"), 0, 10).Items).FileName);
            Assert.Equal("Newer ⚽", pages.Get("/newer")!.Content.Title);
            Assert.Null(pages.Get("/gone"));
            Assert.Single(scope.ServiceProvider.GetRequiredService<IPageAuthoring>().Trash());
        }
        ContinuesIds(target);

        // A second restore into the same site, or one from another release, is refused before anything changes.
        await Assert.ThrowsAsync<InvalidOperationException>(() => Restore(target, backup));
        using var other = Site(new MemoryMediaFiles());
        await Assert.ThrowsAsync<InvalidDataException>(() => Restore(other, Tamper(backup, manifest =>
            manifest["Migrations"]!["site"]!.AsArray().Add("FromTheFuture"))));
        await Assert.ThrowsAsync<InvalidDataException>(() => Restore(other, Tamper(backup, manifest =>
            manifest["Migrations"]!["site"]!.AsArray().RemoveAt(manifest["Migrations"]!["site"]!.AsArray().Count - 1))));
        await Assert.ThrowsAsync<InvalidDataException>(() => Restore(other, Tamper(backup, manifest =>
            manifest["Format"] = 2)));
        await Restore(other, backup); // The refusals above left the site empty.
    }

    internal static byte[] Take(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            scope.ServiceProvider.GetRequiredService<SiteBackup>().Write(zip);
        return stream.ToArray();
    }

    internal static async Task Restore(IServiceProvider services, byte[] backup)
    {
        using var scope = services.CreateScope();
        using var zip = new ZipArchive(new MemoryStream(backup), ZipArchiveMode.Read);
        await scope.ServiceProvider.GetRequiredService<SiteBackup>().RestoreAsync(zip);
        scope.ServiceProvider.GetRequiredService<ISiteInitializer>().Initialize([]);
    }

    private static byte[] Tamper(byte[] backup, Action<JsonNode> change)
    {
        using var stream = new MemoryStream();
        stream.Write(backup);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry(SiteBackup.ManifestEntry)!;
            JsonNode manifest;
            using (var read = entry.Open())
                manifest = JsonNode.Parse(read)!;
            entry.Delete();
            change(manifest);
            using var write = zip.CreateEntry(SiteBackup.ManifestEntry).Open();
            JsonSerializer.Serialize(write, manifest);
        }
        return stream.ToArray();
    }

    /// <summary>Every table and media file, with rows sorted so backups from different providers compare.</summary>
    private static SortedDictionary<string, string[]> Contents(byte[] backup)
    {
        using var zip = new ZipArchive(new MemoryStream(backup), ZipArchiveMode.Read);
        var contents = new SortedDictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries.Where(e => e.FullName != SiteBackup.ManifestEntry))
        {
            using var stream = entry.Open();
            if (entry.FullName.StartsWith("media/", StringComparison.Ordinal))
            {
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                contents[entry.FullName] = [Convert.ToBase64String(copy.ToArray())];
            }
            else
                contents[entry.FullName] = JsonNode.Parse(stream)!.AsArray().Select(row => row!.ToJsonString())
                    .Order(StringComparer.Ordinal).ToArray();
        }
        return contents;
    }

    internal static void AssertSame(byte[] expected, byte[] actual)
    {
        var before = Contents(expected);
        var after = Contents(actual);
        Assert.Equal(before.Keys, after.Keys);
        Assert.Contains(before, table => table.Key == "site/Nodes.json" && table.Value.Length > 1);
        foreach (var (name, rows) in before)
            Assert.True(rows.SequenceEqual(after[name]), $"{name} changed in the round trip.");
    }

    /// <summary>New rows after a restore get fresh ids, so identity sequences moved past the restored rows.</summary>
    internal static void ContinuesIds(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var author = scope.ServiceProvider.GetRequiredService<IPageAuthoring>();
        var highest = author.Tree().Max(n => n.Page.Id);
        var created = author.CreateDraft(1, "After restore", "after-restore", "page");
        Assert.Equal(ChangeStatus.Success, created.Status);
        Assert.True(created.PageId > highest);
        scope.ServiceProvider.GetRequiredService<IMediaLibrary>().Add(new(Guid.NewGuid(), "after.pdf",
            "application/pdf", 1, new string('b', 64), "", null, false, DateTimeOffset.UnixEpoch, 1));
    }
}

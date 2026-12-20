using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class MediaRow
{
    public Guid Id { get; set; }
    public required string FileName { get; set; }
    public required string ContentType { get; set; }
    public long Length { get; set; }
    public required string Sha256 { get; set; }
    public required string Alt { get; set; }
    /// <summary>JSON PageAccess, or null for everyone.</summary>
    public string? Audience { get; set; }
    public bool Published { get; set; }
    public long CreatedAt { get; set; }
    public int Version { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }

    public static void Configure(ModelBuilder model)
    {
        var media = model.Entity<MediaRow>();
        media.ToTable("MediaAssets");
        media.Property(m => m.FileName).HasMaxLength(100);
        media.Property(m => m.ContentType).HasMaxLength(100);
        media.Property(m => m.Sha256).HasMaxLength(64);
        media.Property(m => m.Alt).HasMaxLength(250);
        media.Property(m => m.Audience).HasMaxLength(2000);
        media.Property(m => m.Version).IsConcurrencyToken();
        media.HasIndex(m => m.CreatedAt);
    }

    public MediaAsset Read() => new(Id, FileName, ContentType, Length, Sha256, Alt,
        Audience is null ? null : JsonSerializer.Deserialize<PageAccess>(Audience), Published,
        DateTimeOffset.FromUnixTimeSeconds(CreatedAt), Version, Width, Height);
}

internal sealed class MediaLibrary(SiteDb db, StaffActor actor) : IMediaLibrary
{
    private DbSet<MediaRow> Rows => db.Set<MediaRow>();

    public IReadOnlyList<MediaAsset> List(int offset, int count) =>
        Rows.AsNoTracking().OrderByDescending(m => m.CreatedAt).ThenBy(m => m.Id).Skip(offset).Take(count)
            .AsEnumerable().Select(m => m.Read()).ToList();

    public MediaAsset? Get(Guid id) => Rows.AsNoTracking().SingleOrDefault(m => m.Id == id)?.Read();

    public void Add(MediaAsset asset)
    {
        Rows.Add(new MediaRow
        {
            Id = asset.Id, FileName = asset.FileName, ContentType = asset.ContentType, Length = asset.Length,
            Sha256 = asset.Sha256, Alt = asset.Alt, Audience = Serialize(asset.Audience), Published = asset.Published,
            CreatedAt = asset.Created.ToUnixTimeSeconds(), Version = 1,
            Width = asset.Width, Height = asset.Height
        });
        if (actor.Id != null) db.Audit(actor.Id, "Media uploaded", $"Media {asset.Id} · {asset.FileName}");
        db.SaveChanges();
    }

    private static string? Serialize(PageAccess? audience) => audience is null ? null : JsonSerializer.Serialize(audience);

    public MediaChange Update(Guid id, int expected, string alt, PageAccess? audience, bool published)
    {
        if (Rows.AsNoTracking().SingleOrDefault(m => m.Id == id) is not { } row) return MediaChange.NotFound;
        if (row.Version != expected) return MediaChange.Stale;
        if (row.Published && !published && UsedBy(id).Count > 0) return MediaChange.InUse;
        using var transaction = db.Database.BeginTransaction();
        var audienceJson = Serialize(audience);
        if (Rows.Where(m => m.Id == id && m.Version == expected).ExecuteUpdate(set => set
                .SetProperty(m => m.Alt, alt).SetProperty(m => m.Audience, audienceJson)
                .SetProperty(m => m.Published, published).SetProperty(m => m.Version, expected + 1)) != 1)
            return MediaChange.Stale;
        if (actor.Id != null)
        {
            var changes = new List<string>();
            if (row.Published != published) changes.Add(published ? "published" : "unpublished");
            if (row.Audience != audienceJson) changes.Add("audience");
            if (row.Alt != alt) changes.Add("alt text");
            db.Audit(actor.Id, "Media updated · " + (changes.Count == 0 ? "no change" : string.Join(", ", changes)), $"Media {id}");
        }
        db.SaveChanges();
        transaction.Commit();
        return MediaChange.Saved;
    }

    public MediaChange Delete(Guid id, int expected)
    {
        if (Rows.AsNoTracking().SingleOrDefault(m => m.Id == id) is not { } row) return MediaChange.NotFound;
        if (row.Version != expected) return MediaChange.Stale;
        if (UsedBy(id).Count > 0) return MediaChange.InUse;
        using var transaction = db.Database.BeginTransaction();
        if (Rows.Where(m => m.Id == id && m.Version == expected).ExecuteDelete() != 1) return MediaChange.Stale;
        if (actor.Id != null) db.Audit(actor.Id, "Media deleted", $"Media {id} · {row.FileName}");
        db.SaveChanges();
        transaction.Commit();
        return MediaChange.Saved;
    }

    public IReadOnlyList<MediaAsset> Unmeasured(int count) =>
        Rows.AsNoTracking().Where(m => m.Width == null && m.ContentType.StartsWith("image/")).OrderBy(m => m.Id)
            .Take(count).AsEnumerable().Select(m => m.Read()).ToList();

    public void Measure(Guid id, int width, int height) =>
        Rows.Where(m => m.Id == id).ExecuteUpdate(set => set.SetProperty(m => m.Width, width).SetProperty(m => m.Height, height));

    public IReadOnlyList<string> UsedBy(Guid id)
    {
        // Asset IDs are random GUIDs, so a text match on the stored JSON finds every field, row and widget using one.
        var key = id.ToString("D");
        var found = new List<string>();
        var pages = (from n in db.Nodes.AsNoTracking()
                     join r in db.Revisions on new { NodeId = n.Id, Number = n.Published }
                         equals new { r.NodeId, Number = (int?)r.Number }
                     where r.Payload.Contains(key)
                     select new { n.Path, n.Type, r.Payload }).ToList();
        foreach (var page in pages)
            found.Add($"{new Revision { Payload = page.Payload }.Read().Title} ({page.Path ?? page.Type})");
        found.AddRange((from head in db.Set<RecordHead>().AsNoTracking()
                        join version in db.Set<RecordVersion>().AsNoTracking()
                            on new { RecordId = head.Id, Number = head.Published }
                            equals new { version.RecordId, Number = (int?)version.Number }
                        where version.Payload.Contains(key)
                        select version.Name).ToList());
        var settings = db.Set<SettingRevision>().AsNoTracking()
            .Where(s => s.Version == db.Set<SettingRevision>().Where(o => o.GroupKey == s.GroupKey).Max(o => o.Version) &&
                        s.Overrides.Contains(key))
            .Select(s => s.GroupKey).ToList();
        found.AddRange(settings.Select(group => $"Settings · {group}"));
        return found;
    }
}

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
    public string? OriginalName { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? CameraMake { get; set; }
    public string? CameraModel { get; set; }
    // ISO local wall time. A camera need not record a time zone.
    public string? Captured { get; set; }
    public string? CaptureOffset { get; set; }
    // Derived from bounded fields. Keep room for Unicode normalization and case expansion.
    public required string SearchText { get; set; }
    public required string CameraText { get; set; }
    public long? TrashedAt { get; set; }
    public Guid? TrashedBy { get; set; }
    public Guid? FolderId { get; set; }
    public bool Animated { get; set; }
    // The image this file was converted from, kept without a foreign key, and the encoder settings used.
    public Guid? SourceId { get; set; }
    public string? Conversion { get; set; }
    // Hundredths of a percent of the displayed width and height. Both are set or neither.
    public int? FocusX { get; set; }
    public int? FocusY { get; set; }

    public static void Configure(ModelBuilder model)
    {
        var media = model.Entity<MediaRow>();
        MediaOrganization.Configure(model);
        media.ToTable("MediaAssets");
        media.HasQueryFilter(m => m.TrashedAt == null);
        media.HasIndex(m => m.TrashedAt);
        model.Entity<MediaCleanup>().ToTable("MediaCleanup");
        media.Property(m => m.FileName).HasMaxLength(100);
        media.Property(m => m.ContentType).HasMaxLength(100);
        media.Property(m => m.Sha256).HasMaxLength(64);
        media.Property(m => m.Alt).HasMaxLength(250);
        media.Property(m => m.Audience).HasMaxLength(2000);
        media.Property(m => m.Version).IsConcurrencyToken();
        media.Property(m => m.Title).HasMaxLength(200);
        media.Property(m => m.Description).HasMaxLength(2000);
        media.Property(m => m.OriginalName).HasMaxLength(255);
        media.Property(m => m.CameraMake).HasMaxLength(150);
        media.Property(m => m.CameraModel).HasMaxLength(150);
        media.Property(m => m.CaptureOffset).HasMaxLength(6);
        media.Property(m => m.CameraText).HasMaxLength(640);
        media.Property(m => m.Captured).HasMaxLength(19);
        media.HasIndex(m => m.Captured);
        media.HasIndex(m => m.CreatedAt);
        media.HasIndex(m => m.SourceId);
        media.Property(m => m.Conversion).HasMaxLength(200);
    }

    public MediaAsset Read() => new(Id, FileName, ContentType, Length, Sha256, Alt,
        Audience is null ? null : JsonSerializer.Deserialize<PageAccess>(Audience), Published,
        DateTimeOffset.FromUnixTimeSeconds(CreatedAt), Version, Width, Height, Animated, Title, Description,
        OriginalName, CameraMake, CameraModel, Captured, CaptureOffset, FolderId,
        TrashedAt.HasValue ? DateTimeOffset.FromUnixTimeSeconds(TrashedAt.Value) : null, TrashedBy, SourceId, Conversion,
        FocusX is int x && FocusY is int y ? new MediaFocus(x, y) : null);
}

internal sealed partial class MediaLibrary(SiteDb db, StaffActor actor, TimeProvider clock) : IMediaLibrary
{
    private DbSet<MediaRow> Rows => db.Set<MediaRow>();

    public IReadOnlyList<MediaAsset> List(int offset, int count) =>
        Rows.AsNoTracking().OrderByDescending(m => m.CreatedAt).ThenBy(m => m.Id).Skip(offset).Take(count)
            .AsEnumerable().Select(m => m.Read()).ToList();

    private static long Midnight(DateOnly date) => new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds();

    public MediaResults Browse(MediaFilter f, int offset, int count)
    {
        var query = ApplyOrganization((f.Trash ? TrashRows : Rows).AsNoTracking(), f);
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var term = Normalize(f.Search.Trim());
            query = query.Where(m => m.SearchText.IndexOf(term) >= 0 ||
                Links.Any(l => l.AssetId == m.Id && l.Tag.Key.IndexOf(term) >= 0));
        }
        if (!string.IsNullOrWhiteSpace(f.Camera))
        {
            var camera = Normalize(f.Camera.Trim());
            query = query.Where(m => m.CameraText.IndexOf(camera) >= 0);
        }
        if (f.Type is "image/jpeg" or "image/png" or "image/gif" or "image/webp" or "application/pdf") query = query.Where(m => m.ContentType == f.Type);
        if (f.Converted) query = query.Where(m => m.SourceId != null);
        if (f.Status is "Published" or "Draft") query = query.Where(m => m.Published == (f.Status == "Published"));
        if (f.Motion is "Animated" or "Still") query = query.Where(m => m.Width != null && m.Animated == (f.Motion == "Animated"));
        if (f.MissingAlt) query = query.Where(m => m.Width != null && m.Alt == "");
        var members = Serialize(new PageAccess([]));
        query = f.Audience switch
        {
            "Public" => query.Where(m => m.Audience == null),
            "Members" => query.Where(m => m.Audience == members),
            "Groups" => query.Where(m => m.Audience != null && m.Audience != members),
            _ => query
        };
        query = f.Shape switch
        {
            "Portrait" => query.Where(m => m.Width < m.Height),
            "Landscape" => query.Where(m => m.Width > m.Height),
            "Square" => query.Where(m => m.Width != null && m.Width == m.Height),
            _ => query
        };
        if (f.MinBytes is long min) query = query.Where(m => m.Length >= min);
        if (f.MaxBytes is long max) query = query.Where(m => m.Length <= max);
        if (f.MinWidth is int w) query = query.Where(m => m.Width >= w);
        if (f.MaxWidth is int w2) query = query.Where(m => m.Width <= w2);
        if (f.MinHeight is int h) query = query.Where(m => m.Height >= h);
        if (f.MaxHeight is int h2) query = query.Where(m => m.Height <= h2);

        if (f.UploadedFrom is {} from) query = query.Where(m => m.CreatedAt >= Midnight(from));
        if (f.UploadedTo is {} to) query = query.Where(m => m.CreatedAt < Midnight(to) + 86400);
        if (f.TakenFrom is {} start)
        {
            var low = FormattableString.Invariant($"{start:yyyy-MM-dd}");
            query = query.Where(m => m.Captured != null && m.Captured.CompareTo(low) >= 0);
        }
        if (f.TakenTo is {} end)
        {
            var high = FormattableString.Invariant($"{end:yyyy-MM-dd} 23:59:59");
            query = query.Where(m => m.Captured != null && m.Captured.CompareTo(high) <= 0);
        }

        IOrderedQueryable<MediaRow> Order<T>(System.Linq.Expressions.Expression<Func<MediaRow,T>> key,
            System.Linq.Expressions.Expression<Func<MediaRow,bool>>? missing = null)
        {
            if (missing == null) return f.Ascending ? query.OrderBy(key) : query.OrderByDescending(key);
            var knownFirst = query.OrderBy(missing);
            return f.Ascending ? knownFirst.ThenBy(key) : knownFirst.ThenByDescending(key);
        }
        var sorted = f.Sort switch
        {
            "Name" => Order(m => m.FileName),
            "Title" => Order(m => m.Title, m => m.Title == null),
            "Captured" => Order(m => m.Captured, m => m.Captured == null),
            "Size" => Order(m => m.Length),
            "Width" => Order(m => m.Width, m => m.Width == null),
            "Height" => Order(m => m.Height, m => m.Height == null),
            _ => Order(m => m.CreatedAt)
        };
        return new(sorted.ThenBy(m => m.Id).Skip(offset).Take(count).AsEnumerable().Select(m => m.Read()).ToList(),
            query.Count());
    }

    public MediaAsset? Get(Guid id) => Rows.AsNoTracking().SingleOrDefault(m => m.Id == id)?.Read();

    private static string Normalize(params string?[] values) =>
        string.Join("\n", values).Normalize().ToUpperInvariant();

    public void Add(MediaAsset asset)
    {
        Rows.Add(new MediaRow
        {
            Id = asset.Id, FileName = asset.FileName, ContentType = asset.ContentType, Length = asset.Length,
            Sha256 = asset.Sha256, Alt = asset.Alt, Audience = Serialize(asset.Audience), Published = asset.Published,
            CreatedAt = asset.Created.ToUnixTimeSeconds(), Version = 1,
            FolderId = asset.FolderId, Title = asset.Title, Description = asset.Description, OriginalName = asset.OriginalName,
            CameraMake = asset.CameraMake, CameraModel = asset.CameraModel,
            Captured = asset.Captured, CaptureOffset = asset.CaptureOffset,
            CameraText = Normalize(asset.CameraMake, asset.CameraModel),
            SearchText = Normalize(asset.FileName, asset.OriginalName, asset.Title, asset.Description,
                asset.Alt, asset.CameraMake, asset.CameraModel),
            Width = asset.Width, Height = asset.Height, Animated = asset.Animated,
            SourceId = asset.SourceId, Conversion = asset.Conversion,
            FocusX = asset.Focus?.X, FocusY = asset.Focus?.Y
        });
        if (actor.Id != null) db.Audit(actor.Id, "Media uploaded", $"Media {asset.Id} · {asset.FileName}");
        db.SaveChanges();
    }

    private static string? Serialize(PageAccess? audience) => audience is null ? null : JsonSerializer.Serialize(audience);

    public MediaChange Update(Guid id, int expected, string alt, PageAccess? audience, bool published, MediaDetails? details = null, MediaPlacement? placement = null) =>
        WriteOrganization(() => UpdateCore(id, expected, alt, audience, published, details, placement), MediaChange.Stale);

    private MediaChange UpdateCore(Guid id, int expected, string alt, PageAccess? audience, bool published,
        MediaDetails? details, MediaPlacement? placement)
    {
        if (Rows.AsNoTracking().SingleOrDefault(m => m.Id == id) is not { } row) return MediaChange.NotFound;
        if (row.Version != expected) return MediaChange.Stale;
        if (row.Published && !published && UsedBy(id).Count > 0) return MediaChange.InUse;
        using var transaction = db.Database.BeginTransaction();
        var title = details == null ? row.Title : details.Title;
        var description = details == null ? row.Description : details.Description;
        var folderId = placement == null ? row.FolderId : placement.FolderId;
        if (folderId != null && !FolderRows.Any(x => x.Id == folderId)) return MediaChange.InvalidPlacement;
        var audienceJson = Serialize(audience);
        var search = Normalize(row.FileName, row.OriginalName, title, description, alt, row.CameraMake, row.CameraModel);
        if (Rows.Where(m => m.Id == id && m.Version == expected).ExecuteUpdate(set => set
                .SetProperty(m => m.FolderId, folderId).SetProperty(m => m.Title, title).SetProperty(m => m.Description, description)
                .SetProperty(m => m.SearchText, search)
                .SetProperty(m => m.Alt, alt).SetProperty(m => m.Audience, audienceJson)
                .SetProperty(m => m.Published, published).SetProperty(m => m.Version, expected + 1)) != 1)
            return MediaChange.Stale;
        var tagsChanged = false;
        if (placement?.Tags != null && !ReplaceTags(id, placement.Tags, out tagsChanged)) return MediaChange.InvalidPlacement;
        if (actor.Id != null)
        {
            var changes = new List<string>();
            if (folderId != row.FolderId) changes.Add("folder");
            if (tagsChanged) changes.Add("tags");
            if (row.Published != published) changes.Add(published ? "published" : "unpublished");
            if (row.Audience != audienceJson) changes.Add("audience");
            if (row.Title != title) changes.Add("title");
            if (row.Description != description) changes.Add("description");
            if (row.Alt != alt) changes.Add("alt text");
            db.Audit(actor.Id, "Media updated · " + (changes.Count == 0 ? "no change" : string.Join(", ", changes)), $"Media {id}");
        }
        db.SaveChanges();
        transaction.Commit();
        return MediaChange.Saved;
    }

    public MediaChange SetFocus(Guid id, int expected, MediaFocus? focus)
    {
        if (focus is { IsValid: false }) return MediaChange.InvalidPlacement;
        if (Rows.AsNoTracking().SingleOrDefault(m => m.Id == id) is not { } row) return MediaChange.NotFound;
        if (row.Version != expected) return MediaChange.Stale;
        if (!row.Read().Croppable) return MediaChange.InvalidPlacement;
        using var transaction = db.Database.BeginTransaction();
        int? x = focus?.X, y = focus?.Y;
        if (Rows.Where(m => m.Id == id && m.Version == expected).ExecuteUpdate(set => set
                .SetProperty(m => m.FocusX, x).SetProperty(m => m.FocusY, y).SetProperty(m => m.Version, expected + 1)) != 1)
            return MediaChange.Stale;
        if (actor.Id != null)
            db.Audit(actor.Id, focus is { } point ? "Media focus set · " + point.Describe() : "Media focus reset to center", $"Media {id}");
        db.SaveChanges();
        transaction.Commit();
        return MediaChange.Saved;
    }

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

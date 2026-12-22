using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class FolderRow
{
    public Guid Id { get; set; }
    public Guid? ParentId { get; set; }
    public required string Name { get; set; }
    public required string SiblingKey { get; set; }
    public int Version { get; set; }
}

internal sealed class TagRow
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public required string Key { get; set; }
}

internal sealed class AssetTag
{
    public Guid AssetId { get; set; }
    public Guid TagId { get; set; }
    public TagRow Tag { get; set; } = null!;
}

internal static class MediaOrganization
{
    public static void Configure(ModelBuilder model)
    {
        var folder = model.Entity<FolderRow>();
        folder.ToTable("MediaFolders");
        folder.Property(x => x.Name).HasMaxLength(100);
        // Include the root in uniqueness checks even on databases that allow multiple null keys.
        folder.Property(x => x.SiblingKey).HasMaxLength(240);
        folder.HasIndex(x => x.SiblingKey).IsUnique();
        folder.Property(x => x.Version).IsConcurrencyToken();
        folder.HasOne<FolderRow>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<MediaRow>().HasOne<FolderRow>().WithMany().HasForeignKey(x => x.FolderId).OnDelete(DeleteBehavior.Restrict);

        var tag = model.Entity<TagRow>();
        tag.ToTable("MediaTags");
        tag.Property(x => x.Name).HasMaxLength(60);
        tag.Property(x => x.Key).HasMaxLength(120);
        tag.HasIndex(x => x.Key).IsUnique();
        var link = model.Entity<AssetTag>();
        link.ToTable("MediaAssetTags");
        link.HasKey(x => new { x.AssetId, x.TagId });
        link.HasOne(x => x.Tag).WithMany().HasForeignKey(x => x.TagId);
        link.HasOne<MediaRow>().WithMany().HasForeignKey(x => x.AssetId);
    }
}

internal sealed partial class MediaLibrary
{
    private DbSet<FolderRow> FolderRows => db.Set<FolderRow>();
    private DbSet<TagRow> Tags => db.Set<TagRow>();
    private DbSet<AssetTag> Links => db.Set<AssetTag>();
    private const string FolderConflict = "This folder changed. Reload the library and try again.";

    public IReadOnlyList<MediaFolder> Folders() => FolderRows.AsNoTracking().OrderBy(f => f.Name)
        .Select(f => new MediaFolder(f.Id, f.ParentId, f.Name, f.Version)).ToList();

    private T WriteOrganization<T>(Func<T> write, T conflict)
    {
        try { return write(); }
        catch (Exception error) when (error is DbUpdateException ||
            error is DbException dbError && (dbError.IsTransient || dbError.SqlState is "40001" or "40P01" or "23503" or "23505"))
        {
            // The write transaction has rolled back. Discard any pending tags, links and audit entries.
            db.ChangeTracker.Clear();
            return conflict;
        }
    }

    public FolderResult SaveFolder(Guid? id, int version, Guid? parentId, string name) =>
        WriteOrganization(() => SaveFolderCore(id, version, parentId, name), new FolderResult(id, FolderConflict));

    private FolderResult SaveFolderCore(Guid? id, int version, Guid? parentId, string name)
    {
        name = name.Trim().Normalize();
        if (name.Length is 0 or > 100 || name is "." or ".." || name.IndexOfAny(['/', '\\']) >= 0 || name.Any(char.IsControl))
            return new(id, "Enter a folder name of 1–100 characters without slashes or control characters.");
        using var transaction = db.Database.BeginTransaction(IsolationLevel.Serializable);
        var tree = Folders().ToDictionary(x => x.Id);
        var visited = new HashSet<Guid>();
        for (var next = parentId; next != null;)
        {
            if (next == id || !visited.Add(next.Value)) return new(id, "A folder cannot contain itself.");
            if (!tree.TryGetValue(next.Value, out var parent)) return new(id, FolderConflict);
            next = parent.ParentId;
        }

        var key = $"{parentId:N}/{Normalize(name)}";
        if (FolderRows.Any(f => f.SiblingKey == key && f.Id != id))
            return new(id, "A folder with this name already exists here.");
        var target = id ?? Guid.NewGuid();
        if (id == null)
            FolderRows.Add(new() { Id = target, ParentId = parentId, Name = name, SiblingKey = key, Version = 1 });
        else if (FolderRows.Where(f => f.Id == target && f.Version == version).ExecuteUpdate(set => set
            .SetProperty(f => f.ParentId, parentId).SetProperty(f => f.Name, name)
            .SetProperty(f => f.SiblingKey, key).SetProperty(f => f.Version, version + 1)) != 1)
            return new(id, FolderConflict);

        if (actor.Id != null) db.Audit(actor.Id, id == null ? "Media folder created" : "Media folder updated", $"Folder {target} · {name}");
        db.SaveChanges();
        transaction.Commit();
        return new(target);
    }

    public FolderResult DeleteFolder(Guid id, int version) =>
        WriteOrganization(() => DeleteFolderCore(id, version), new FolderResult(id, FolderConflict));

    private FolderResult DeleteFolderCore(Guid id, int version)
    {
        using var transaction = db.Database.BeginTransaction(IsolationLevel.Serializable);
        if (Rows.Any(m => m.FolderId == id) || FolderRows.Any(f => f.ParentId == id))
            return new(id, "Only empty folders can be deleted. Move their files and subfolders first.");
        // Trash keeps its folder until that folder is removed.
        TrashRows.Where(m => m.FolderId == id).ExecuteUpdate(set => set
            .SetProperty(m => m.FolderId, (Guid?)null).SetProperty(m => m.Version, m => m.Version + 1));
        if (FolderRows.Where(f => f.Id == id && f.Version == version).ExecuteDelete() != 1)
            return new(id, FolderConflict);
        if (actor.Id != null) db.Audit(actor.Id, "Media folder deleted", $"Folder {id}");
        db.SaveChanges();
        transaction.Commit();
        return new(null);
    }

    public IReadOnlyList<string> TagNames() => Tags.Where(t => Links.Any(l => l.TagId == t.Id && Rows.Any(m => m.Id == l.AssetId))).OrderBy(t => t.Name).Select(t => t.Name).ToList();

    public IReadOnlyDictionary<Guid, string[]> TagsFor(Guid[] ids) =>
        Links.Where(x => ids.Contains(x.AssetId)).OrderBy(x => x.Tag.Name)
            .Select(x => new { x.AssetId, x.Tag.Name }).AsEnumerable()
            .GroupBy(x => x.AssetId).ToDictionary(g => g.Key, g => g.Select(x => x.Name).ToArray());

    private static string[] SplitTags(string? text) => (text ?? "").Normalize()
        .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private bool ReplaceTags(Guid id, string? text, out bool changed)
    {
        changed = false;
        var names = SplitTags(text);
        if (names.Length > 30 || names.Any(n => n.Length > 60 || n.Any(char.IsControl))) return false;
        var keys = names.Select(n => Normalize(n)).ToArray();
        var existing = Tags.AsNoTracking().Where(t => keys.Contains(t.Key)).ToList().ToDictionary(t => t.Key);
        var previous = Links.Where(x => x.AssetId == id).Select(x => x.TagId).ToHashSet();
        var next = new HashSet<Guid>();
        foreach (var name in names)
        {
            var key = Normalize(name);
            if (!existing.TryGetValue(key, out var tag))
            {
                tag = new TagRow { Id = Guid.NewGuid(), Key = key, Name = name };
                Tags.Add(tag);
                existing[key] = tag;
            }
            next.Add(tag.Id);
        }
        if (previous.SetEquals(next)) return true;
        changed = true;
        var removed = previous.Except(next).ToArray();
        if (removed.Length > 0) Links.RemoveRange(Links.Where(x => x.AssetId == id && removed.Contains(x.TagId)));
        foreach (var tagId in next.Except(previous))
            Links.Add(new AssetTag { AssetId = id, TagId = tagId });
        return true;
    }

    private IQueryable<MediaRow> ApplyOrganization(IQueryable<MediaRow> query, MediaFilter filter)
    {
        if (filter.ImagesOnly) query = query.Where(x => x.ContentType.StartsWith("image/"));
        if (filter.Folder == Guid.Empty) query = query.Where(x => x.FolderId == null);
        else if (filter.Folder is Guid folder)
        {
            var ids = new HashSet<Guid> { folder };
            if (filter.Recursive)
            {
                var children = Folders().ToLookup(x => x.ParentId);
                var pending = new Stack<Guid>();
                pending.Push(folder);
                while (pending.TryPop(out var parent))
                    foreach (var child in children[parent])
                        if (ids.Add(child.Id)) pending.Push(child.Id);
            }
            var included = ids.ToArray();
            query = query.Where(x => x.FolderId != null && included.Contains(x.FolderId.Value));
        }

        var keys = SplitTags(filter.Tags).Select(n => Normalize(n)).Distinct().ToArray();
        if (filter.TagMode == "Untagged") return query.Where(x => !Links.Any(l => l.AssetId == x.Id));
        if (keys.Length == 0) return query;
        if (filter.TagMode == "All")
            return query.Where(x => Links.Count(l => l.AssetId == x.Id && keys.Contains(l.Tag.Key)) == keys.Length);
        return query.Where(x => Links.Any(l => l.AssetId == x.Id && keys.Contains(l.Tag.Key)));
    }
}

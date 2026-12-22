using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oakhaven.Authoring;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class AuthoringStore(SiteDb db, StaffActor actor, PageDefinitions definitions, ISettingsStore settings,
    TimeProvider clock) : IAuthoringStore
{
    private static PageInfo Info(Node node) =>
        new(node.Id, node.ParentId, node.Path, node.Type, node.Draft, node.Published);

    public PageInfo? Find(int id) =>
        db.Nodes.AsNoTracking().Where(n => n.Id == id).Select(n => Info(n)).SingleOrDefault();

    public PageDraft? GetDraft(int id) =>
        (from n in db.Nodes.AsNoTracking()
         join r in db.Revisions on new { NodeId = n.Id, Number = n.Draft } equals new { r.NodeId, r.Number }
         where n.Id == id
         select new PageDraft(Info(n), r.Read()))
        .SingleOrDefault();

    public IReadOnlyList<TreeEntry> Tree() =>
        (from n in db.Nodes.AsNoTracking()
         join r in db.Revisions on new { NodeId = n.Id, Number = n.Draft } equals new { r.NodeId, r.Number }
         orderby n.Path
         select new TreeEntry(Info(n), r.Read().Title))
        .ToList();

    public int? TryCreate(int parentId, string? path, string type, Document content)
    {
        // A page in Trash keeps its path, so restoring it can never collide with a newer page.
        if (path != null && db.Nodes.IgnoreQueryFilters().Any(n => n.Path == path))
            return null;

        try
        {
            using var transaction = db.Database.BeginTransaction();
            var id = Insert(db, parentId, path, type, content, publish: false);
            if (actor.Id != null)
            {
                db.Audit(actor.Id, "Content created", $"Node {id}");
                db.SaveChanges();
            }
            transaction.Commit();
            return id;
        }
        catch (DbUpdateException)
        {
            // A competing request can reserve the unique path after our first lookup.
            db.ChangeTracker.Clear();
            if (path != null && db.Nodes.IgnoreQueryFilters().Any(n => n.Path == path))
                return null;
            throw;
        }
    }

    internal static int Insert(SiteDb db, int? parentId, string? path, string type, Document content, bool publish)
    {
        var node = new Node { ParentId = parentId, Path = path, Type = type, Draft = 1, Published = publish ? 1 : null };
        db.Nodes.Add(node);
        db.SaveChanges();
        db.Revisions.Add(Revision.Create(node.Id, 1, content));
        db.SaveChanges();
        return node.Id;
    }

    public bool TryPublishLayout(int id, int expected, Document working)
    {
        using var transaction = db.Database.BeginTransaction();
        var live = (from n in db.Nodes.AsNoTracking()
                    join r in db.Revisions on new { NodeId = n.Id, Number = n.Published }
                        equals new { r.NodeId, Number = (int?)r.Number }
                    where n.Id == id && n.Draft == expected
                    select r.Read()).SingleOrDefault();
        if (live == null) return false;

        // Release the layout on the previous live body. Keep unreviewed edits in a separate draft.
        var release = Revision.Create(id, expected + 1, live with
        {
            Sections = working.Sections, BannerMode = working.BannerMode, Banner = working.Banner
        });
        var draft = Revision.Create(id, expected + 2, working);
        var draftNumber = draft.Payload == release.Payload ? release.Number : draft.Number;
        var changed = db.Nodes.Where(n => n.Id == id && n.Draft == expected)
            .ExecuteUpdate(update => update
                .SetProperty(n => n.Draft, draftNumber)
                .SetProperty(n => n.Published, release.Number));
        if (changed == 0) return false;
        if (actor.Id != null) db.Audit(actor.Id, "Layout published", $"Node {id} v{release.Number}");
        db.Revisions.Add(release);
        if (draftNumber == draft.Number) db.Revisions.Add(draft);
        db.SaveChanges();
        transaction.Commit();
        return true;
    }

    public bool TryAppend(int id, int expected, Document content, bool publish)
    {
        using var transaction = db.Database.BeginTransaction();
        var next = expected + 1;
        var previousAccess = publish
            ? (from n in db.Nodes.AsNoTracking()
               join r in db.Revisions on new { NodeId = n.Id, Number = n.Published }
                   equals new { r.NodeId, Number = (int?)r.Number }
               where n.Id == id
               select r.Payload).SingleOrDefault() is string payload
                ? JsonSerializer.Serialize(JsonSerializer.Deserialize<Document>(payload)?.Access) : "null"
            : null;
        var changed = db.Nodes.Where(n => n.Id == id && n.Draft == expected)
            .ExecuteUpdate(update => update
                .SetProperty(n => n.Draft, next)
                .SetProperty(n => n.Published, n => publish ? next : n.Published));
        if (changed == 0)
            return false;

        if (actor.Id != null)
            db.Audit(actor.Id, publish ? "Content published" : "Content draft saved", $"Node {id} v{next}");
        if (actor.Id != null && publish && previousAccess != JsonSerializer.Serialize(content.Access))
            db.Audit(actor.Id, "Page access published", $"Node {id} v{next}");
        db.Revisions.Add(Revision.Create(id, next, content));
        db.SaveChanges();
        transaction.Commit();
        return true;
    }

    public IReadOnlyList<int> Branch(int id)
    {
        var children = db.Nodes.AsNoTracking().Select(n => new { n.Id, n.ParentId }).ToList().ToLookup(n => n.ParentId, n => n.Id);
        var branch = new List<int>();
        var pending = new Stack<int>([id]);
        while (pending.TryPop(out var next))
        {
            branch.Add(next);
            foreach (var child in children[next]) pending.Push(child);
        }
        return branch;
    }

    public IReadOnlyList<string> ReferencesTo(IReadOnlySet<int> branch)
    {
        var live = db.Nodes.AsNoTracking().ToDictionary(n => n.Id);
        bool Current(int target, string? type) => live.TryGetValue(target, out var n) && n.Published != null &&
            (type == null ? n.Path != null : n.Type == type);
        bool After(int target, string? type) => !branch.Contains(target) && Current(target, type);
        // Only references the move would break count, so unrelated stored problems never block it.
        bool Breaks(Func<Func<int, string?, bool>, string?> check) => check(After) != null && check(Current) == null;

        var found = new List<string>();
        var published = (from n in db.Nodes.AsNoTracking()
                         join r in db.Revisions on new { NodeId = n.Id, Number = n.Published }
                             equals new { r.NodeId, Number = (int?)r.Number }
                         select new { n.Id, n.Path, n.Type, r.Payload }).ToList();
        foreach (var row in published.Where(row => !branch.Contains(row.Id)))
        {
            var document = new Revision { Payload = row.Payload }.Read();
            var schema = definitions.Get(row.Type);
            if (Breaks(a => Field.FirstError(schema.Fields, document.Fields, available: a) ??
                           definitions.Layout.FieldError(document, available: a)))
                found.Add(row.Path is null ? $"{document.Title} ({schema.Label})" : $"{document.Title} ({row.Path})");
        }
        foreach (var group in definitions.Settings)
        {
            var values = settings.Read(group.Key)?.Overrides ?? group.Defaults;
            if (Breaks(a => group.Error(values, a))) found.Add($"Settings · {group.Label}");
        }
        foreach (var collection in definitions.Collections.Where(c => c.Fields.Any(f => f.Input is "link" or "reference" or "repeater" or "richtext")))
        {
            var rows = (from head in db.Set<RecordHead>().AsNoTracking()
                        join version in db.Set<RecordVersion>().AsNoTracking()
                            on new { RecordId = head.Id, Number = head.Published }
                            equals new { version.RecordId, Number = (int?)version.Number }
                        where head.Collection == collection.Key
                        select new { version.Name, version.Payload }).ToList();
            foreach (var row in rows)
            {
                var fields = JsonSerializer.Deserialize<Dictionary<string, string>>(row.Payload)!;
                if (Breaks(a => Field.FirstError(collection.Fields, fields, available: a)))
                    found.Add($"{row.Name} ({collection.Label})");
            }
        }
        return found;
    }

    public bool TryTrash(int id, int expected, IReadOnlyList<int> branch)
    {
        using var transaction = db.Database.BeginTransaction();
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        if (db.Nodes.Where(n => n.Id == id && n.Draft == expected && n.ParentId != null)
                .ExecuteUpdate(set => set.SetProperty(n => n.TrashedAt, now).SetProperty(n => n.TrashRoot, id)) != 1)
            return false;
        var pending = branch.Where(n => n != id).ToList();
        while (pending.Count > 0)
        {
            var batch = pending;
            db.Nodes.Where(n => batch.Contains(n.Id))
                .ExecuteUpdate(set => set.SetProperty(n => n.TrashedAt, now).SetProperty(n => n.TrashRoot, id));
            // Include children created by a concurrent request after the branch was read. IgnoreQueryFilters
            // applies to the whole query, so the child side needs its own live check.
            pending = (from child in db.Nodes.IgnoreQueryFilters()
                       join parent in db.Nodes.IgnoreQueryFilters() on child.ParentId equals parent.Id
                       where parent.TrashRoot == id && child.TrashedAt == null
                       select child.Id).ToList();
        }
        if (actor.Id != null) db.Audit(actor.Id, "Moved to Trash", $"Node {id} · {branch.Count} item{(branch.Count == 1 ? "" : "s")}");
        db.SaveChanges();
        transaction.Commit();
        return true;
    }

    public IReadOnlyList<TrashEntry> Trashed()
    {
        var rows = (from n in db.Nodes.IgnoreQueryFilters().AsNoTracking()
                    join r in db.Revisions on new { NodeId = n.Id, Number = n.Draft } equals new { r.NodeId, r.Number }
                    where n.TrashRoot != null
                    select new { Node = n, r.Payload }).ToList();
        return rows.Where(row => row.Node.TrashRoot == row.Node.Id)
            .OrderByDescending(row => row.Node.TrashedAt).ThenBy(row => row.Node.Id)
            .Select(row =>
            {
                var members = rows.Where(other => other.Node.TrashRoot == row.Node.Id).ToList();
                return new TrashEntry(Info(row.Node), new Revision { Payload = row.Payload }.Read().Title,
                    DateTimeOffset.FromUnixTimeSeconds(row.Node.TrashedAt ?? 0),
                    members.Where(m => m.Node.Path != null).Select(m => m.Node.Path!).Order(StringComparer.Ordinal).ToList(),
                    members.Count);
            }).ToList();
    }

    public bool TryRestore(int id)
    {
        using var transaction = db.Database.BeginTransaction();
        // The parent must be live, or the restored branch would hang beneath a trashed node.
        var root = db.Nodes.IgnoreQueryFilters().AsNoTracking().SingleOrDefault(n => n.Id == id && n.TrashRoot == id);
        if (root?.ParentId is not int parent || !db.Nodes.Any(n => n.Id == parent)) return false;
        var count = db.Nodes.IgnoreQueryFilters().Where(n => n.TrashRoot == id)
            .ExecuteUpdate(set => set.SetProperty(n => n.TrashedAt, (long?)null).SetProperty(n => n.TrashRoot, (int?)null));
        if (actor.Id != null) db.Audit(actor.Id, "Restored from Trash", $"Node {id} · {count} item{(count == 1 ? "" : "s")}");
        db.SaveChanges();
        transaction.Commit();
        return true;
    }

    public PurgeResult? TryPurge(int id)
    {
        db.ChangeTracker.Clear();
        using var transaction = db.Database.BeginTransaction();
        var branch = db.Nodes.IgnoreQueryFilters().AsNoTracking().Where(n => n.TrashRoot == id)
            .Select(n => new { n.Id, n.ParentId }).ToList();
        if (!branch.Any(n => n.Id == id)) return null;
        var ids = branch.Select(n => n.Id).ToList();
        var deleted = ids.ToHashSet();

        // Staff scopes forget the deleted branches, so a grant never outlives its page. An account left with no
        // grant blocks the deletion: an empty scope is invalid and a null one means the whole site.
        StaffScope? Pruned(string json) => JsonSerializer.Deserialize<StaffScope>(json) is { } scope &&
            scope.Branches.Any(deleted.Contains)
            ? scope with { Branches = scope.Branches.Where(b => !deleted.Contains(b)).ToArray() } : null;
        var accounts = db.Set<AccountRow<StaffAccount>>().Where(a => a.ScopeJson != null).ToList()
            .Select(a => (Row: a, Scope: Pruned(a.ScopeJson!))).Where(a => a.Scope != null).ToList();
        var blocking = accounts.Where(a => !a.Scope!.IsValid).Select(a => a.Row.Email.ToLowerInvariant())
            .Order(StringComparer.Ordinal).ToList();
        if (blocking.Count > 0) return new(0, blocking);
        foreach (var (row, scope) in accounts)
            row.ScopeJson = JsonSerializer.Serialize(scope);
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        foreach (var invitation in db.Set<InvitationRow>().Where(i => i.ScopeJson != null && i.AcceptedAt == null &&
                     i.RevokedAt == null && i.ExpiresAt > now).ToList())
            if (Pruned(invitation.ScopeJson!) is { } scope)
            {
                if (scope.IsValid) invitation.ScopeJson = JsonSerializer.Serialize(scope);
                else invitation.RevokedAt = now; // An invitation to edit nothing.
            }

        db.Set<PageRedirect>().Where(r => ids.Contains(r.NodeId)).ExecuteDelete();
        db.Revisions.Where(r => ids.Contains(r.NodeId)).ExecuteDelete();
        // MySQL checks the parent key row by row, so delete leaves first rather than in one statement.
        var remaining = branch.ToList();
        while (remaining.Count > 0)
        {
            var parents = remaining.Select(n => n.ParentId).ToHashSet();
            var leaves = remaining.Where(n => !parents.Contains(n.Id)).Select(n => n.Id).ToList();
            db.Nodes.IgnoreQueryFilters().Where(n => leaves.Contains(n.Id)).ExecuteDelete();
            remaining.RemoveAll(n => leaves.Contains(n.Id));
        }
        if (actor.Id != null)
            db.Audit(actor.Id, "Deleted from Trash", $"Node {id} · {ids.Count} item{(ids.Count == 1 ? "" : "s")}");
        db.SaveChanges();
        transaction.Commit();
        return new(ids.Count, []);
    }

    public MoveOutcome TryMove(int id, int expected, int parentId, string? path)
    {
        // Entities tracked by earlier calls in this scope keep stale versions, and a query would not refresh them.
        db.ChangeTracker.Clear();
        using var transaction = db.Database.BeginTransaction();
        var all = db.Nodes.IgnoreQueryFilters().ToList();
        if (all.SingleOrDefault(n => n.Id == id && n.TrashedAt == null) is not { } node || node.Draft != expected)
            return MoveOutcome.Stale;
        var children = all.ToLookup(n => n.ParentId);
        var branch = new List<Node>();
        var pending = new Stack<Node>([node]);
        while (pending.TryPop(out var next))
        {
            branch.Add(next);
            foreach (var child in children[next.Id]) pending.Push(child);
        }

        var from = node.Path;
        if (path != null && from != null && path != from)
        {
            var ids = branch.Select(n => n.Id).ToHashSet();
            var moved = branch.Where(n => n.Path != null).ToDictionary(n => n, n => path + n.Path![from.Length..]);
            if (moved.Values.Any(p => p.Length > 255)) return MoveOutcome.PathTooLong;
            if (moved.Values.Any(definitions.IsReserved)) return MoveOutcome.PathReserved;
            var targets = moved.Values.ToHashSet(StringComparer.Ordinal);
            if (all.Any(n => !ids.Contains(n.Id) && n.Path != null && targets.Contains(n.Path))) return MoveOutcome.PathTaken;
            foreach (var (row, newPath) in moved) row.Path = newPath;

            // A live page always wins over a redirect, so drop redirects the branch now occupies.
            var redirects = db.Set<PageRedirect>();
            redirects.RemoveRange(redirects.Where(r => targets.Contains(r.Path)));
            var now = clock.GetUtcNow().ToUnixTimeSeconds();
            if (redirects.Find(from) is { } existing) { existing.NodeId = id; existing.CreatedAt = now; }
            else redirects.Add(new PageRedirect { Path = from, NodeId = id, CreatedAt = now });
        }
        node.ParentId = parentId;
        if (actor.Id != null)
            db.Audit(actor.Id, "Page moved", $"Node {id} · {from ?? "content"} → {path ?? $"parent {parentId}"}");
        try { db.SaveChanges(); }
        catch (DbUpdateConcurrencyException) { return MoveOutcome.Stale; }
        catch (DbUpdateException) { return MoveOutcome.PathTaken; }
        transaction.Commit();
        return MoveOutcome.Moved;
    }

    public bool TryUnpublish(int id, int expected, IReadOnlyList<int> branch)
    {
        using var transaction = db.Database.BeginTransaction();
        if (db.Nodes.Where(n => n.Id == id && n.Draft == expected && n.ParentId != null && n.Published != null)
                .ExecuteUpdate(set => set.SetProperty(n => n.Published, (int?)null)) != 1)
            return false;
        var done = new HashSet<int> { id };
        var pending = branch.Where(n => n != id).ToList();
        var count = 1;
        while (pending.Count > 0)
        {
            var batch = pending;
            count += db.Nodes.Where(n => batch.Contains(n.Id) && n.Published != null)
                .ExecuteUpdate(set => set.SetProperty(n => n.Published, (int?)null));
            done.UnionWith(batch);
            // A descendant published by a concurrent request after the branch was read would hang beneath an
            // unpublished parent, so sweep again until no published child of the branch remains.
            var parents = done.ToList();
            pending = db.Nodes.Where(n => n.ParentId != null && parents.Contains(n.ParentId.Value) && n.Published != null)
                .Select(n => n.Id).ToList();
        }
        if (actor.Id != null) db.Audit(actor.Id, "Unpublished", $"Node {id} · {count} item{(count == 1 ? "" : "s")}");
        db.SaveChanges();
        transaction.Commit();
        return true;
    }
}

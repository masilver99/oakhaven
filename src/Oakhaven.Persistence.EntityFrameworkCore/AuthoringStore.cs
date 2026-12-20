using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oakhaven.Authoring;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class AuthoringStore(SiteDb db, StaffActor actor) : IAuthoringStore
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
        if (path != null && db.Nodes.Any(n => n.Path == path))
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
            if (path != null && db.Nodes.Any(n => n.Path == path))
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
}

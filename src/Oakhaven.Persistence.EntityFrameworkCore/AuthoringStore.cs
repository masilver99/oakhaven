using Microsoft.EntityFrameworkCore;
using Oakhaven.Authoring;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class AuthoringStore(SiteDb db) : IAuthoringStore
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

    public int? TryCreate(int parentId, string path, string type, Document content)
    {
        if (db.Nodes.Any(n => n.Path == path))
            return null;

        try
        {
            using var transaction = db.Database.BeginTransaction();
            var id = Insert(db, parentId, path, type, content, publish: false);
            transaction.Commit();
            return id;
        }
        catch (DbUpdateException)
        {
            // A competing request can reserve the unique path after our first lookup.
            db.ChangeTracker.Clear();
            if (db.Nodes.Any(n => n.Path == path))
                return null;
            throw;
        }
    }

    internal static int Insert(SiteDb db, int? parentId, string path, string type, Document content, bool publish)
    {
        var node = new Node { ParentId = parentId, Path = path, Type = type, Draft = 1, Published = publish ? 1 : null };
        db.Nodes.Add(node);
        db.SaveChanges();
        db.Revisions.Add(Revision.Create(node.Id, 1, content));
        db.SaveChanges();
        return node.Id;
    }

    public bool TryAppend(int id, int expected, Document content, bool publish)
    {
        using var transaction = db.Database.BeginTransaction();
        var next = expected + 1;
        var changed = db.Nodes.Where(n => n.Id == id && n.Draft == expected)
            .ExecuteUpdate(update => update
                .SetProperty(n => n.Draft, next)
                .SetProperty(n => n.Published, n => publish ? next : n.Published));
        if (changed == 0)
            return false;

        db.Revisions.Add(Revision.Create(id, next, content));
        db.SaveChanges();
        transaction.Commit();
        return true;
    }
}

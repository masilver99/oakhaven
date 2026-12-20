using Microsoft.EntityFrameworkCore;
using Oakhaven.Delivery;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class PublishedPageStore(SiteDb db) : IPublishedPageStore, IPublishedContent
{
    public PublishedItem? Get(int id, string type) =>
        (from n in db.Nodes.AsNoTracking()
         join r in db.Revisions on new { NodeId = n.Id, Number = n.Published }
             equals new { r.NodeId, Number = (int?)r.Number }
         where n.Id == id && n.Type == type && n.Path == null
         select new PublishedItem(n.Id, n.Type, r.Read().Fields)).SingleOrDefault();

    private IQueryable<PublishedPage> Published(IQueryable<Node> nodes) =>
        from n in nodes.AsNoTracking().Where(n => n.Path != null)
        join r in db.Revisions on new { NodeId = n.Id, Number = n.Published }
            equals new { r.NodeId, Number = (int?)r.Number }
        select new PublishedPage(n.Type, n.ParentId, r.Read(), r.Number, n.Path);

    public PublishedPage? ByPath(string path) => Published(db.Nodes.Where(n => n.Path == path)).SingleOrDefault();
    public PublishedPage? ById(int id) => Published(db.Nodes.Where(n => n.Id == id)).SingleOrDefault();

    public IReadOnlyList<PublishedDescendant> Descendants(string path)
    {
        var prefix = path.TrimEnd('/') + "/";
        return (from n in db.Nodes.AsNoTracking()
                join r in db.Revisions on new { NodeId = n.Id, Number = n.Published }
                    equals new { r.NodeId, Number = (int?)r.Number }
                where n.Path != null && n.Path != path && n.Path.StartsWith(prefix)
                orderby n.Path
                select new PublishedDescendant(n.Id, n.Path!,
                    new PublishedPage(n.Type, n.ParentId, r.Read(), r.Number, n.Path))).ToList();
    }

    public IReadOnlyList<PageLink> Navigation() =>
        (from n in db.Nodes.AsNoTracking()
         join r in db.Revisions on new { NodeId = n.Id, Number = n.Published }
             equals new { r.NodeId, Number = (int?)r.Number }
         where n.Path != null && (n.ParentId == null || db.Nodes.Any(root => root.ParentId == null && root.Id == n.ParentId))
         orderby n.Id
         select new PageLink(n.Path!, r.Read().Title))
        .ToList();
}

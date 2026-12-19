using Microsoft.EntityFrameworkCore;
using Oakhaven.Delivery;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class PublishedPageStore(SiteDb db) : IPublishedPageStore
{
    private IQueryable<PublishedPage> Published(IQueryable<Node> nodes) =>
        from n in nodes.AsNoTracking()
        join r in db.Revisions on new { NodeId = n.Id, Number = n.Published }
            equals new { r.NodeId, Number = (int?)r.Number }
        select new PublishedPage(n.Type, n.ParentId, r.Read());

    public PublishedPage? ByPath(string path) => Published(db.Nodes.Where(n => n.Path == path)).SingleOrDefault();
    public PublishedPage? ById(int id) => Published(db.Nodes.Where(n => n.Id == id)).SingleOrDefault();

    public IReadOnlyList<PageLink> Navigation() =>
        (from n in db.Nodes.AsNoTracking()
         join r in db.Revisions on new { NodeId = n.Id, Number = n.Published }
             equals new { r.NodeId, Number = (int?)r.Number }
         where n.ParentId == null || db.Nodes.Any(root => root.ParentId == null && root.Id == n.ParentId)
         orderby n.Id
         select new PageLink(n.Path, r.Read().Title))
        .ToList();
}

using Microsoft.EntityFrameworkCore;
using Oakhaven.Authoring;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class RedirectStore(SiteDb db, StaffActor actor, TimeProvider clock) : IRedirectStore
{
    public IReadOnlyList<RedirectEntry> List()
    {
        var rows = (from r in db.Set<PageRedirect>().AsNoTracking()
                    join n in db.Nodes.IgnoreQueryFilters() on r.NodeId equals n.Id
                    join v in db.Revisions on new { NodeId = n.Id, Number = n.Draft } equals new { v.NodeId, v.Number }
                    select new { r.Path, r.NodeId, n.TrashedAt, Target = n.Path, v.Payload, r.CreatedAt }).ToList();
        return rows.OrderBy(r => r.Path, StringComparer.Ordinal)
            .Select(r => new RedirectEntry(r.Path, r.NodeId, r.TrashedAt == null ? r.Target : null,
                new Revision { Payload = r.Payload }.Read().Title, DateTimeOffset.FromUnixTimeSeconds(r.CreatedAt)))
            .ToList();
    }

    public RedirectOutcome TryAdd(string path, int nodeId)
    {
        using var transaction = db.Database.BeginTransaction();
        if (!db.Nodes.Any(n => n.Id == nodeId && n.Path != null && n.Published != null)) return RedirectOutcome.NotFound;
        if (db.Nodes.IgnoreQueryFilters().Any(n => n.Path == path) || db.Set<PageRedirect>().Any(r => r.Path == path))
            return RedirectOutcome.PathTaken;
        db.Add(new PageRedirect { Path = path, NodeId = nodeId, CreatedAt = clock.GetUtcNow().ToUnixTimeSeconds() });
        if (actor.Id != null) db.Audit(actor.Id, "Redirect added", $"{path} → node {nodeId}");
        try
        {
            db.SaveChanges();
        }
        catch (DbUpdateException)
        {
            return RedirectOutcome.PathTaken; // A concurrent request added the same address.
        }
        transaction.Commit();
        return RedirectOutcome.Added;
    }

    public bool Remove(string path)
    {
        using var transaction = db.Database.BeginTransaction();
        if (db.Set<PageRedirect>().Where(r => r.Path == path).ExecuteDelete() != 1) return false;
        if (actor.Id != null) db.Audit(actor.Id, "Redirect removed", path);
        db.SaveChanges();
        transaction.Commit();
        return true;
    }
}

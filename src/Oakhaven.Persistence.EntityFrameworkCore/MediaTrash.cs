using System.Data;
using Microsoft.EntityFrameworkCore;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

// Purging commits a cleanup request with the row deletion. Storage failures can be retried safely.
internal sealed class MediaCleanup
{
    public Guid Id { get; set; }
}

internal sealed partial class MediaLibrary
{
    private IQueryable<MediaRow> TrashRows => Rows.IgnoreQueryFilters().Where(m => m.TrashedAt != null);

    public MediaAsset? GetTrashed(Guid id) => TrashRows.AsNoTracking().SingleOrDefault(m => m.Id == id)?.Read();

    public MediaChange Delete(Guid id, int expected) => Transition(id, expected, Action.Trash);
    public MediaChange Restore(Guid id, int expected) => Transition(id, expected, Action.Restore);
    public MediaChange Purge(Guid id, int expected) => Transition(id, expected, Action.Purge);

    private enum Action { Trash, Restore, Purge }

    private MediaChange Transition(Guid id, int expected, Action action) =>
        WriteOrganization(() =>
        {
            using var transaction = db.Database.BeginTransaction(IsolationLevel.Serializable);
            var source = action == Action.Trash ? Rows : TrashRows;
            var row = source.AsNoTracking().SingleOrDefault(m => m.Id == id);
            if (row == null) return MediaChange.NotFound;
            if (row.Version != expected) return MediaChange.Stale;
            if (action != Action.Restore && UsedBy(id).Count != 0) return MediaChange.InUse;

            var match = source.Where(m => m.Id == id && m.Version == expected);
            string audit;
            if (action == Action.Purge)
            {
                if (match.ExecuteDelete() != 1) return MediaChange.Stale;
                db.Add(new MediaCleanup { Id = id });
                audit = "Media permanently deleted";
            }
            else
            {
                var trash = action == Action.Trash;
                long? timestamp = trash ? clock.GetUtcNow().ToUnixTimeSeconds() : null;
                Guid? by = trash ? actor.Id : null;
                if (match.ExecuteUpdate(set => set.SetProperty(m => m.TrashedAt, timestamp)
                    .SetProperty(m => m.TrashedBy, by).SetProperty(m => m.Published, false)
                    .SetProperty(m => m.Version, expected + 1)) != 1) return MediaChange.Stale;
                audit = trash ? "Media moved to Trash" : "Media restored as draft";
            }
            if (actor.Id != null) db.Audit(actor.Id, audit, $"Media {id} · {row.FileName}");
            db.SaveChanges();
            transaction.Commit();
            return MediaChange.Saved;
        }, MediaChange.Stale);

    public IReadOnlyList<Guid> PendingCleanup() => db.Set<MediaCleanup>()
        .Where(c => !Rows.IgnoreQueryFilters().Any(m => m.Id == c.Id)).Select(c => c.Id).ToList();

    public void CleanupCompleted(Guid id) => db.Set<MediaCleanup>().Where(x => x.Id == id).ExecuteDelete();
}

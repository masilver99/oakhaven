using System.Collections.Frozen;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oakhaven.Authoring;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class SettingsStore(SiteDb db, StaffActor actor) : ISettingsStore
{
    private IQueryable<SettingRevision> Revisions(string key) =>
        db.Set<SettingRevision>().AsNoTracking().Where(r => r.GroupKey == key);

    public SettingsRevision? Read(string key, int? version = null)
    {
        var query = Revisions(key);
        if (version.HasValue) query = query.Where(r => r.Version == version.Value);
        var row = query.OrderByDescending(r => r.Version).FirstOrDefault();
        return row == null ? null : new(row.Version, row.CreatedUtc,
            JsonSerializer.Deserialize<Dictionary<string, string>>(row.Overrides)!.ToFrozenDictionary(StringComparer.Ordinal));
    }

    public IReadOnlyList<int> History(string key) =>
        Revisions(key).OrderByDescending(r => r.Version).Select(r => r.Version).Take(25).ToList();

    public bool TryAppend(string key, int expected, IReadOnlyDictionary<string, string> overrides)
    {
        if ((Revisions(key).Max(r => (int?)r.Version) ?? 0) != expected) return false;
        // Concurrent writers compete for the same composite primary key.
        var row = new SettingRevision
        {
            GroupKey = key, Version = checked(expected + 1), Overrides = JsonSerializer.Serialize(overrides)
        };
        db.Add(row);
        if (actor.Id != null) db.Audit(actor.Id, "Settings changed", $"{key} v{row.Version}");
        try { db.SaveChanges(); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (Revisions(key).Any(r => r.Version == row.Version)) return false;
            throw;
        }
        return true;
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Delivery;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class RecordStore(SiteDb db, StaffActor actor) : IRecordStore, IPublishedRecords
{
    private sealed class Row
    {
        public required RecordHead Head { get; init; }
        public required RecordVersion Revision { get; init; }
        public CollectionRecord Read() => new(Head.Id, Revision.Name, Revision.Slug,
            JsonSerializer.Deserialize<Dictionary<string, string>>(Revision.Payload)!, Revision.Number, Head.Published);
    }

    private IQueryable<Row> Query(string key, bool live) =>
        from head in db.Set<RecordHead>().AsNoTracking()
        join revision in db.Set<RecordVersion>().AsNoTracking() on
            new { RecordId = head.Id, Number = live ? head.Published : head.Draft }
            equals new { revision.RecordId, Number = (int?)revision.Number }
        where head.Collection == key
        select new Row { Head = head, Revision = revision };

    private static IReadOnlyList<CollectionRecord> Page(IQueryable<Row> query, int offset, int count) =>
        query.OrderBy(r => r.Revision.Name).ThenBy(r => r.Head.Id).Skip(offset).Take(count)
            .AsEnumerable().Select(r => r.Read()).ToList();

    public IReadOnlyList<CollectionRecord> Drafts(string key, string query, int offset, int count) =>
        Page(Query(key, false).Where(r => r.Revision.Name.Contains(query) || r.Revision.Slug.Contains(query)), offset, count);

    public CollectionRecord? Draft(string key, Guid id) =>
        Query(key, false).SingleOrDefault(r => r.Head.Id == id)?.Read();

    public CollectionRecord? ById(string key, Guid id) =>
        Query(key, true).SingleOrDefault(r => r.Head.Id == id)?.Read();

    public CollectionRecord? BySlug(string key, string slug) =>
        Query(key, true).SingleOrDefault(r => db.Set<RecordRoute>().Any(route =>
            route.Collection == key && route.Slug == slug && route.RecordId == r.Head.Id))?.Read();

    public IReadOnlyList<CollectionRecord> List(string key, int offset, int count) =>
        Page(Query(key, true), offset, count);

    public IReadOnlyList<CollectionRecord> Search(string key, IReadOnlyList<string> terms, int count)
    {
        var query = Query(key, true);
        // upper() translates on every provider, so matching ignores case even under case-sensitive collations.
        foreach (var term in terms.Select(t => t.ToUpperInvariant()))
            query = query.Where(r => r.Revision.Name.ToUpper().Contains(term));
        return Page(query, 0, count);
    }

    public RecordChange Write(string key, CollectionRecord record, bool publish)
    {
        var id = record.Id == Guid.Empty ? Guid.NewGuid() : record.Id;
        var heads = db.Set<RecordHead>();
        var routes = db.Set<RecordRoute>();
        var head = heads.SingleOrDefault(h => h.Id == id && h.Collection == key);
        if ((head?.Draft ?? 0) != record.Version)
            return new(ChangeStatus.Conflict, id);

        var taken = new RecordChange(ChangeStatus.Invalid, id, "That address belongs to another record or redirect.");
        if (publish)
        {
            var route = routes.SingleOrDefault(r => r.Collection == key && r.Slug == record.Slug);
            if (route != null && route.RecordId != id) return taken;
            if (route == null)
                routes.Add(new RecordRoute { Collection = key, Slug = record.Slug, RecordId = id });
        }
        if (head == null)
        {
            head = new RecordHead { Id = id, Collection = key };
            heads.Add(head);
        }
        head.Draft++;
        if (publish) head.Published = head.Draft;
        db.Add(new RecordVersion
        {
            RecordId = id, Number = head.Draft, Name = record.Name, Slug = record.Slug,
            Payload = JsonSerializer.Serialize(record.Fields)
        });
        if (actor.Id != null)
            db.Audit(actor.Id, publish ? "Record published" : "Record draft saved", $"{key}/{id} v{head.Draft}");
        // One SaveChanges transaction reserves the slug and advances both revision pointers.
        try { db.SaveChanges(); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (heads.Any(h => h.Id == id && h.Draft != record.Version)) return new(ChangeStatus.Conflict, id);
            if (publish && routes.Any(r => r.Collection == key && r.Slug == record.Slug && r.RecordId != id))
                return taken;
            throw;
        }
        return new(ChangeStatus.Success, id);
    }
}

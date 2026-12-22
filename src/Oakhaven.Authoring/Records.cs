using System.Text.RegularExpressions;
using Oakhaven.Core;

namespace Oakhaven.Authoring;

public sealed record RecordChange(ChangeStatus Status, Guid Id, string? Error = null);

public interface IRecordStore
{
    IReadOnlyList<CollectionRecord> Drafts(string key, string query, int offset, int count);
    CollectionRecord? Draft(string key, Guid id);
    RecordChange Write(string key, CollectionRecord record, bool publish);
}

public sealed class RecordAuthoring(PageDefinitions definitions, IRecordStore store, IAuthoringStore pages,
    IMediaLibrary? media = null)
{
    public RecordChange Save(string key, CollectionRecord record, bool publish)
    {
        var schema = definitions.Collection(key);
        if (record.Version < 0 || (record.Id == Guid.Empty) != (record.Version == 0) ||
            record.Fields.Keys.Except(schema.Fields.Select(f => f.Key)).Any())
            return new(ChangeStatus.BadRequest, record.Id);
        if (string.IsNullOrWhiteSpace(record.Name) || record.Name.Length > 120)
            return new(ChangeStatus.Invalid, record.Id, "Enter a name of up to 120 characters.");
        if (record.Slug.Length > 120 || !Regex.IsMatch(record.Slug, @"\A[a-z0-9]+(-[a-z0-9]+)*\z"))
            return new(ChangeStatus.Invalid, record.Id, "Enter a lowercase URL segment using letters, digits and hyphens.");
        if (Field.FirstError(schema.Fields, record.Fields, publish, (id, type) =>
            pages.Find(id) is { Published: not null } target && (type == null ? target.Path != null : target.Type == type),
            publish ? MediaFieldCheck.For(media) : null)
            is string error)
            return new(ChangeStatus.Invalid, record.Id, error);
        return store.Write(key, record, publish);
    }
}

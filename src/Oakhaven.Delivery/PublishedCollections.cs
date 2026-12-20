using Oakhaven.Core;

namespace Oakhaven.Delivery;

/// <summary>A published revision projected by the collection's registered binding.</summary>
public sealed record PublishedRecord<T>(Guid Id, string Slug, int Version, T Model) where T : notnull;

/// <summary>Opens a collection by its stable key and checks its declared model before querying.</summary>
public interface IPublishedCollections
{
    PublishedCollection<T> Open<T>(string key) where T : notnull;
}

public sealed class PublishedCollections(PageDefinitions definitions, IPublishedRecords records) : IPublishedCollections
{
    public PublishedCollection<T> Open<T>(string key) where T : notnull
    {
        var schema = definitions.Collection(key);
        if (schema.ModelType != typeof(T))
            throw new InvalidOperationException($"Collection '{key}' binds {schema.ModelType.FullName}, not {typeof(T).FullName}.");
        return new(schema, records);
    }
}

/// <summary>Request-scoped access to the published revisions of one collection.</summary>
public sealed class PublishedCollection<T> where T : notnull
{
    private readonly CollectionDefinition schema;
    private readonly IPublishedRecords records;

    internal PublishedCollection(CollectionDefinition schema, IPublishedRecords records)
    {
        this.schema = schema;
        this.records = records;
    }

    public PublishedRecord<T>? ById(Guid id) =>
        records.ById(schema.Key, id) is { } row ? Project(row) : null;

    /// <summary>Historic slugs return the current published record and its canonical slug.</summary>
    public PublishedRecord<T>? BySlug(string slug) =>
        records.BySlug(schema.Key, slug) is { } row ? Project(row) : null;

    /// <summary>Returns a name-ordered page, with record ID breaking ties.</summary>
    public IReadOnlyList<PublishedRecord<T>> List(int offset, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        return records.List(schema.Key, offset, count).Select(Project).ToArray();
    }

    private PublishedRecord<T> Project(CollectionRecord row) =>
        new(row.Id, row.Slug, row.Version, (T)schema.Bind(row));
}

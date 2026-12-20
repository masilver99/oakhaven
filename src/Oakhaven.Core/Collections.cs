using System.Text.Json.Serialization;

namespace Oakhaven.Core;

public sealed record CollectionRecord(Guid Id, string Name, string Slug, IReadOnlyDictionary<string, string> Fields,
    int Version = 0, int? Published = null)
{
    public string Value(string key) => Fields.GetValueOrDefault(key, "");
}

public sealed record CollectionDefinition(string Key, string Label, IReadOnlyList<Field> Fields)
{
    [JsonIgnore] public Type ModelType { get; internal init; } = typeof(CollectionRecord);
    [JsonIgnore] public Func<CollectionRecord, object> Bind { get; internal init; } = record => record;
}

public sealed partial class PageDefinitionsBuilder
{
    private readonly List<CollectionDefinition> collections = [];

    public void Collection<T>(string key, string label, Field[] fields, Func<CollectionRecord, T> bind) where T : notnull
    {
        ValidateKey(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentNullException.ThrowIfNull(bind);
        if (key.Length > 100 || collections.Any(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Invalid or duplicate collection '{key}'.");
        collections.Add(new(key, label, ValidateFields(key, fields)) { ModelType = typeof(T), Bind = record => bind(record) });
    }

    public void DynamicPage(string key, string label, string collection, string view, params Field[] fields)
    {
        ValidateKey(collection);
        PageWithView(key, label, view, fields);
        pages[^1] = pages[^1] with { Collection = collection, AllowedChildren = Array.Empty<string>() };
    }
}

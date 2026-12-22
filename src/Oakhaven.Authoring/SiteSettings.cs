using System.Collections.Frozen;
using Oakhaven.Core;

namespace Oakhaven.Authoring;

public sealed record SettingsRevision(int Version, DateTime CreatedUtc, IReadOnlyDictionary<string, string> Overrides);
public sealed record SettingsChange(ChangeStatus Status, string? Error = null);

public interface ISettingsStore
{
    SettingsRevision? Read(string key, int? version = null);
    IReadOnlyList<int> History(string key);
    bool TryAppend(string key, int expected, IReadOnlyDictionary<string, string> overrides);
}

public sealed class SiteSettings(PageDefinitions definitions, ISettingsStore store, IAuthoringStore content,
    IMediaLibrary? media = null) : ISiteSettings
{
    private readonly Dictionary<string, SettingsRevision> current = new();

    public SettingsRevision Current(string key)
    {
        if (!current.TryGetValue(key, out var revision))
            current[key] = revision = store.Read(key) ?? new(0, default, FrozenDictionary<string, string>.Empty);
        return revision;
    }

    public T Get<T>(string key)
    {
        var group = definitions.Settings.Single(s => s.Key == key);
        return (T)group.Bind(group.Effective(Current(key).Overrides));
    }

    public SettingsChange Save(string key, int expected, IReadOnlyDictionary<string, string> overrides)
    {
        var group = definitions.Settings.SingleOrDefault(s => s.Key == key);
        if (group == null) return new(ChangeStatus.NotFound);
        var snapshot = overrides.ToFrozenDictionary(StringComparer.Ordinal);
        // Only media chosen in this save is checked. A code default is not a reference the library can protect,
        // so a draft or trashed default must not block every later save of the group.
        var check = MediaFieldCheck.For(media);
        string? Chosen(Guid id) => snapshot.Values.Any(v => v.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase)) ? check(id) : null;
        if (group.Error(snapshot, (id, type) => content.Find(id) is { Published: not null } item &&
            (type == null ? item.Path != null : type == item.Type), Chosen) is string error)
            return new(ChangeStatus.Invalid, error);
        if (expected < 0 || !store.TryAppend(key, expected, snapshot))
            return new(ChangeStatus.Conflict);
        current.Remove(key);
        if (group.Changed != null)
        {
            try { group.Changed(group.Bind(group.Effective(snapshot))); }
            catch (Exception) { return new(ChangeStatus.Success, "Settings saved, but the change handler failed."); }
        }
        return new(ChangeStatus.Success);
    }
}

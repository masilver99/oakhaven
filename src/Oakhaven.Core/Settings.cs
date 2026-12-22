using System.Collections.Frozen;
using System.Text.Json.Serialization;

namespace Oakhaven.Core;

public sealed record SettingsDefinition(string Key, string Label, string Permission, IReadOnlyList<Field> Fields)
{
    // Deployment defaults and callbacks are never exported in the schema manifest.
    [JsonIgnore] public IReadOnlyDictionary<string, string> Defaults { get; internal init; } = FrozenDictionary<string, string>.Empty;
    [JsonIgnore] public Func<IReadOnlyDictionary<string, string>, object> Bind { get; internal init; } = values => values;
    [JsonIgnore] public Func<object, string?>? Validate { get; internal init; }
    [JsonIgnore] public Action<object>? Changed { get; internal init; }

    public IReadOnlyDictionary<string, string> Effective(IReadOnlyDictionary<string, string> overrides) =>
        Fields.ToFrozenDictionary(f => f.Key, f => overrides.GetValueOrDefault(f.Key, Defaults.GetValueOrDefault(f.Key, "")));

    public string? Error(IReadOnlyDictionary<string, string> overrides, Func<int, string?, bool>? available = null,
        Func<Guid, string?>? media = null)
    {
        if (overrides.Keys.Except(Fields.Select(f => f.Key)).Any()) return "Unknown setting.";
        var values = Effective(overrides);
        return Field.FirstError(Fields, values, true, available, media) ?? Validate?.Invoke(Bind(values));
    }
}

public sealed partial class PageDefinitionsBuilder
{
    private readonly List<SettingsDefinition> settings = [];

    public void Settings<T>(string key, string label, string permission, Field[] fields,
        IReadOnlyDictionary<string, string> defaults, Func<IReadOnlyDictionary<string, string>, T> bind,
        Func<T, string?>? validate = null, Action<T>? changed = null) where T : notnull
    {
        ValidateKey(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentException.ThrowIfNullOrWhiteSpace(permission);
        ArgumentNullException.ThrowIfNull(bind);
        if (key.Length > 128 || fields.Length == 0 || settings.Any(s => s.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Invalid or duplicate settings group '{key}'.");
        var definition = new SettingsDefinition(key, label, permission, ValidateFields(key, fields))
        {
            Defaults = defaults.ToFrozenDictionary(StringComparer.Ordinal),
            Bind = values => bind(values),
            Validate = validate == null ? null : value => validate((T)value),
            Changed = changed == null ? null : value => changed((T)value)
        };
        if (definition.Error(defaults) is string error)
            throw new ArgumentException($"Invalid defaults for '{key}': {error}");
        settings.Add(definition);
    }
}

public interface ISiteSettings
{
    T Get<T>(string key);
}

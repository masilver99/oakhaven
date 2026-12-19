using System.Text.Json;
using System.Text.RegularExpressions;

namespace Oakhaven.Core;

public sealed record Field(string Key, string Label, string Group, string Input = "text", bool Required = false);

public sealed record ContentDefinition(string Key, string Label, IReadOnlyList<Field> Fields,
    string? View, IReadOnlyList<string>? AllowedChildren = null)
{
    public bool Allows(string key) => AllowedChildren is null || AllowedChildren.Contains(key);
}

public sealed record ContentManifest(int Version, IReadOnlyList<ContentDefinition> Types);

public sealed class PageDefinitions
{
    private readonly Dictionary<string, ContentDefinition> byKey;

    internal PageDefinitions(IEnumerable<ContentDefinition> pages)
    {
        Types = Array.AsReadOnly(pages.ToArray());
        Pages = Array.AsReadOnly(Types.Where(t => t.View != null).ToArray());
        foreach (var type in Types)
            foreach (var child in type.AllowedChildren ?? [])
                if (!Types.Any(t => t.Key == child))
                    throw new InvalidOperationException($"Unknown child '{child}' on '{type.Key}'.");
        byKey = Pages.ToDictionary(p => p.Key, StringComparer.Ordinal);
    }

    public IReadOnlyList<ContentDefinition> Types { get; }
    public string Manifest => JsonSerializer.Serialize(new ContentManifest(1, Types));

    public void CheckCompatibility(string json)
    {
        var old = JsonSerializer.Deserialize<ContentManifest>(json);
        if (old?.Version != 1)
            throw new InvalidOperationException("Unsupported definition manifest version.");
        foreach (var previous in old.Types)
        {
            var current = Types.SingleOrDefault(t => t.Key == previous.Key);
            if (current is null || (current.View is null) != (previous.View is null))
                throw new InvalidOperationException($"Migrate content type '{previous.Key}' before changing it.");
            foreach (var field in previous.Fields)
                if (!current.Fields.Any(f => f.Key == field.Key && f.Input == field.Input))
                    throw new InvalidOperationException($"Migrate field '{previous.Key}.{field.Key}' before removing or changing it.");
            foreach (var field in current.Fields.Where(f => f.Required))
                if (!previous.Fields.Any(f => f.Key == field.Key && f.Required))
                    throw new InvalidOperationException($"Backfill '{previous.Key}.{field.Key}' before requiring it.");
        }
    }

    public IReadOnlyList<ContentDefinition> Pages { get; }
    public bool Contains(string key) => byKey.ContainsKey(key);
    public ContentDefinition Get(string key) => byKey.TryGetValue(key, out var page)
        ? page : throw new InvalidOperationException($"Page type '{key}' is not registered.");
}

public sealed class PageDefinitionsBuilder
{
    private readonly List<ContentDefinition> pages = [];

    public void Page(string key, string label, params Field[] extra) =>
        PageWithView(key, label, "/Pages/Shared/_Website.cshtml", extra);

    public void PageWithView(string key, string label, string view, params Field[] extra)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(view);
        Register(key, label, view, [
            new("title", "Page title", "General", Required: true),
            new("description", "Meta description", "SEO", "textarea"),
            ..extra
        ]);
    }

    // Metadata only until the tree supports items without routes.
    public void Content(string key, string label, params Field[] fields) =>
        Register(key, label, null, [..fields]);

    public void AllowChildren(string parent, params string[] keys)
    {
        var index = pages.FindIndex(t => t.Key == parent);
        if (index < 0) throw new ArgumentException($"Unknown parent '{parent}'.");
        pages[index] = pages[index] with { AllowedChildren = Array.AsReadOnly(keys.ToArray()) };
    }

    private void Register(string key, string label, string? view, Field[] fields)
    {
        ValidateKey(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (pages.Any(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Duplicate page key '{key}'.");

        // Form keys are case-insensitive, even though the persisted JSON keys are exact.
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in fields)
        {
            ValidateKey(field.Key);
            ArgumentException.ThrowIfNullOrWhiteSpace(field.Label);
            ArgumentException.ThrowIfNullOrWhiteSpace(field.Group);
            if (!keys.Add(field.Key))
                throw new ArgumentException($"Duplicate field '{field.Key}' on page type '{key}'.");
            if (field.Input is not ("text" or "textarea" or "date" or "time"))
                throw new ArgumentException($"Unsupported field input '{field.Input}' on '{key}.{field.Key}'.");
        }

        pages.Add(new(key, label, Array.AsReadOnly(fields), view));
    }

    public PageDefinitions Build() => !pages.Any(t => t.View != null)
        ? throw new InvalidOperationException("Register at least one page type.")
        : new(pages);

    private static void ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || !Regex.IsMatch(key, @"\A[a-zA-Z0-9][a-zA-Z0-9._-]*\z"))
            throw new ArgumentException($"Invalid definition key '{key}'.");
    }
}

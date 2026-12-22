using System.Text.Json;
using System.Text.RegularExpressions;

namespace Oakhaven.Core;

public sealed record ContentDefinition(string Key, string Label, IReadOnlyList<Field> Fields,
    string? View, IReadOnlyList<string>? AllowedChildren = null, string? Collection = null,
    IReadOnlyList<string>? Blocks = null)
{
    public bool Allows(string key) => AllowedChildren is null || AllowedChildren.Contains(key);

    /// <summary>True when editors may place this widget in the page body.</summary>
    public bool AllowsBlock(string key) => Blocks?.Contains(key) == true;
}

public sealed record ContentManifest(int Version, IReadOnlyList<ContentDefinition> Types, SectionCatalog? Layout = null,
    IReadOnlyList<SettingsDefinition>? Settings = null, IReadOnlyList<CollectionDefinition>? Collections = null,
    IReadOnlyList<MemberGroupDefinition>? Groups = null);

public sealed class PageDefinitions
{
    private readonly Dictionary<string, ContentDefinition> byKey;

    public IReadOnlyList<CollectionDefinition> Collections { get; }
    public CollectionDefinition Collection(string key) => Collections.SingleOrDefault(c => c.Key == key)
        ?? throw new InvalidOperationException($"Unknown collection '{key}'.");

    public SectionCatalog Layout { get; }

    public IReadOnlyList<SettingsDefinition> Settings { get; }

    public IReadOnlyList<MemberGroupDefinition> MemberGroups { get; internal init; } = [];
    public IReadOnlyList<string> ReservedRoutes { get; internal init; } = ["/admin", "/members", "/search", "/media"];
    /// <summary>Named image shapes the site's templates show images in.</summary>
    public IReadOnlyList<ImageCrop> ImageCrops { get; internal init; } = [];
    public ImageCrop? Crop(string key) => ImageCrops.FirstOrDefault(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the path belongs to the host or an app mount rather than the content tree.</summary>
    public bool IsReserved(string path) => ReservedRoutes.Any(prefix =>
        path.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase));

    public bool IsValidAccess(PageAccess? access) => access == null ||
        access.IsValid && access.Groups.All(g => MemberGroups.Any(d => d.Key == g));

    internal PageDefinitions(IEnumerable<ContentDefinition> pages, SectionCatalog layout, IReadOnlyList<SettingsDefinition> settings,
        IReadOnlyList<CollectionDefinition> collections)
    {
        Collections = collections;
        Settings = settings;
        Types = Array.AsReadOnly(pages.ToArray());
        Pages = Array.AsReadOnly(Types.Where(t => t.View != null).ToArray());
        foreach (var type in Types)
            foreach (var child in type.AllowedChildren ?? [])
                if (!Types.Any(t => t.Key == child))
                    throw new InvalidOperationException($"Unknown child '{child}' on '{type.Key}'.");
        byKey = Types.ToDictionary(p => p.Key, StringComparer.Ordinal);
        foreach (var page in Pages.Where(p => p.Collection != null))
        {
            Collection(page.Collection!);
            if (page.AllowedChildren is not { Count: 0 })
                throw new InvalidOperationException("Dynamic pages reserve all child routes.");
        }
        Layout = layout;
        layout.Validate(this);
        foreach (var type in Types.Where(t => t.Blocks is { Count: > 0 }))
            foreach (var key in type.Blocks!)
                if (!layout.Widgets.Any(w => w.Key == key))
                    throw new InvalidOperationException($"Unknown block '{key}' on '{type.Key}'.");
        foreach (var field in Types.SelectMany(t => t.Fields).Concat(layout.Widgets.SelectMany(w => w.Fields))
                     .Concat(settings.SelectMany(s => s.Fields)).Concat(collections.SelectMany(c => c.Fields)))
            ValidateTargets(field);
    }

    private void ValidateTargets(Field field)
    {
        if (field.TargetType is string type) Get(type);
        foreach (var child in field.Children ?? []) ValidateTargets(child);
    }

    public IReadOnlyList<ContentDefinition> Types { get; }
    public string Manifest => JsonSerializer.Serialize(new ContentManifest(1, Types, Layout, Settings, Collections, MemberGroups));

    public void CheckCompatibility(string json)
    {
        var old = JsonSerializer.Deserialize<ContentManifest>(json);
        if (old?.Version != 1)
            throw new InvalidOperationException("Unsupported definition manifest version.");
        if (old.Types == null || !old.Types.Any(t => t.View != null))
            throw new InvalidOperationException("The baseline manifest has no page types.");
        foreach (var previous in old.Collections ?? [])
        {
            var current = Collection(previous.Key);
            if (previous.Fields.Any(f => !current.Fields.Any(c => c.AcceptsPrevious(f))) ||
                current.Fields.Any(f => f.Required && !previous.Fields.Any(c => c.Key == f.Key && c.Required)))
                throw new InvalidOperationException($"Migrate collection '{previous.Key}' before changing its contract.");
        }
        foreach (var group in old.Settings ?? [])
        {
            var current = Settings.SingleOrDefault(s => s.Key == group.Key);
            if (current == null || group.Fields.Any(f => !current.Fields.Any(c => c.AcceptsPrevious(f))))
                throw new InvalidOperationException($"Migrate settings group '{group.Key}' before changing its contract.");
        }
        foreach (var group in old.Groups ?? [])
            if (!MemberGroups.Any(g => g.Key == group.Key))
                throw new InvalidOperationException($"Migrate member group '{group.Key}' before removing it.");
        foreach (var position in old.Layout?.Positions ?? [])
            if (!Layout.Positions.Any(p => p.Key == position.Key))
                throw new InvalidOperationException($"Migrate position '{position.Key}' before removing it.");
        foreach (var section in old.Layout?.Sections ?? [])
        {
            var current = Layout.Sections.SingleOrDefault(s => s.Key == section.Key);
            if (current == null || current.Version != section.Version || current.Maximum < section.Maximum ||
                section.Widgets.Except(current.Widgets).Any())
                throw new InvalidOperationException($"Migrate section '{section.Key}' before changing its contract.");
        }
        foreach (var widget in old.Layout?.Widgets ?? [])
        {
            var current = Layout.Widgets.SingleOrDefault(w => w.Key == widget.Key);
            if (current == null || current.Version != widget.Version || current.SourceType != widget.SourceType ||
                (current.Maximum ?? 50) < (widget.Maximum ?? 50) ||
                widget.Fields.Any(f => !current.Fields.Any(c => c.AcceptsPrevious(f))) ||
                current.Fields.Any(f => f.Required && !widget.Fields.Any(c => c.Key == f.Key && c.Required)))
                throw new InvalidOperationException($"Migrate widget '{widget.Key}' before changing its contract.");
        }
        foreach (var previous in old.Types)
        {
            var current = Types.SingleOrDefault(t => t.Key == previous.Key);
            if (current is null || current.Collection != previous.Collection || (current.View is null) != (previous.View is null))
                throw new InvalidOperationException($"Migrate content type '{previous.Key}' before changing it.");
            if ((previous.Blocks ?? []).Except(current.Blocks ?? []).Any())
                throw new InvalidOperationException($"Migrate the body blocks of '{previous.Key}' before removing one.");
            foreach (var field in previous.Fields)
                if (!current.Fields.Any(f => f.AcceptsPrevious(field)))
                    throw new InvalidOperationException($"Migrate field '{previous.Key}.{field.Key}' before removing or changing it.");
            foreach (var field in current.Fields.Where(f => f.Required))
                if (!previous.Fields.Any(f => f.Key == field.Key && f.Required))
                    throw new InvalidOperationException($"Backfill '{previous.Key}.{field.Key}' before requiring it.");
        }
    }

    public IReadOnlyList<ContentDefinition> Pages { get; }
    public bool Contains(string key) => byKey.ContainsKey(key);
    public ContentDefinition Get(string key) => byKey.TryGetValue(key, out var page)
        ? page : throw new InvalidOperationException($"Content type '{key}' is not registered.");
}

public sealed partial class PageDefinitionsBuilder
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

    public void Content(string key, string label, params Field[] fields) =>
        Register(key, label, null, [..fields]);

    public void AllowChildren(string parent, params string[] keys)
    {
        var index = pages.FindIndex(t => t.Key == parent);
        if (index < 0) throw new ArgumentException($"Unknown parent '{parent}'.");
        pages[index] = pages[index] with { AllowedChildren = Array.AsReadOnly(keys.ToArray()) };
    }

    /// <summary>
    /// Lets editors add these registered widgets to the body of a page type, in any order. Later calls replace the list.
    /// The same widget can also appear in layout sections.
    /// </summary>
    public void AllowBlocks(string pageType, params string[] widgets)
    {
        var index = pages.FindIndex(t => t.Key == pageType);
        if (index < 0) throw new ArgumentException($"Unknown page type '{pageType}'.");
        if (pages[index].View == null) throw new ArgumentException($"'{pageType}' has no page body.");
        if (widgets.Length == 0 || widgets.Distinct().Count() != widgets.Length)
            throw new ArgumentException($"Provide distinct block keys for '{pageType}'.");
        pages[index] = pages[index] with { Blocks = Array.AsReadOnly(widgets.ToArray()) };
    }

    private void Register(string key, string label, string? view, Field[] fields)
    {
        ValidateKey(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (pages.Any(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Duplicate page key '{key}'.");

        pages.Add(new(key, label, ValidateFields(key, fields), view));
    }

    internal static IReadOnlyList<Field> ValidateFields(string key, IReadOnlyList<Field> fields, int depth = 0)
    {
        // Form keys are case-insensitive, even though the persisted JSON keys are exact.
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in fields)
        {
            ValidateKey(field.Key);
            ArgumentException.ThrowIfNullOrWhiteSpace(field.Label);
            if (depth == 0) ArgumentException.ThrowIfNullOrWhiteSpace(field.Group);
            if (!keys.Add(field.Key))
                throw new ArgumentException($"Duplicate field '{field.Key}' on page type '{key}'.");
        }
        return Array.AsReadOnly(fields.Select(f => f.Freeze(f.Group, depth)).ToArray());
    }

    public PageDefinitions Build() => !pages.Any(t => t.View != null)
        ? throw new InvalidOperationException("Register at least one page type.")
        : new(pages, new(Array.AsReadOnly(positions.ToArray()), Array.AsReadOnly(sections.ToArray()),
            Array.AsReadOnly(widgets.ToArray())), Array.AsReadOnly(settings.ToArray()), Array.AsReadOnly(collections.ToArray()))
        {
            MemberGroups = Array.AsReadOnly(groups.ToArray()),
            ReservedRoutes = Array.AsReadOnly(reserved.ToArray()),
            ImageCrops = Array.AsReadOnly(crops.ToArray())
        };

    private static void ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || !Regex.IsMatch(key, @"\A[a-zA-Z0-9][a-zA-Z0-9._-]*\z"))
            throw new ArgumentException($"Invalid definition key '{key}'.");
    }
}

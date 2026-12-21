using System.Text.Json.Serialization;

namespace Oakhaven.Core;

public sealed record SectionPosition(string Key, string Label);
public sealed record SectionDefinition(string Key, string Label, string View, int Version,
    int Maximum, IReadOnlyList<string> Widgets);
public sealed record WidgetDefinition(string Key, string Label, string View, int Version,
    IReadOnlyList<Field> Fields, string? SourceType, int? Maximum)
{
    [JsonIgnore] public Func<WidgetData, object> Bind { get; internal init; } = data => data;
    [JsonIgnore] internal Func<WidgetData, string?>? ValidateSettings { get; init; }
}

public sealed record WidgetData(IReadOnlyDictionary<string, string> Values, IReadOnlyDictionary<string, string>? Source)
{
    public string Value(string key) => Values.GetValueOrDefault(key, "");
}

public sealed record SectionInstance(Guid Id, string Type, int Version, string Position,
    string Label, IReadOnlyList<WidgetInstance> Widgets,
    bool Descendants = false, bool Override = false, bool Hidden = false, double? Rank = null);
public sealed record WidgetInstance(Guid Id, string Type, int Version,
    IReadOnlyDictionary<string, string> Values, int? SourceId = null);

public sealed partial class PageDefinitionsBuilder
{
    private readonly List<SectionPosition> positions = [];
    private readonly List<SectionDefinition> sections = [];
    private readonly List<WidgetDefinition> widgets = [];

    public void Position(string key, string label)
    {
        CheckRegistration(key, label, positions.Select(p => p.Key));
        positions.Add(new(key, label));
    }

    public void Section(string key, string label, string view, string[] allowedWidgets,
        int maximum = 5, int version = 1)
    {
        CheckRegistration(key, label, sections.Select(s => s.Key));
        ArgumentException.ThrowIfNullOrWhiteSpace(view);
        if (version < 1 || maximum is < 1 or > 50 || allowedWidgets.Length == 0 ||
            allowedWidgets.Distinct().Count() != allowedWidgets.Length)
            throw new ArgumentException($"Invalid section configuration for '{key}'.");
        sections.Add(new(key, label, view, version, maximum, Array.AsReadOnly(allowedWidgets.ToArray())));
    }

    public void Widget(string key, string label, string view, Field[] fields,
        string? sourceType = null, int? maximum = null, int version = 1)
    {
        CheckRegistration(key, label, widgets.Select(w => w.Key));
        ArgumentException.ThrowIfNullOrWhiteSpace(view);
        if (version < 1 || maximum is < 1 or > 50 || (fields.Length == 0 && sourceType == null))
            throw new ArgumentException($"Invalid widget configuration for '{key}'.");
        widgets.Add(new(key, label, view, version, ValidateFields(key, fields), sourceType, maximum));
    }

    // Bind only developer-declared fields. Bindings must also accept incomplete drafts.
    public void Widget<T>(string key, string label, string view, Field[] fields,
        Func<WidgetData, T> bind, Func<T, string?>? validate = null,
        int? maximum = null, int version = 1) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(bind);
        Widget(key, label, view, fields, maximum: maximum, version: version);
        widgets[^1] = widgets[^1] with
        {
            Bind = data => bind(data),
            ValidateSettings = validate == null ? null : data => validate(bind(data))
        };
    }

    private static void CheckRegistration(string key, string label, IEnumerable<string> keys)
    {
        ValidateKey(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (keys.Contains(key, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException($"Duplicate registration '{key}'.");
    }
}

public sealed record SectionCatalog(IReadOnlyList<SectionPosition> Positions,
    IReadOnlyList<SectionDefinition> Sections, IReadOnlyList<WidgetDefinition> Widgets)
{
    public SectionDefinition Section(string key) => Sections.Single(s => s.Key == key);
    public WidgetDefinition Widget(string key) => Widgets.Single(w => w.Key == key);

    internal void Validate(PageDefinitions definitions)
    {
        if (Sections.Count > 0 && Positions.Count == 0)
            throw new InvalidOperationException("Register layout positions before using sections.");
        foreach (var section in Sections)
            foreach (var key in section.Widgets)
                if (!Widgets.Any(w => w.Key == key))
                    throw new InvalidOperationException($"Unknown widget '{key}' in section '{section.Key}'.");
        foreach (var widget in Widgets)
            if (widget.SourceType is string type && definitions.Get(type).View != null)
                throw new InvalidOperationException($"Widget '{widget.Key}' requires a non-routable source.");
    }

    /// <summary>Checks the stored shape of a document's sections and body blocks against this catalog.</summary>
    public bool Accepts(Document document, ContentDefinition type)
    {
        var routed = type.View != null;
        var instances = document.Sections ?? [];
        if (instances.Count > 50 || (!routed && instances.Count > 0)) return false;
        var ids = new HashSet<Guid> { Guid.Empty };
        foreach (var item in instances)
        {
            if (item is null || !ids.Add(item.Id) || item.Label is null or { Length: > 90 } ||
                !Positions.Any(p => p.Key == item.Position)) return false;
            var section = Sections.FirstOrDefault(s => s.Key == item.Type);
            if (section == null || item.Version != section.Version || item.Widgets == null ||
                item.Widgets.Count > section.Maximum ||
                (item.Hidden && (!item.Override || item.Widgets.Count != 0)) ||
                (item.Rank is double rank && (!double.IsFinite(rank) || Math.Abs(rank) > 1e12))) return false;
            if (!AcceptsWidgets(item.Widgets, section.Widgets.Contains, ids)) return false;
        }
        return document.Body.Count <= 50 && (routed || document.Body.Count == 0) &&
            AcceptsWidgets(document.Body, type.AllowsBlock, ids);
    }

    private bool AcceptsWidgets(IReadOnlyList<WidgetInstance> items, Func<string, bool> allowed, HashSet<Guid> ids)
    {
        foreach (var block in items)
        {
            if (block is null || !ids.Add(block.Id) || block.Type is null || !allowed(block.Type)) return false;
            var widget = Widget(block.Type);
            if (block.Version != widget.Version || block.Values == null ||
                block.Values.Any(v => v.Value is null or { Length: > 10000 } || !widget.Fields.Any(f => f.Key == v.Key)) ||
                block.SourceId is <= 0 || (widget.SourceType == null && block.SourceId != null)) return false;
        }
        foreach (var group in items.GroupBy(w => w.Type))
            if (Widget(group.Key).Maximum is int limit && group.Count() > limit) return false;
        return true;
    }

    // Body blocks first, so an editor sees problems in the main content before the surrounding layout.
    private IEnumerable<(string Name, WidgetInstance Item)> Placed(Document document) =>
        document.Body.Select((item, index) => ($"Blocks / {index + 1}", item))
            .Concat((document.Sections ?? []).SelectMany(section => section.Widgets.Select(item =>
                (string.IsNullOrWhiteSpace(section.Label) ? Section(section.Type).Label : section.Label, item))));

    public string? FieldError(Document document, bool publishing = false, Func<int, string?, bool>? available = null,
        Func<Guid, string?>? media = null)
    {
        foreach (var (name, item) in Placed(document))
        {
            var widget = Widget(item.Type);
            if (Field.FirstError(widget.Fields, item.Values, publishing, available, media) is string error)
                return $"{name} / {widget.Label} / {error}";
        }
        return null;
    }

    public string? PublishError(Document document, Func<int, string, bool> available)
    {
        foreach (var (name, item) in Placed(document))
        {
            var widget = Widget(item.Type);
            foreach (var field in widget.Fields)
                if (field.Required && string.IsNullOrWhiteSpace(item.Values.GetValueOrDefault(field.Key)))
                    return $"Complete {name} / {widget.Label} / {field.Label} before publishing.";
            if (widget.ValidateSettings?.Invoke(new(item.Values, null)) is string error)
                return $"{name} / {widget.Label}: {error}";
            if (widget.SourceType is string source && (item.SourceId is not int id || !available(id, source)))
                return $"Choose a published source for {name} / {widget.Label}.";
        }
        return null;
    }
}

using Oakhaven.Core;

namespace Oakhaven.Delivery;

public sealed record PublishedPage(string Type, int? ParentId, Document Content, int Revision = 0, string? Path = null);
public sealed record PublishedDescendant(int Id, string Path, PublishedPage Page);
public sealed record PageLink(string Path, string Title)
{
    /// <summary>Effective audience of the destination. Hiding a link is a convenience; the destination enforces it.</summary>
    public AccessRequirement Access { get; init; } = AccessRequirement.Public;
}
public sealed record SiteView(string Type, Document Content, string Banner, IReadOnlyList<PageLink> Links)
{
    public string? DirectoryPath { get; init; }
    public object? CurrentRecord { get; init; }
    public string? RedirectPath { get; init; }
    public AccessRequirement Access { get; init; } = AccessRequirement.Public;
    public IReadOnlyList<SectionView> Sections { get; init; } = [];
    /// <summary>The page body's blocks, bound and in order. Empty blocks are left out.</summary>
    public IReadOnlyList<WidgetView> Body { get; init; } = [];
    public IEnumerable<SectionView> At(string position) => Sections.Where(s => s.Position == position);
}

public sealed record SectionView(string Position, string View, IReadOnlyList<WidgetView> Widgets);
public sealed record WidgetView(string View, object Model);

public sealed record PublishedItem(int Id, string Type, IReadOnlyDictionary<string, string> Fields);

public interface IPublishedContent
{
    PublishedItem? Get(int id, string type);
}

public interface IPublishedPageStore
{
    string? ResolveLink(string value) => Oakhaven.Core.Field.TryPage(value, out var id)
        ? ById(id)?.Path : Oakhaven.Core.Field.IsWebAddress(value) ? value : null;
    PublishedPage? ByPath(string path);
    PublishedPage? ById(int id);
    IReadOnlyList<PageLink> Navigation();
    IReadOnlyList<PublishedDescendant> Descendants(string path);

    /// <summary>Every page with a route and a published revision. Search and sitemaps read this.</summary>
    IReadOnlyList<PublishedDescendant> Routed();

    /// <summary>The node that used to live at exactly this path, if a move left a redirect.</summary>
    int? Redirect(string path);
}

public interface IPublishedPages
{
    SiteView? Get(string path);

    /// <summary>
    /// The audience of the deepest published page on the path. Callers use it before answering 404, so a missing child
    /// of a restricted branch reveals nothing to a visitor who cannot open that branch.
    /// </summary>
    AccessRequirement AccessFor(string path);

    /// <summary>
    /// The current address for a path a moved branch used to have, or null. Matches the longest redirected prefix, so
    /// descendants and record pages follow their directory. Returns only targets that resolve to a published page.
    /// </summary>
    string? Redirect(string path);
}

public interface IPagePreview
{
    IReadOnlyList<string> Affected(int id, Document working, string path);
    IReadOnlyList<ResolvedSection> Inherited(int? parentId);
    AccessRequirement InheritedAccess(int? parentId);
    SiteView Build(string type, int? parentId, Document content);
}

public sealed class PublishedPages(IPublishedPageStore store, PageViewBuilder views,
    PageDefinitions? definitions = null, IPublishedRecords? records = null) : IPublishedPages
{
    public SiteView? Get(string path)
    {
        var normalized = "/" + path.Trim('/').ToLowerInvariant();
        var page = store.ByPath(normalized);
        if (page != null)
            return views.Build(page.Type, page.ParentId, page.Content) with
            {
                DirectoryPath = normalized, Access = views.InheritedAccess(page.ParentId).And(page.Content.Access)
            };

        var split = normalized.LastIndexOf('/');
        if (split <= 0 || store.ByPath(normalized[..split]) is not { } directory ||
            definitions?.Get(directory.Type).Collection is not string key ||
            records?.BySlug(key, normalized[(split + 1)..]) is not { } record) return null;
        var root = normalized[..split];
        return views.Build(directory.Type, directory.ParentId, directory.Content) with
        {
            DirectoryPath = root,
            Access = views.InheritedAccess(directory.ParentId).And(directory.Content.Access),
            CurrentRecord = definitions.Collection(key).Bind(record),
            RedirectPath = record.Slug == normalized[(split + 1)..] ? null : root + "/" + record.Slug
        };
    }

    public string? Redirect(string path)
    {
        var current = "/" + path.Trim('/').ToLowerInvariant();
        // Several moves can chain. A small hop limit keeps a corrupted table from looping.
        for (var hop = 0; hop < 5; hop++)
        {
            string? next = null;
            for (var prefix = current; prefix.Length > 1; prefix = prefix[..Math.Max(1, prefix.LastIndexOf('/'))])
                if (store.Redirect(prefix) is int id && store.ById(id)?.Path is string target)
                {
                    next = target + current[prefix.Length..];
                    break;
                }
            if (next == null || next == current) return null;
            if (Get(next) != null) return next;
            current = next;
        }
        return null;
    }

    public AccessRequirement AccessFor(string path)
    {
        var normalized = "/" + path.Trim('/').ToLowerInvariant();
        while (true)
        {
            if (store.ByPath(normalized) is { } page)
                return views.InheritedAccess(page.ParentId).And(page.Content.Access);
            var split = normalized.LastIndexOf('/');
            if (normalized == "/") return AccessRequirement.Public;
            normalized = split <= 0 ? "/" : normalized[..split];
        }
    }
}

// The editor supplies the working document. All shared inputs come from published revisions.
public sealed class PageViewBuilder(IPublishedPageStore store, PageDefinitions definitions, IPublishedContent shared) : IPagePreview
{
    private Stack<LayoutLayer> Ancestors(int? parentId)
    {
        var chain = new Stack<LayoutLayer>();
        var seen = new HashSet<int>();
        while (parentId is int id && store.ById(id) is { } page)
        {
            if (!seen.Add(id)) throw new InvalidOperationException("Cycle in the content tree.");
            chain.Push(new(id, page.Revision, page.Content));
            parentId = page.ParentId;
        }
        return chain;
    }

    public IReadOnlyList<ResolvedSection> Inherited(int? parentId) =>
        LayoutResolver.Resolve(Ancestors(parentId)).Sections;

    public AccessRequirement InheritedAccess(int? parentId) =>
        Ancestors(parentId).Aggregate(AccessRequirement.Public, (access, layer) => access.And(layer.Content.Access));

    public IReadOnlyList<string> Affected(int id, Document working, string path)
    {
        if (store.ById(id) is not { } live) return [];
        var affected = new List<string>();
        var ancestors = Ancestors(live.ParentId).ToList();
        var pages = store.Descendants(path).ToLookup(d => d.Page.ParentId);
        var index = ancestors.Count;
        ancestors.Add(new(id, live.Revision, live.Content));
        Visit(id);
        return affected;

        void Visit(int parent)
        {
            foreach (var child in pages[parent])
            {
                var page = child.Page;
                ancestors[index] = new(id, live.Revision, live.Content);
                var before = LayoutResolver.Resolve(ancestors, page.Content);
                ancestors[index] = new(id, live.Revision, working);
                var after = LayoutResolver.Resolve(ancestors, page.Content);
                if (before.Banner != after.Banner || !Signature(before).SequenceEqual(Signature(after)))
                    affected.Add(child.Path);
                ancestors.Add(new(child.Id, page.Revision, page.Content));
                Visit(child.Id);
                ancestors.RemoveAt(ancestors.Count - 1);
            }
        }

        static IEnumerable<string> Signature(ResolvedLayout layout) =>
            layout.Sections.Select(s => System.Text.Json.JsonSerializer.Serialize(new
            {
                s.Section.Id, s.Section.Position, s.Section.Type, s.Section.Widgets
            }));
    }

    public SiteView Build(string type, int? parentId, Document content)
    {
        var layout = LayoutResolver.Resolve(Ancestors(parentId), content);
        var sources = new Dictionary<(int, string), PublishedItem?>();

        var sections = new List<SectionView>();
        foreach (var resolved in layout.Sections)
        {
            var section = resolved.Section;
            var widgets = Bind(section.Widgets, sources);
            if (widgets.Count > 0)
                sections.Add(new(section.Position, definitions.Layout.Section(section.Type).View, widgets));
        }
        return new(type, content, layout.Banner, store.Navigation())
        {
            Sections = sections,
            Body = Bind(content.Body, sources)
        };
    }

    private List<WidgetView> Bind(IEnumerable<WidgetInstance> items, Dictionary<(int, string), PublishedItem?> sources)
    {
        var widgets = new List<WidgetView>();
        foreach (var widget in items)
        {
            var definition = definitions.Layout.Widget(widget.Type);
            PublishedItem? source = null;
            if (definition.SourceType is string key)
            {
                if (widget.SourceId is not int sourceId) continue;
                if (!sources.TryGetValue((sourceId, key), out source))
                    sources[(sourceId, key)] = source = shared.Get(sourceId, key);
                if (source == null) continue;
            }
            else if (widget.Values.Values.All(string.IsNullOrWhiteSpace)) continue;
            widgets.Add(new(definition.View, definition.Bind(new(widget.Values, source?.Fields))));
        }
        return widgets;
    }
}

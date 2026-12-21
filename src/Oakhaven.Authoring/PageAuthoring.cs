using System.Text.RegularExpressions;
using Oakhaven.Core;

namespace Oakhaven.Authoring;

public sealed class PageAuthoring(IAuthoringStore store, PageDefinitions definitions, IMediaLibrary? media = null) : IPageAuthoring
{
    public PageDraft? GetDraft(int id) => store.GetDraft(id);
    public IReadOnlyList<TreeEntry> Tree() => store.Tree();

    public PageChange CreateDraft(int parentId, string title, string? slug, string type)
    {
        if (string.IsNullOrEmpty(type) || !definitions.Contains(type) || store.Find(parentId) is not { } parent ||
            !definitions.Get(parent.Type).Allows(type))
            return new(ChangeStatus.BadRequest);

        if (string.IsNullOrWhiteSpace(title) || title.Length > 90)
            return new(ChangeStatus.Invalid, Error: "Enter a name of up to 90 characters.");

        if (definitions.Get(type).View is null)
        {
            if (!string.IsNullOrEmpty(slug))
                return new(ChangeStatus.BadRequest);
            var item = new Document(new Dictionary<string, string>(), [], ItemName: title.Trim());
            return new(ChangeStatus.Success, store.TryCreate(parentId, null, type, item)
                ?? throw new InvalidOperationException("Could not create content."));
        }

        if (parent.Path is null || !Regex.IsMatch(slug ?? "", @"\A[a-z0-9]+(-[a-z0-9]+)*\z"))
            return new(ChangeStatus.Invalid, Error: "Enter a title and a valid URL segment.");

        var path = parent.Path.TrimEnd('/') + "/" + slug;
        if (definitions.IsReserved(path))
            return new(ChangeStatus.Invalid, Error: "That URL is reserved by the website or an installed app.");
        if (path.Length > 255)
            return new(ChangeStatus.Invalid, Error: "The full page path must be at most 255 characters.");
        var content = new Document(new Dictionary<string, string> { ["title"] = title.Trim() }, []);
        return store.TryCreate(parentId, path, type, content) is int id
            ? new(ChangeStatus.Success, id)
            : new(ChangeStatus.Invalid, Error: "That URL is already in use.");
    }

    public IReadOnlyList<TrashEntry> Trash() => store.Trashed();

    public PageChange MoveToTrash(int id, int expected)
    {
        if (store.Find(id) is not { } page) return new(ChangeStatus.NotFound);
        if (page.ParentId is null) return new(ChangeStatus.Invalid, Error: "The home page cannot be moved to Trash.");
        if (page.Draft != expected) return new(ChangeStatus.Conflict);
        var branch = store.Branch(id);
        var references = store.ReferencesTo(branch.ToHashSet());
        if (references.Count > 0)
            return new(ChangeStatus.Invalid, Error: "Remove or change these references first: " +
                string.Join(", ", references.Take(8)) + (references.Count > 8 ? $" and {references.Count - 8} more" : "") + ".");
        return store.TryTrash(id, expected, branch) ? new(ChangeStatus.Success, page.ParentId) : new(ChangeStatus.Conflict);
    }

    public PageChange Restore(int id)
    {
        if (store.Trashed().SingleOrDefault(t => t.Page.Id == id) is not { } entry) return new(ChangeStatus.NotFound);
        // An app installed since the move may own one of these paths now.
        if (entry.Paths.FirstOrDefault(definitions.IsReserved) is string reserved)
            return new(ChangeStatus.Invalid, Error: $"{reserved} is now reserved by the website or an installed app.");
        return store.TryRestore(id)
            ? new(ChangeStatus.Success, id)
            : new(ChangeStatus.Invalid, Error: "Restore the parent page first.");
    }

    public PageChange DeleteForever(int id) => store.TryPurge(id) switch
    {
        null => new(ChangeStatus.NotFound),
        { Blocking.Count: > 0 } blocked => new(ChangeStatus.Invalid,
            Error: "Give these staff members access elsewhere first, because this branch is all they can edit: " +
                string.Join(", ", blocked.Blocking) + "."),
        _ => new(ChangeStatus.Success, id)
    };

    public PageChange Move(int id, int expected, int parentId, string? segment = null)
    {
        if (store.Find(id) is not { } page) return new(ChangeStatus.NotFound);
        if (page.ParentId is null) return new(ChangeStatus.Invalid, Error: "The home page cannot move.");
        if (page.Draft != expected) return new(ChangeStatus.Conflict);
        if (store.Find(parentId) is not { } parent) return new(ChangeStatus.NotFound);
        if (store.Branch(id).Contains(parentId))
            return new(ChangeStatus.Invalid, Error: "A page cannot move inside itself or its descendants.");
        if (!definitions.Get(parent.Type).Allows(page.Type) || page.Path != null && parent.Path == null)
            return new(ChangeStatus.Invalid,
                Error: $"{definitions.Get(parent.Type).Label} cannot contain {definitions.Get(page.Type).Label}.");

        string? path = null;
        if (page.Path is null)
        {
            if (!string.IsNullOrEmpty(segment)) return new(ChangeStatus.BadRequest);
            if (parentId == page.ParentId) return new(ChangeStatus.Invalid, Error: "Choose a different parent.");
        }
        else
        {
            segment = string.IsNullOrEmpty(segment) ? page.Path[(page.Path.LastIndexOf('/') + 1)..] : segment;
            if (!Regex.IsMatch(segment, @"\A[a-z0-9]+(-[a-z0-9]+)*\z"))
                return new(ChangeStatus.Invalid, Error: "Enter a valid URL segment.");
            path = parent.Path!.TrimEnd('/') + "/" + segment;
            if (path == page.Path) return new(ChangeStatus.Invalid, Error: "Choose a different parent or URL segment.");
            // A published page under an unpublished parent would have a live URL nothing links to.
            if (page.Published != null && parent.Published == null)
                return new(ChangeStatus.Invalid, Error: "Publish the new parent first.");
        }
        return store.TryMove(id, expected, parentId, path) switch
        {
            MoveOutcome.Moved => new(ChangeStatus.Success, id),
            MoveOutcome.PathTaken => new(ChangeStatus.Invalid, Error: "That URL, or one beneath it, is already in use. Pages in Trash keep their URLs."),
            MoveOutcome.PathReserved => new(ChangeStatus.Invalid, Error: "That URL is reserved by the website or an installed app."),
            MoveOutcome.PathTooLong => new(ChangeStatus.Invalid, Error: "A page path in this branch would exceed 255 characters."),
            _ => new(ChangeStatus.Conflict)
        };
    }

    public PageChange Unpublish(int id, int expected)
    {
        if (store.Find(id) is not { } page) return new(ChangeStatus.NotFound);
        if (page.ParentId is null) return new(ChangeStatus.Invalid, Error: "The home page cannot be unpublished.");
        if (page.Draft != expected) return new(ChangeStatus.Conflict);
        if (page.Published is null) return new(ChangeStatus.Invalid, Error: "This is not published.");
        var branch = store.Branch(id);
        var references = store.ReferencesTo(branch.ToHashSet());
        if (references.Count > 0)
            return new(ChangeStatus.Invalid, Error: "Remove or change these references first: " +
                string.Join(", ", references.Take(8)) + (references.Count > 8 ? $" and {references.Count - 8} more" : "") + ".");
        return store.TryUnpublish(id, expected, branch) ? new(ChangeStatus.Success, id) : new(ChangeStatus.Conflict);
    }

    public PageChange Duplicate(int id)
    {
        if (store.GetDraft(id) is not { } source) return new(ChangeStatus.NotFound);
        var page = source.Page;
        if (page.ParentId is not int parentId || store.Find(parentId) is not { } parent)
            return new(ChangeStatus.Invalid, Error: "The home page cannot be duplicated.");
        if (!definitions.Get(parent.Type).Allows(page.Type))
            return new(ChangeStatus.Invalid,
                Error: $"{definitions.Get(parent.Type).Label} no longer accepts {definitions.Get(page.Type).Label}.");

        var title = Copy(source.Content.Title);
        if (page.Path is null)
            return store.TryCreate(parentId, null, page.Type, source.Content with { ItemName = title }) is int item
                ? new(ChangeStatus.Success, item)
                : throw new InvalidOperationException("Could not create content.");

        var content = source.Content with
        {
            Fields = new Dictionary<string, string>(source.Content.Fields) { ["title"] = title }
        };
        var stem = page.Path[(page.Path.LastIndexOf('/') + 1)..];
        var prefix = page.Path[..(page.Path.LastIndexOf('/') + 1)];
        for (var attempt = 1; attempt <= 50; attempt++)
        {
            var suffix = attempt == 1 ? "-copy" : $"-copy-{attempt}";
            var path = prefix + stem + suffix;
            if (path.Length > 255) path = prefix + stem[..Math.Max(1, stem.Length - (path.Length - 255))].TrimEnd('-') + suffix;
            if (definitions.IsReserved(path)) continue;
            if (store.TryCreate(parentId, path, page.Type, content) is int copy) return new(ChangeStatus.Success, copy);
        }
        return new(ChangeStatus.Invalid, Error: "No free URL was found for the copy. Rename earlier copies first.");
    }

    private static string Copy(string title)
    {
        const string suffix = " (copy)";
        var trimmed = title.Trim();
        return (trimmed.Length + suffix.Length > 90 ? trimmed[..(90 - suffix.Length)].TrimEnd() : trimmed) + suffix;
    }

    public PageChange Save(int id, int expected, Document content, bool publish) =>
        Write(id, expected, content, publish, layoutOnly: false);

    public PageChange PublishLayout(int id, int expected, Document content) =>
        Write(id, expected, content, publish: true, layoutOnly: true);

    private PageChange Write(int id, int expected, Document content, bool publish, bool layoutOnly)
    {
        if (store.Find(id) is not { } page)
            return new(ChangeStatus.NotFound);

        var schema = definitions.Get(page.Type);
        if (!content.HasValidStructure() || !definitions.Layout.Accepts(content, schema.View != null) ||
            !definitions.IsValidAccess(content.Access) || schema.View == null && content.Access != null ||
            content.Fields.Keys.Except(schema.Fields.Select(f => f.Key)).Any())
            return new(ChangeStatus.BadRequest);

        var targets = new Dictionary<int, PageInfo?>();
        bool Available(int target, string? type)
        {
            if (!targets.TryGetValue(target, out var item))
                targets[target] = item = store.Find(target);
            return item?.Published != null && (type == null ? item.Path != null : item.Type == type);
        }

        if (Field.FirstError(schema.Fields, content.Fields, available: Available) is string fieldError)
            return new(ChangeStatus.Invalid, Error: fieldError);
        if (definitions.Layout.FieldError(content, available: Available) is string widgetError)
            return new(ChangeStatus.Invalid, Error: widgetError, LayoutError: true);

        if (layoutOnly && (schema.View is null || page.Published == null))
            return new(ChangeStatus.BadRequest);

        if (schema.View is null)
        {
            if (content.Blocks.Count != 0 || content.BannerMode != "inherit" || content.Banner != "")
                return new(ChangeStatus.BadRequest);
            if (string.IsNullOrWhiteSpace(content.ItemName) || content.ItemName.Length > 90)
                return new(ChangeStatus.Invalid, Error: "Enter a name of up to 90 characters.");
        }
        else if (content.ItemName != null)
            return new(ChangeStatus.BadRequest);

        if (string.IsNullOrWhiteSpace(content.Title))
            return new(ChangeStatus.Invalid, Error: "A page title is required.");

        if (publish)
        {
            if (definitions.Layout.PublishError(content, Available) is string error)
                return new(ChangeStatus.Invalid, Error: error, LayoutError: true);
            var missing = schema.Fields
                .Where(f => f.Required && string.IsNullOrWhiteSpace(content.Value(f.Key)))
                .Select(f => $"{f.Group} / {f.Label}").ToList();
            if (!layoutOnly && missing.Count > 0)
                return new(ChangeStatus.Invalid, Error: "Complete these fields before publishing — " + string.Join(", ", missing));
            var mediaCheck = MediaFieldCheck.For(media);
            if (!layoutOnly && Field.FirstError(schema.Fields, content.Fields, publishing: true, media: mediaCheck) is string rowError)
                return new(ChangeStatus.Invalid, Error: rowError);
            if (definitions.Layout.FieldError(content, publishing: true, media: mediaCheck) is string layoutError)
                return new(ChangeStatus.Invalid, Error: layoutError, LayoutError: true);
            if (!layoutOnly && page.ParentId is int parent && store.Find(parent)?.Published is null)
                return new(ChangeStatus.Invalid, Error: "Publish the parent first.");
            if (content.BannerMode == "custom" && string.IsNullOrWhiteSpace(content.Banner))
                return new(ChangeStatus.Invalid, Error: "Enter the announcement or choose another layout option.", LayoutError: true);
        }

        var saved = layoutOnly
            ? store.TryPublishLayout(id, expected, content)
            : store.TryAppend(id, expected, content, publish);
        return saved
            ? new(ChangeStatus.Success, id)
            : new(ChangeStatus.Conflict);
    }
}

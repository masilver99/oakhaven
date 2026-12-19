using System.Text.RegularExpressions;
using Oakhaven.Core;

namespace Oakhaven.Authoring;

public sealed class PageAuthoring(IAuthoringStore store, PageDefinitions definitions) : IPageAuthoring
{
    public PageDraft? GetDraft(int id) => store.GetDraft(id);
    public IReadOnlyList<TreeEntry> Tree() => store.Tree();

    public PageChange CreateDraft(int parentId, string title, string slug, string type)
    {
        if (string.IsNullOrEmpty(type) || !definitions.Contains(type) || store.Find(parentId) is not { } parent ||
            !definitions.Get(parent.Type).Allows(type))
            return new(ChangeStatus.BadRequest);

        if (string.IsNullOrWhiteSpace(title) || title.Length > 90 || slug == "admin" ||
            !Regex.IsMatch(slug ?? "", @"\A[a-z0-9]+(-[a-z0-9]+)*\z"))
            return new(ChangeStatus.Invalid, Error: "Enter a title and a valid URL segment.");

        var path = parent.Path.TrimEnd('/') + "/" + slug;
        if (path.Length > 255)
            return new(ChangeStatus.Invalid, Error: "The full page path must be at most 255 characters.");
        var content = new Document(new Dictionary<string, string> { ["title"] = title.Trim() }, []);
        return store.TryCreate(parentId, path, type, content) is int id
            ? new(ChangeStatus.Success, id)
            : new(ChangeStatus.Invalid, Error: "That URL is already in use.");
    }

    public PageChange Save(int id, int expected, Document content, bool publish)
    {
        if (store.Find(id) is not { } page)
            return new(ChangeStatus.NotFound);

        var schema = definitions.Get(page.Type);
        if (!content.HasValidStructure() || content.Fields.Keys.Except(schema.Fields.Select(f => f.Key)).Any())
            return new(ChangeStatus.BadRequest);

        if (string.IsNullOrWhiteSpace(content.Title))
            return new(ChangeStatus.Invalid, Error: "A page title is required.");

        if (publish)
        {
            var missing = schema.Fields
                .Where(f => f.Required && string.IsNullOrWhiteSpace(content.Value(f.Key)))
                .Select(f => $"{f.Group} / {f.Label}").ToList();
            if (missing.Count > 0)
                return new(ChangeStatus.Invalid, Error: "Complete these fields before publishing — " + string.Join(", ", missing));
            if (page.ParentId is int parent && store.Find(parent)?.Published is null)
                return new(ChangeStatus.Invalid, Error: "Publish the parent first.");
            if (content.BannerMode == "custom" && string.IsNullOrWhiteSpace(content.Banner))
                return new(ChangeStatus.Invalid, Error: "Enter the announcement or choose another layout option.");
        }

        return store.TryAppend(id, expected, content, publish)
            ? new(ChangeStatus.Success, id)
            : new(ChangeStatus.Conflict);
    }
}

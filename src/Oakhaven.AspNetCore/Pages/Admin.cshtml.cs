using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Delivery;

namespace Oakhaven.AspNetCore.Pages;

public sealed class AdminModel(
    IPageAuthoring authoring, IPublishedRecords records, IPagePreview preview, PageDefinitions definitions,
    IPublishedPageStore published, IOptions<AdminOptions> options) : PageModel
{
    private IReadOnlyList<TreeEntry>? tree;

    public IReadOnlyList<CollectionRecord> Samples(string key) => records.List(key, 0, 100);
    public bool HasCollections => definitions.Collections.Any(c => User.CanManageCollection(c.Key));
    public string SiteName => options.Value.SiteName;
    public PageInfo Current { get; private set; } = null!;
    public Document Doc { get; private set; } = null!;
    private IReadOnlyList<TreeEntry>? all;
    private IReadOnlyList<TreeEntry> All => all ??= authoring.Tree();
    public IReadOnlyList<TreeEntry> Tree => tree ??= User.AccessibleTree(All);
    public IReadOnlyList<ContentDefinition> ContentTypes => definitions.Types;
    public IEnumerable<string> ChildTypes(PageInfo parent) =>
        definitions.Types.Where(t => (parent.Path != null || t.View == null) &&
            definitions.Get(parent.Type).Allows(t.Key)).Select(t => t.Key);

    public IEnumerable<(TreeEntry Entry, int Depth)> Branches()
    {
        var visible = Tree.Select(row => row.Page.Id).ToHashSet();
        var children = Tree.ToLookup(row => row.Page.ParentId is int id && visible.Contains(id) ? (int?)id : null);
        IEnumerable<(TreeEntry, int)> Walk(int? parent, int depth)
        {
            foreach (var row in children[parent].OrderBy(row => row.Page.Path == null).ThenBy(row => row.Page.Path).ThenBy(row => row.Page.Id))
            {
                yield return (row, depth);
                foreach (var child in Walk(row.Page.Id, depth + 1))
                    yield return child;
            }
        }
        return Walk(null, 0);
    }
    public IReadOnlyList<ResolvedSection> Inherited => preview.Inherited(Current.ParentId);
    public AccessRequirement InheritedAccess => preview.InheritedAccess(Current.ParentId);
    public IReadOnlyList<MemberGroupDefinition> Groups => definitions.MemberGroups;
    public int Descendants => DescendantsOf(Current);
    public int DescendantsOf(PageInfo page) => page.Path is string path
        ? All.Count(t => t.Page.Path?.StartsWith(path.TrimEnd('/') + "/", StringComparison.Ordinal) == true) : 0;
    /// <summary>The confirmation shown before moving a page or content item to Trash.</summary>
    public string TrashPrompt(PageInfo page)
    {
        if (definitions.Get(page.Type).View == null) return "Move this content to Trash?";
        var below = DescendantsOf(page);
        return $"Move this page{(below > 0 ? $" and {below} descendant page{(below == 1 ? "" : "s")}" : "")} to Trash? It leaves the website immediately.";
    }
    public SectionCatalog Catalog => definitions.Layout;
    public ContentDefinition Schema => definitions.Get(Current.Type);
    public string ErrorTab { get; private set; } = "Properties";
    /// <summary>Set when a move would change the branch's audience and needs explicit confirmation.</summary>
    public bool ConfirmAudience { get; private set; }
    /// <summary>The parent a refused move asked for, so confirming it does not need choosing again.</summary>
    public int? RequestedParent { get; private set; }

    /// <summary>Accessible parents that may hold the current node, excluding its own branch.</summary>
    public IEnumerable<TreeEntry> MoveTargets()
    {
        var branch = new HashSet<int> { Current.Id };
        foreach (var (row, _) in Branches())
            if (row.Page.ParentId is int parent && branch.Contains(parent)) branch.Add(row.Page.Id);
        return Tree.Where(t => !branch.Contains(t.Page.Id) && definitions.Get(t.Page.Type).Allows(Current.Type) &&
            (Current.Path == null || t.Page.Path != null));
    }
    public string? Error { get; private set; }
    public int Expected { get; private set; }

    public IActionResult OnGet(int? id)
    {
        if (id == null && Tree.Count == 0 && HasCollections) return RedirectToPage("/Database");
        id ??= Tree.FirstOrDefault(row => row.Page.Path == options.Value.InitialPath)?.Page.Id
            ?? Tree.FirstOrDefault()?.Page.Id;
        if (id is null || !Tree.Any(t => t.Page.Id == id) || authoring.GetDraft(id.Value) is not { } draft)
            return NotFound();

        Current = draft.Page;
        Expected = Current.Draft;
        Doc = draft.Content;
        return Page();
    }

    public IActionResult OnPostTrash(int id, int version)
    {
        // Moving to Trash takes pages off the website, so it needs the same right as publishing.
        if (!User.CanPublish()) return StatusCode(403);
        if (!Tree.Any(t => t.Page.Id == id)) return NotFound();
        var result = authoring.MoveToTrash(id, version);
        switch (result.Status)
        {
            case ChangeStatus.Success:
                return RedirectToPage(new { id = result.PageId, notice = "Moved to Trash." });
            case ChangeStatus.Invalid when authoring.GetDraft(id) is { } draft:
                Current = draft.Page;
                Expected = Current.Draft;
                Doc = draft.Content;
                Error = result.Error;
                Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
                return Page();
            case ChangeStatus.Conflict:
                return StatusCode(409, "The page changed. Reload the editor before trying again.");
            default:
                return NotFound();
        }
    }

    public IActionResult OnPostMove(int id, int version, int moveParent, string? moveSegment, bool confirmAudience)
    {
        // A move changes live URLs, so it needs the same right as publishing, over both locations.
        if (!User.CanPublish()) return StatusCode(403);
        if (!Tree.Any(t => t.Page.Id == id) || !Tree.Any(t => t.Page.Id == moveParent) ||
            authoring.GetDraft(id) is not { } draft) return NotFound();
        Current = draft.Page;
        Expected = Current.Draft;
        Doc = draft.Content;
        IActionResult Refuse(string error)
        {
            Error = error;
            Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            return Page();
        }

        if (Current.Path != null && moveParent != Current.ParentId)
        {
            // The live rule moves with the page; only the inherited part changes.
            var own = published.ById(id)?.Content.Access;
            var before = preview.InheritedAccess(Current.ParentId).And(own).Describe(Groups);
            var after = preview.InheritedAccess(moveParent).And(own).Describe(Groups);
            if (before != after && !confirmAudience)
            {
                ConfirmAudience = true;
                RequestedParent = moveParent;
                return Refuse($"Moving changes who can open this branch, from “{before}” to “{after}”. " +
                    "Tick Confirm audience change and move again.");
            }
        }
        var result = authoring.Move(id, version, moveParent, string.IsNullOrWhiteSpace(moveSegment) ? null : moveSegment.Trim());
        return result.Status switch
        {
            ChangeStatus.Success => RedirectToPage(new { id, notice = "Moved. The old address now redirects." }),
            ChangeStatus.Invalid => Refuse(result.Error!),
            ChangeStatus.Conflict => StatusCode(409, "The page changed. Reload the editor before trying again."),
            ChangeStatus.BadRequest => BadRequest(),
            _ => NotFound()
        };
    }

    public IActionResult OnPostPublish(int id, int version)
    {
        if (!User.CanPublish()) return StatusCode(403);
        if (!Tree.Any(t => t.Page.Id == id) || authoring.GetDraft(id) is not { } draft) return NotFound();
        if (draft.Page.Draft != version) return StatusCode(409, "The page changed. Reload the editor before trying again.");
        var result = authoring.Save(id, version, draft.Content, publish: true);
        return result.Status switch
        {
            ChangeStatus.Success => RedirectToPage(new { id,
                notice = definitions.Get(draft.Page.Type).View == null ? "Content published." : "Page published." }),
            ChangeStatus.Invalid => Refused(id, result.Error!, result.LayoutError ? "Layout" : "Properties"),
            ChangeStatus.Conflict => StatusCode(409, "The page changed. Reload the editor before trying again."),
            ChangeStatus.NotFound => NotFound(),
            _ => BadRequest()
        };
    }

    public IActionResult OnPostUnpublish(int id, int version)
    {
        // Unpublishing takes pages off the website, so it needs the same right as publishing.
        if (!User.CanPublish()) return StatusCode(403);
        if (!Tree.Any(t => t.Page.Id == id)) return NotFound();
        var result = authoring.Unpublish(id, version);
        return result.Status switch
        {
            ChangeStatus.Success => RedirectToPage(new { id, notice = "Unpublished. The draft is kept." }),
            ChangeStatus.Invalid => Refused(id, result.Error!),
            ChangeStatus.Conflict => StatusCode(409, "The page changed. Reload the editor before trying again."),
            _ => NotFound()
        };
    }

    public IActionResult OnPostDuplicate(int id)
    {
        if (!Tree.Any(t => t.Page.Id == id)) return NotFound();
        var result = authoring.Duplicate(id);
        return result.Status switch
        {
            ChangeStatus.Success => RedirectToPage(new { id = result.PageId, notice = "Copy created as a draft." }),
            ChangeStatus.Invalid => Refused(id, result.Error!),
            _ => NotFound()
        };
    }

    /// <summary>Shows the node's editor with the reason an action from the content tree was refused.</summary>
    private IActionResult Refused(int id, string error, string tab = "Properties")
    {
        if (authoring.GetDraft(id) is not { } draft) return NotFound();
        Current = draft.Page;
        Expected = Current.Draft;
        Doc = draft.Content;
        Error = error;
        ErrorTab = tab;
        Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        return Page();
    }

    /// <summary>The confirmation shown before unpublishing a page or content item.</summary>
    public string UnpublishPrompt(PageInfo page)
    {
        if (definitions.Get(page.Type).View == null) return "Unpublish this content? Its draft is kept.";
        var below = All.Count(t => t.Page.Published != null && page.Path != null &&
            t.Page.Path?.StartsWith(page.Path.TrimEnd('/') + "/", StringComparison.Ordinal) == true);
        return $"Unpublish this page{(below > 0 ? $" and {below} published descendant page{(below == 1 ? "" : "s")}" : "")}? " +
            "It leaves the website immediately. Drafts are kept.";
    }

    public IActionResult OnPostCreate(int parent, string title, string? slug, string type)
    {
        if (!Tree.Any(t => t.Page.Id == parent)) return NotFound();
        var result = authoring.CreateDraft(parent, title, slug, type);
        return result.Status switch
        {
            ChangeStatus.Success => RedirectToPage(new { id = result.PageId, notice = "Draft created." }),
            ChangeStatus.Invalid => RedirectToPage(new { id = parent, notice = result.Error }),
            _ => BadRequest()
        };
    }

    public IActionResult OnPost(int id, int version, string operation)
    {
        if (operation is "publish" or "layout" && !User.CanPublish()) return StatusCode(403);
        if (!Tree.Any(t => t.Page.Id == id) || authoring.GetDraft(id) is not { } draft)
            return NotFound();

        Current = draft.Page;
        Expected = version;
        var form = Request.Form;
        string Get(string key) => form[key].ToString().Trim();
        var fields = Schema.Fields.ToDictionary(f => f.Key, f => Get("field." + f.Key));
        var headings = form["heading"];
        var bodies = form["body"];
        if (headings.Count != bodies.Count)
            return BadRequest();

        var blocks = Enumerable.Range(0, headings.Count)
            .Select(i => new TextBlock(headings[i] ?? "", bodies[i] ?? "")).ToList();
        if (Schema.View == null && (operation == "preview" || blocks.Count != 0 ||
            form.ContainsKey("bannerMode") || form.ContainsKey("banner")))
            return BadRequest();
        var sections = draft.Content.Sections;
        if (form.ContainsKey("sections"))
        {
            if (Schema.View == null) return BadRequest();
            try
            {
                sections = JsonSerializer.Deserialize<SectionInstance[]>(Get("sections"));
                if (sections == null) return BadRequest();
            }
            catch (JsonException) { return BadRequest(); }
        }
        // Only member managers may change an audience. Other staff carry the stored rule forward unchanged.
        var access = draft.Content.Access;
        if (form.ContainsKey("accessMode"))
        {
            if (Schema.View == null || !User.CanManageMembers()) return StatusCode(403);
            var groups = form["accessGroup"].Select(g => g ?? "").Distinct(StringComparer.Ordinal).ToArray();
            switch (Get("accessMode"))
            {
                case "inherit": access = null; break;
                case "members": access = new([]); break;
                case "groups" when groups.Length > 0 && groups.All(g => Groups.Any(d => d.Key == g)):
                    access = new(groups.Order(StringComparer.Ordinal).ToArray()); break;
                case "groups":
                    Error = "Choose at least one member group, or choose another audience.";
                    ErrorTab = "Access";
                    Doc = draft.Content;
                    Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
                    return Page();
                default: return BadRequest();
            }
        }
        Doc = Schema.View == null
            ? new(fields, [], ItemName: Get("itemName"))
            : new(fields, blocks, Get("bannerMode"), Get("banner"), Sections: sections, Access: access);
        if (!Doc.HasValidStructure() || !Catalog.Accepts(Doc, Schema.View != null))
            return BadRequest();

        if (operation == "preview")
        {
            bool Available(int target, string? type) => All.Any(t => t.Page.Id == target &&
                t.Page.Published != null && (type == null ? t.Page.Path != null : t.Page.Type == type));
            if ((Field.FirstError(Schema.Fields, fields, available: Available) ??
                Catalog.FieldError(Doc, available: Available)) is string error)
                return new JsonResult(new { error }) { StatusCode = 422 };
            var site = preview.Build(Current.Type, Current.ParentId, Doc) with { DirectoryPath = Current.Path };
            if (Get("sample") is { Length: > 0 } sample)
            {
                if (Schema.Collection is not string key || !User.CanManageCollection(key) || !Guid.TryParse(sample, out var recordId) ||
                    records.ById(key, recordId) is not { } record) return NotFound();
                site = site with { CurrentRecord = definitions.Collection(key).Bind(record) };
            }
            return Partial(Schema.View!, site);
        }
        if (operation == "impact" && Current.Path is string path)
            return new JsonResult(preview.Affected(id, Doc, path));
        if (operation is not ("save" or "publish" or "layout"))
            return BadRequest();

        var publish = operation == "publish";
        var result = operation == "layout"
            ? authoring.PublishLayout(id, version, Doc)
            : authoring.Save(id, version, Doc, publish);
        switch (result.Status)
        {
            case ChangeStatus.Success:
                return RedirectToPage(new { id, notice = operation == "layout" ? "Layout published." : publish ? (Schema.View == null ? "Content published." : "Page published.") : "Draft saved." });
            case ChangeStatus.Invalid:
                if (result.LayoutError) ErrorTab = "Layout";
                Error = result.Error;
                return Page();
            case ChangeStatus.Conflict:
                return StatusCode(409, "The page changed. Reload the editor before trying again.");
            case ChangeStatus.NotFound:
                return NotFound();
            default:
                return BadRequest();
        }
    }
}

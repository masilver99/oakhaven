using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Delivery;

namespace Oakhaven.AspNetCore.Pages;

public sealed class AdminModel(
    IPageAuthoring authoring, IPagePreview preview, PageDefinitions definitions, IOptions<AdminOptions> options) : PageModel
{
    private IReadOnlyList<TreeEntry>? tree;

    public string SiteName => options.Value.SiteName;
    public PageInfo Current { get; private set; } = null!;
    public Document Doc { get; private set; } = null!;
    public IReadOnlyList<TreeEntry> Tree => tree ??= authoring.Tree();
    public IReadOnlyList<ContentDefinition> PageTypes => definitions.Pages;
    public ContentDefinition Schema => definitions.Get(Current.Type);
    public string? Error { get; private set; }
    public int Expected { get; private set; }

    public IActionResult OnGet(int? id)
    {
        id ??= Tree.FirstOrDefault(row => row.Page.Path == options.Value.InitialPath)?.Page.Id
            ?? Tree.FirstOrDefault()?.Page.Id;
        if (id is null || authoring.GetDraft(id.Value) is not { } draft)
            return NotFound();

        Current = draft.Page;
        Expected = Current.Draft;
        Doc = draft.Content;
        return Page();
    }

    public IActionResult OnPostCreate(int parent, string title, string slug, string type)
    {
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
        if (authoring.GetDraft(id) is not { } draft)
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
        Doc = new(fields, blocks, Get("bannerMode"), Get("banner"));
        if (!Doc.HasValidStructure())
            return BadRequest();

        if (operation == "preview")
            return Partial(Schema.View!, preview.Build(Current.Type, Current.ParentId, Doc));
        if (operation is not ("save" or "publish"))
            return BadRequest();

        var publish = operation == "publish";
        var result = authoring.Save(id, version, Doc, publish);
        switch (result.Status)
        {
            case ChangeStatus.Success:
                return RedirectToPage(new { id, notice = publish ? "Page published." : "Draft saved." });
            case ChangeStatus.Invalid:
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

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Delivery;

namespace Oakhaven.AspNetCore.Pages;

public sealed class DatabaseModel(PageDefinitions definitions, IRecordStore records, RecordAuthoring author,
    IPageAuthoring content, IPublishedPages pages) : PageModel
{
    public IReadOnlyList<CollectionDefinition> Collections => definitions.Collections.Where(c => User.CanManageCollection(c.Key)).ToArray();
    public CollectionDefinition Schema { get; private set; } = null!;
    public CollectionRecord? Record { get; private set; }
    public IReadOnlyList<CollectionRecord> Rows { get; private set; } = [];
    public string? Error { get; private set; }
    public int Number { get; private set; }
    public string Search { get; private set; } = "";
    private IReadOnlyList<TreeEntry>? tree;
    public bool HasContent => Tree.Count > 0;
    private IReadOnlyList<TreeEntry> Tree => tree ??= User.AccessibleTree(content.Tree());
    public IEnumerable<object> Targets => Tree.Where(t => t.Page.Published != null)
        .Select(t => new { t.Page.Id, t.Page.Type, t.Page.Path, t.Title });
    public IEnumerable<PageInfo> Directories => Tree.Select(t => t.Page)
        .Where(p => p.Published != null && definitions.Get(p.Type).Collection == Schema.Key);

    public IActionResult OnGet(string? key, Guid? id, bool create, string? q, int number = 1)
    {
        if (!ModelState.IsValid || number is < 1 or > 100000) return BadRequest();
        if (Collections.FirstOrDefault(c => key == null || c.Key == key) is not { } schema) return NotFound();
        Schema = schema;
        if (id.HasValue)
        {
            Record = records.Draft(schema.Key, id.Value);
            if (Record == null) return NotFound();
        }
        else if (create) Record = new(Guid.Empty, "", "", new Dictionary<string, string>());
        else
        {
            Search = q?.Trim() ?? "";
            Number = number;
            Rows = records.Drafts(schema.Key, Search, (number - 1) * 20, 21);
        }
        return Page();
    }

    public IActionResult OnGetPreview(string key, Guid id, int directory)
    {
        if (Collections.FirstOrDefault(c => c.Key == key) is not { } schema) return NotFound();
        Schema = schema;
        if (Directories.FirstOrDefault(p => p.Id == directory)?.Path is not string path ||
            pages.Get(path) is not { } site || records.Draft(key, id) is not { } draft) return NotFound();
        return Partial(definitions.Get(site.Type).View!, site with { CurrentRecord = schema.Bind(draft) });
    }

    public IActionResult OnPost(string key, Guid id, int version, string operation)
    {
        if (operation == "publish" && !User.CanPublish()) return StatusCode(403);
        if (!ModelState.IsValid || operation is not ("save" or "publish")) return BadRequest();
        if (Collections.FirstOrDefault(c => c.Key == key) is not { } schema) return NotFound();
        Schema = schema;
        string Read(string name) => Request.Form[name].ToString().Trim();
        Record = new(id, Read("name"), Read("slug"), schema.Fields.ToDictionary(f => f.Key, f => Read("field." + f.Key)), version);
        var result = author.Save(key, Record, operation == "publish");
        if (result.Status == ChangeStatus.Success)
            return RedirectToPage(new { key, id = result.Id });
        if (result.Status == ChangeStatus.Conflict) return StatusCode(409, "Record changed. Reload before saving.");
        if (result.Status != ChangeStatus.Invalid) return BadRequest();
        Error = result.Error;
        return Page();
    }
}

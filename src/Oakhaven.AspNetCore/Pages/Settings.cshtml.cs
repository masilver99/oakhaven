using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Authoring;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore.Pages;

public sealed class SettingsModel(PageDefinitions definitions, SiteSettings settings, ISettingsStore store,
    IPageAuthoring content, SettingsAccess access) : PageModel
{
    public List<SettingsDefinition> Groups { get; } = [];
    public SettingsDefinition Group { get; private set; } = null!;
    public SettingsRevision Current { get; private set; } = null!;
    public SettingsRevision Selected { get; private set; } = null!;
    public IReadOnlyList<int> History => store.History(Group.Key);
    public IEnumerable<object> Targets => content.Tree().Where(t => t.Page.Published != null)
        .Select(t => new { t.Page.Id, t.Page.Type, t.Page.Path, t.Title });
    public string? Error { get; private set; }

    private async Task<IActionResult?> Load(string? key)
    {
        Groups.AddRange(await access.AllowedAsync(User));

        if (key != null && !definitions.Settings.Any(s => s.Key == key)) return NotFound();
        var selected = Groups.FirstOrDefault(s => key == null || s.Key == key);
        if (selected == null) return StatusCode(403);
        Group = selected;
        Current = Selected = settings.Current(Group.Key);
        return null;
    }

    public async Task<IActionResult> OnGetAsync(string? key, int? revision)
    {
        if (await Load(key) is { } failure) return failure;
        if (revision.HasValue)
        {
            if (store.Read(Group.Key, revision) is not { } old) return NotFound();
            Selected = old;
        }
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string key, int version, string operation)
    {
        if (!ModelState.IsValid || string.IsNullOrEmpty(key) || operation is not ("save" or "reset"))
            return BadRequest();
        if (await Load(key) is { } failure) return failure;
        var values = new Dictionary<string, string>();
        if (operation == "save")
        {
            foreach (var field in Group.Fields)
            {
                if (!Request.Form.ContainsKey("override." + field.Key)) continue;
                var value = Request.Form["field." + field.Key];
                if (value.Count != 1) return BadRequest();
                values.Add(field.Key, value.ToString().Trim());
            }
        }
        var result = settings.Save(Group.Key, version, values);
        if (result.Status == ChangeStatus.Conflict)
            return StatusCode(409, "Settings changed. Reload before saving.");
        if (result.Status == ChangeStatus.Success)
            return RedirectToPage(new { key, saved = true, warning = result.Error != null });
        Error = result.Error;
        Selected = Current with { Overrides = values };
        return Page();
    }
}

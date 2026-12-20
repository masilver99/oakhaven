using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Authoring;

namespace Oakhaven.AspNetCore.Pages;

public sealed class RedirectsModel(RedirectAuthoring redirects, IPageAuthoring authoring) : PageModel
{
    public IReadOnlyList<RedirectEntry> Entries { get; private set; } = [];
    public IReadOnlyList<TreeEntry> Targets { get; private set; } = [];
    public string? Error { get; private set; }
    public string? Notice { get; private set; }
    [BindProperty] public string? Path { get; set; }
    [BindProperty] public int Target { get; set; }

    private void Load()
    {
        Entries = redirects.List();
        Targets = authoring.Tree().Where(t => t.Page is { Path: not null, Published: not null }).ToList();
    }

    public IActionResult OnGet()
    {
        if (!User.CanManageRedirects()) return StatusCode(StatusCodes.Status403Forbidden);
        Load();
        return Page();
    }

    public IActionResult OnPostAdd()
    {
        if (!User.CanManageRedirects()) return StatusCode(StatusCodes.Status403Forbidden);
        var result = redirects.Add(Path, Target);
        Load();
        if (result.Status == ChangeStatus.Success)
        {
            Notice = "Redirect added.";
            Path = null;
            ModelState.Clear();
            return Page();
        }
        Error = result.Error;
        Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        return Page();
    }

    public IActionResult OnPostRemove(string path)
    {
        if (!User.CanManageRedirects()) return StatusCode(StatusCodes.Status403Forbidden);
        if (!redirects.Remove(path)) return NotFound();
        Load();
        Notice = $"Removed {path}. It answers 404 unless a page uses it.";
        return Page();
    }
}

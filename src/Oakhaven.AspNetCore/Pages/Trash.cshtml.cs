using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Authoring;

namespace Oakhaven.AspNetCore.Pages;

public sealed class TrashModel(IPageAuthoring authoring) : PageModel
{
    public IReadOnlyList<TrashEntry> Entries { get; private set; } = [];
    public string? Error { get; private set; }

    private IReadOnlyList<TrashEntry> Visible() => User.AccessibleTrash(authoring.Tree(), authoring.Trash());

    public void OnGet() => Entries = Visible();

    public IActionResult OnPostRestore(int id)
    {
        if (!User.CanPublish()) return StatusCode(StatusCodes.Status403Forbidden);
        if (!Visible().Any(t => t.Page.Id == id)) return NotFound();
        var result = authoring.Restore(id);
        if (result.Status == ChangeStatus.Success)
            return Redirect($"/admin/{id}?notice=Restored%20from%20Trash.");
        if (result.Status != ChangeStatus.Invalid) return NotFound();
        Error = result.Error;
        Entries = Visible();
        Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        return Page();
    }
}

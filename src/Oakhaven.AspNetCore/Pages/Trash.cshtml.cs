using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Authoring;

namespace Oakhaven.AspNetCore.Pages;

public sealed class TrashModel(IPageAuthoring authoring) : PageModel
{
    public IReadOnlyList<TrashEntry> Entries { get; private set; } = [];
    public string? Error { get; private set; }
    public string? Notice { get; private set; }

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

    public IActionResult OnPostDelete(int id, string? confirm)
    {
        if (!User.CanDeleteForever()) return StatusCode(StatusCodes.Status403Forbidden);
        if (Visible().SingleOrDefault(t => t.Page.Id == id) is not { } entry) return NotFound();
        // The confirmation is the branch title typed back, so a stray click or replayed form cannot delete.
        if (!string.Equals(confirm?.Trim(), entry.Title.Trim(), StringComparison.Ordinal))
        {
            Error = $"Type the title “{entry.Title}” to delete it forever.";
            Entries = Visible();
            Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            return Page();
        }
        var result = authoring.DeleteForever(id);
        if (result.Status == ChangeStatus.Invalid)
        {
            Error = result.Error;
            Entries = Visible();
            Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            return Page();
        }
        if (result.Status != ChangeStatus.Success) return NotFound();
        var others = entry.Count - 1;
        Notice = others == 0 ? $"Deleted “{entry.Title}” forever."
            : $"Deleted “{entry.Title}” and {others} item{(others == 1 ? "" : "s")} beneath it forever.";
        Entries = Visible();
        return Page();
    }
}

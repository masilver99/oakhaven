using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.Mvc;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore.Pages;

public sealed partial class MediaLibraryModel
{
    public async Task<IActionResult> OnPostQueueAsync(IFormFile? file, string? alt, Guid? destination)
    {
        var result = await OnPostUploadAsync(file, alt, destination);
        return result is LocalRedirectResult redirect
            ? new JsonResult(new { saved = true, url = redirect.Url })
            // Show() marks validation failures 422 for the page. The queue reports them as handled results.
            : new JsonResult(new { saved = false, message = Error ?? "Upload failed." }) { StatusCode = StatusCodes.Status200OK };
    }

    private bool ClearCopies(Guid id)
    {
        try { renditions.Forget(id); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private bool Cleanup(Guid id)
    {
        try
        {
            files.Delete(id);
            if (!ClearCopies(id)) return false;
            library.CleanupCompleted(id);
            return true;
        }
        // The row is already gone, so a failure here only leaves the ID pending for another retry.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Data.Common.DbException) { return false; }
    }

    public IActionResult OnPostRetryCleanup()
    {
        if (!User.CanDeleteForever()) return StatusCode(403);
        var pending = library.PendingCleanup();
        var failed = pending.Count(id => !Cleanup(id));
        var notice = failed == 0 ? $"Storage cleanup finished for {pending.Count} file{(pending.Count == 1 ? "" : "s")}."
            : $"Storage cleanup still pending for {failed} of {pending.Count} files. Check the data folder permissions and retry.";
        return LocalRedirect(QueryHelpers.AddQueryString("/admin/media?Trash=true", "notice", notice));
    }

    public IActionResult OnPostPurge(Guid id, int version, string? confirm)
    {
        if (!User.CanDeleteForever()) return StatusCode(403);
        if (library.GetTrashed(id) is not {} file) return NotFound();
        if (!string.Equals(confirm, file.FileName, StringComparison.Ordinal))
            return Show(error: "Type the file name to confirm permanent deletion.", selected: id);
        var result = library.Purge(id, version);
        if (result != MediaChange.Saved)
            return Show(error: result == MediaChange.InUse ? UsageMessage(id) : "File changed. Reload before deleting.", selected: id);
        var message = Cleanup(id) ? "Permanently deleted." : "Deleted. Storage cleanup needs a retry.";
        return LocalRedirect(Link(notice: message));
    }

    // One explicit ID and version per request gives each item its own transaction and failure result.
    public IActionResult OnPostBatch(Guid id, int version, string operation, Guid? destination)
    {
        if (operation != "edit" && !User.CanPublish()) return StatusCode(403);
        if (!ModelState.IsValid || operation is not ("edit" or "review" or "trash" or "restore")) return BadRequest();
        JsonResult Reply(bool saved, string message) => new(new { saved, message });
        var file = operation == "restore" ? library.GetTrashed(id) : library.Get(id);
        if (file == null) return Reply(false, "File no longer available.");
        if (file.Version != version) return Reply(false, "File changed. Reload and reselect it.");
        if (operation == "review")
            return library.UsedBy(id).Count > 0 ? Reply(false, UsageMessage(id)) : Reply(true, "Eligible");

        MediaChange result;
        if (operation == "trash") result = library.Delete(id, version);
        else if (operation == "restore") result = library.Restore(id, version);
        else
        {
            string? Value(string key, string? current) => Request.Form[key + "Mode"].ToString() switch
            {
                "set" => Request.Form[key].ToString().Trim(),
                "clear" => null,
                _ => current
            };
            var title = Value("title", file.Title);
            var description = Value("description", file.Description);
            var alt = Value("alt", file.Alt);
            if (title is { Length: 0 or > 200 } || description is { Length: 0 or > 2000 } || alt is { Length: > 250 } ||
                (Request.Form["altMode"] == "set" && string.IsNullOrWhiteSpace(alt)))
                return Reply(false, "Enter a value for Set, or choose Clear. Check field lengths.");

            var folder = Request.Form.ContainsKey("destination") ? destination : file.FolderId;
            string? tags = null;
            if (Request.Form.ContainsKey("addTags") || Request.Form.ContainsKey("removeTags"))
            {
                static string[] Split(string text) => text.Normalize().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                var existing = library.TagsFor([id]).GetValueOrDefault(id) ?? [];
                tags = string.Join(",", existing.Concat(Split(Request.Form["addTags"].ToString()))
                    .Except(Split(Request.Form["removeTags"].ToString()), StringComparer.OrdinalIgnoreCase));
            }
            result = library.Update(id, version, alt ?? "", file.Audience, file.Published,
                new(title, description), new(folder, tags));
        }

        if (result == MediaChange.Saved && operation == "trash" && !ClearCopies(id))
            return Reply(true, "Moved to Trash. Cache cleanup incomplete.");
        return result switch
        {
            MediaChange.Saved => Reply(true, operation switch
            {
                "restore" => "Restored as draft", "trash" => "Moved to Trash", _ => "Saved"
            }),
            MediaChange.InUse => Reply(false, UsageMessage(id)),
            MediaChange.InvalidPlacement => Reply(false, "Check folder and tags. Maximum 30 tags of 60 characters."),
            _ => Reply(false, "File changed. Reload and reselect it.")
        };
    }
}

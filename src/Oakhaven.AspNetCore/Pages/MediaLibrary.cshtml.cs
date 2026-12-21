using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore.Pages;

[RequestSizeLimit(MediaTypes.MaxBytes + 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = MediaTypes.MaxBytes + 1024 * 1024)]
public sealed partial class MediaLibraryModel(IMediaLibrary library, IMediaFiles files, MediaRenditions renditions,
    PageDefinitions definitions, TimeProvider clock) : PageModel
{
    public const int PageSize = 50;
    public IReadOnlyList<MediaAsset> Assets { get; private set; } = [];
    public IReadOnlyList<MemberGroupDefinition> Groups => definitions.MemberGroups;
    public int Number { get; private set; } = 1;
    [BindProperty(SupportsGet = true)]
    public MediaFilter Filter { get; set; } = new();
    [BindProperty(SupportsGet = true)]
    public string? ViewMode { get; set; }
    [BindProperty(SupportsGet = true)]
    public bool Pick { get; set; }
    [BindProperty(SupportsGet = true)]
    public bool Trash { get; set; }
    public int Pending { get; private set; }
    public IReadOnlyList<MediaFolder> Folders { get; private set; } = [];
    public Dictionary<Guid, string> Paths { get; } = [];
    public MediaFolder? Current => Folders.FirstOrDefault(f => f.Id == Filter.Folder);
    public IReadOnlyList<string> TagNames { get; private set; } = [];
    public IReadOnlyDictionary<Guid, string[]> Tags { get; private set; } = new Dictionary<Guid, string[]>();
    public string TagList(Guid id) => string.Join(", ", Tags.GetValueOrDefault(id) ?? []);
    public string FolderName(Guid? id) => id is Guid key ? Paths.GetValueOrDefault(key, "Unknown folder") : "Unfiled";

    public IEnumerable<MediaFolder> Breadcrumbs()
    {
        var chain = new Stack<MediaFolder>();
        for (var folder = Current; folder != null; folder = Folders.FirstOrDefault(f => f.Id == folder.ParentId))
            chain.Push(folder);
        return chain;
    }

    public string FolderLink(Guid? folder)
    {
        var values = Criteria();
        values.Remove("Filter.Folder");
        values.Remove("Trash");
        if (folder.HasValue) values["Filter.Folder"] = folder.ToString();
        return QueryHelpers.AddQueryString("/admin/media", values);
    }

    private Dictionary<string, string?> Criteria() => Request.Query
        .Where(k => k.Key.StartsWith("Filter.", StringComparison.OrdinalIgnoreCase)
            || k.Key.Equals("ViewMode", StringComparison.OrdinalIgnoreCase) || k.Key.Equals("Trash", StringComparison.OrdinalIgnoreCase) || k.Key.Equals("Pick", StringComparison.OrdinalIgnoreCase))
        .ToDictionary(k => k.Key, k => (string?)k.Value.FirstOrDefault(), StringComparer.OrdinalIgnoreCase);

    public int Total { get; private set; }
    public bool More => Number * PageSize < Total;
    public MediaAsset? Selected { get; private set; }
    public IReadOnlyList<string>? Uses { get; private set; }
    public bool CanSeeUses => User.HasClaim("oakhaven.site", "all") && User.HasClaim(StaffPermissions.Claim, StaffPermissions.Settings);

    public string Without(string key)
    {
        var values = Criteria();
        values.Remove(key);
        return QueryHelpers.AddQueryString("/admin/media", values);
    }

    public string Link(Guid? selection = null, int? page = null, string? handler = null, string? notice = null, bool usage = false)
    {
        var query = Criteria();
        query["p"] = (page ?? Number).ToString();
        if (selection.HasValue) query["selected"] = selection.Value.ToString();
        if (usage) query["usage"] = "true";
        query["handler"] = handler;
        query["notice"] = notice;
        return QueryHelpers.AddQueryString("/admin/media", query);
    }

    private string UsageMessage(Guid id) => CanSeeUses
        ? "Still used by " + string.Join(", ", library.UsedBy(id).Take(8)) + ". Remove it there first."
        : "Still in use. Ask an administrator to check the references.";
    public string? Error { get; private set; }
    public string? Notice { get; private set; }

    private IActionResult Show(int number = 1, string? error = null, Guid? selected = null)
    {
        if (Trash && (!User.CanPublish() || Pick)) return StatusCode(StatusCodes.Status403Forbidden);
        if (Trash && User.CanDeleteForever()) Pending = library.PendingCleanup().Count;
        Filter = Filter with { ImagesOnly = Pick, Trash = Trash };
        var all = library.Folders().ToDictionary(f => f.Id);
        foreach (var folder in all.Values)
        {
            var path = new Stack<string>();
            for (var node = folder; node != null; node = node.ParentId is Guid parent ? all.GetValueOrDefault(parent) : null)
            {
                if (path.Count >= all.Count) throw new InvalidOperationException("Cycle in media folders.");
                path.Push(node.Name);
            }
            Paths[folder.Id] = string.Join(" / ", path);
        }
        Folders = all.Values.OrderBy(f => Paths[f.Id], StringComparer.OrdinalIgnoreCase).ToList();
        TagNames = library.TagNames();
        if (Filter.Folder is Guid chosen && chosen != Guid.Empty && !all.ContainsKey(chosen))
            error ??= "This folder no longer exists. Choose another folder.";
        if (Filter.MinWidth > Filter.MaxWidth || Filter.MinHeight > Filter.MaxHeight || Filter.MinBytes > Filter.MaxBytes ||
            Filter.UploadedFrom > Filter.UploadedTo || Filter.TakenFrom > Filter.TakenTo)
            error ??= "The start of each range must be at or below its end.";
        Number = Math.Clamp(number, 1, 100_000);
        var rows = library.Browse(Filter, (Number - 1) * PageSize, PageSize);
        if (Number > 1 && rows.Items.Count == 0)
        {
            Number = Math.Max(1, (rows.Total + PageSize - 1) / PageSize);
            rows = library.Browse(Filter, (Number - 1) * PageSize, PageSize);
        }
        Assets = rows.Items;
        Total = rows.Total;
        Selected = Pick ? null : selected is Guid id ? (Trash ? library.GetTrashed(id) : library.Get(id)) : Assets.FirstOrDefault();
        var ids = Assets.Select(x => x.Id).ToHashSet();
        if (Selected != null) ids.Add(Selected.Id);
        Tags = library.TagsFor(ids.ToArray());
        if (Selected != null && CanSeeUses && Request.Query["usage"] == "true") Uses = library.UsedBy(Selected.Id);
        Error = error;
        if (error != null) Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        return Page();
    }

    public IActionResult OnGet(int p = 1, Guid? selected = null)
    {
        Notice = Request.Query["notice"];
        return Show(p, ModelState.IsValid ? null : "Check the filter values.", selected);
    }

    public IActionResult OnPostFolder(Guid? folderId, int version, Guid? parent, string? folderName)
    {
        if (!ModelState.IsValid) return BadRequest();
        var result = library.SaveFolder(folderId, version, parent, folderName ?? "");
        return result.Error != null ? Show(error: result.Error) : LocalRedirect(FolderLink(result.Id));
    }

    public IActionResult OnPostDeleteFolder(Guid folderId, int version)
    {
        if (!ModelState.IsValid) return BadRequest();
        var parent = library.Folders().FirstOrDefault(f => f.Id == folderId)?.ParentId;
        var result = library.DeleteFolder(folderId, version);
        return result.Error != null ? Show(error: result.Error) : LocalRedirect(FolderLink(parent));
    }

    public IActionResult OnPostMove(Guid id, int version, Guid? destination, int p = 1)
    {
        if (!ModelState.IsValid || !Request.Form.ContainsKey("destination")) return BadRequest();
        if (library.Get(id) is not {} file) return NotFound();
        var result = library.Update(id, version, file.Alt, file.Audience, file.Published,
            placement: new(destination));
        return result == MediaChange.Saved ? LocalRedirect(Link(page: p, notice: "File moved."))
            : Show(p, "Unable to move the file. Reload and check the destination.");
    }

    public async Task<IActionResult> OnPostUploadAsync(IFormFile? file, string? alt, Guid? destination)
    {
        if (!ModelState.IsValid || destination.HasValue && !library.Folders().Any(f => f.Id == destination))
            return Show(error: "Choose an existing folder.");
        const string allowed = "Upload a JPEG, PNG, GIF, WebP or PDF file of up to 10 MB.";
        if (file is not { Length: > 0 and <= MediaTypes.MaxBytes }) return Show(error: allowed);
        alt = (alt ?? "").Trim();
        if (alt.Length > 250) return Show(error: "Keep the alternative text to 250 characters.");
        await using var upload = file.OpenReadStream();
        var head = new byte[16];
        var read = await upload.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, HttpContext.RequestAborted);
        if (MediaTypes.Sniff(head.AsSpan(0, read)) is not { } sniffed) return Show(error: allowed);
        var (type, extension) = sniffed;
        upload.Position = 0;
        (int Width, int Height, bool Animated)? size = null;
        if (type.StartsWith("image/", StringComparison.Ordinal))
        {
            // The first bytes only name the format. Reading the header proves the image is readable and sized sanely.
            size = MediaImages.Inspect(upload);
            if (size is null)
                return Show(error: "This image cannot be read, or is larger than 50 megapixels. Export it again and retry.");
            upload.Position = 0;
        }

        var original = Path.GetFileName(file.FileName.Replace('\\', '/'));
        if (original.Length > 255 || original.Any(char.IsControl))
            return Show(error: "Use a file name of up to 255 characters without control characters.");
        var photo = size != null ? PhotoFields.Read(upload) : new PhotoFields();
        upload.Position = 0;
        var id = Guid.NewGuid();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await files.SaveAsync(id, new HashingStream(upload, hash), HttpContext.RequestAborted);
        try
        {
            library.Add(new(id, MediaTypes.SafeName(file.FileName, extension), type, file.Length,
                Convert.ToHexStringLower(hash.GetHashAndReset()), alt, null, false, clock.GetUtcNow(), 1,
                size?.Width, size?.Height, size?.Animated ?? false, OriginalName: original,
                CameraMake: photo.Make, CameraModel: photo.Model, Captured: photo.Captured, CaptureOffset: photo.Offset, FolderId: destination));
        }
        catch
        {
            // A locked file must not hide the real outcome. It is left as an unreferenced file in private storage.
            try { files.Delete(id); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            // The folder can be deleted between the check above and the insert.
            if (destination.HasValue && !library.Folders().Any(f => f.Id == destination))
                return Show(error: "Choose an existing folder.");
            throw;
        }
        var criteria = Criteria();
        if (Filter.Folder != null) criteria["Filter.Folder"] = (destination ?? Guid.Empty).ToString();
        criteria["selected"] = id.ToString();
        criteria["notice"] = "Uploaded as a draft. Publish it to serve it on the website.";
        return LocalRedirect(QueryHelpers.AddQueryString("/admin/media", criteria));
    }

    public IActionResult OnPostUpdate(Guid id, int version, string? alt, bool published, string? title, string? description, Guid? destination, string? assetTags, int p = 1)
    {
        if (library.Get(id) is not { } asset) return NotFound();
        alt = (alt ?? "").Trim();
        if (alt.Length > 250) return Show(p, "Keep the alternative text to 250 characters.", id);
        title = Request.Form.ContainsKey("title") ? title?.Trim() : asset.Title;
        description = Request.Form.ContainsKey("description") ? description?.Trim() : asset.Description;
        if (title == "") title = null;
        if (description == "") description = null;
        if (title?.Length > 200 || description?.Length > 2000)
            return Show(p, "Keep the title to 200 characters and description to 2000.", id);
        if (published != asset.Published && !User.CanPublish()) return StatusCode(StatusCodes.Status403Forbidden);
        // Only member managers choose an audience. Other staff carry the stored one forward unchanged.
        var audience = asset.Audience;
        if (Request.Form.ContainsKey("accessMode"))
        {
            if (!User.CanManageMembers()) return StatusCode(StatusCodes.Status403Forbidden);
            var groups = Request.Form["accessGroup"].Select(g => g ?? "").Distinct(StringComparer.Ordinal).ToArray();
            switch (Request.Form["accessMode"].ToString())
            {
                case "everyone": audience = null; break;
                case "members": audience = new([]); break;
                case "groups" when groups.Length > 0 && groups.All(g => Groups.Any(d => d.Key == g)):
                    audience = new(groups.Order(StringComparer.Ordinal).ToArray()); break;
                case "groups": return Show(p, "Choose at least one member group, or choose another audience.", id);
                default: return BadRequest();
            }
        }
        if (!ModelState.IsValid) return BadRequest();
        var placement = Request.Form.ContainsKey("destination") && Request.Form.ContainsKey("assetTags")
            ? new MediaPlacement(destination, assetTags ?? "") : null;
        return library.Update(id, version, alt, audience, published, new(title, description), placement) switch
        {
            MediaChange.Saved => LocalRedirect(Link(id, p, notice: "Media saved.")),
            MediaChange.InvalidPlacement => Show(p, "Choose an existing folder and up to 30 tags of 60 characters each.", id),
            MediaChange.InUse => Show(p, UsageMessage(id), id),
            MediaChange.Stale => StatusCode(StatusCodes.Status409Conflict, "The file changed. Reload before trying again."),
            _ => NotFound()
        };
    }

    /// <summary>The result set a cross-page selection belongs to. Equivalent filters serialize identically.</summary>
    public MediaFilter SelectionScope
    {
        get
        {
            static string? N(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            var f = Filter;
            return f with
            {
                Search = N(f.Search), Type = N(f.Type), Status = N(f.Status), Audience = N(f.Audience), Shape = N(f.Shape),
                Motion = N(f.Motion), Camera = N(f.Camera), Tags = N(f.Tags),
                TagMode = N(f.TagMode) is "Any" or null ? null : f.TagMode!.Trim(), Sort = null, Ascending = false
            };
        }
    }

    // The no-script path for the inspector's Restore button. Batches use the JSON handler.
    public IActionResult OnPostRestore(Guid id, int version)
    {
        if (!User.CanPublish()) return StatusCode(StatusCodes.Status403Forbidden);
        return library.Restore(id, version) == MediaChange.Saved
            ? LocalRedirect(Link(notice: "Restored as draft. It is back in its folder, or Unfiled if the folder was deleted."))
            : Show(error: "File changed. Reload before restoring.", selected: id);
    }

    public IActionResult OnPostDelete(Guid id, int version, int p = 1)
    {
        if (!User.CanPublish()) return StatusCode(StatusCodes.Status403Forbidden);
        switch (library.Delete(id, version))
        {
            case MediaChange.Saved:
                var cleared = ClearCopies(id);
                return LocalRedirect(Link(page: p, notice: cleared ? "Moved to Media Trash." : "Moved to Trash. Some cached copies could not be removed."));
            case MediaChange.InUse:
                return Show(p, UsageMessage(id), id);
            case MediaChange.Stale:
                return StatusCode(StatusCodes.Status409Conflict, "The file changed. Reload before trying again.");
            default:
                return NotFound();
        }
    }

    /// <summary>Hashes the bytes as the storage reads them, so the upload is read once.</summary>
    private sealed class HashingStream(Stream inner, IncrementalHash hash) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            hash.AppendData(buffer, offset, read);
            return read;
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer, cancellationToken);
            hash.AppendData(buffer.Span[..read]);
            return read;
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

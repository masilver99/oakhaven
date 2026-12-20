using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore.Pages;

[RequestSizeLimit(MediaTypes.MaxBytes + 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = MediaTypes.MaxBytes + 1024 * 1024)]
public sealed class MediaLibraryModel(IMediaLibrary library, IMediaFiles files, MediaRenditions renditions,
    PageDefinitions definitions, TimeProvider clock) : PageModel
{
    public const int PageSize = 50;
    public IReadOnlyList<MediaAsset> Assets { get; private set; } = [];
    public IReadOnlyList<MemberGroupDefinition> Groups => definitions.MemberGroups;
    public int Number { get; private set; } = 1;
    public bool More { get; private set; }
    public string? Error { get; private set; }
    public string? Notice { get; private set; }

    private IActionResult Show(int number = 1, string? error = null)
    {
        Number = Math.Clamp(number, 1, 100_000);
        var rows = library.List((Number - 1) * PageSize, PageSize + 1);
        Assets = rows.Take(PageSize).ToList();
        More = rows.Count > PageSize;
        Error = error;
        if (error != null) Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        return Page();
    }

    public IActionResult OnGet(int p = 1)
    {
        Notice = Request.Query["notice"];
        return Show(p);
    }

    public async Task<IActionResult> OnPostUploadAsync(IFormFile? file, string? alt)
    {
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

        var id = Guid.NewGuid();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await files.SaveAsync(id, new HashingStream(upload, hash), HttpContext.RequestAborted);
        try
        {
            library.Add(new(id, MediaTypes.SafeName(file.FileName, extension), type, file.Length,
                Convert.ToHexStringLower(hash.GetHashAndReset()), alt, null, false, clock.GetUtcNow(), 1,
                size?.Width, size?.Height, size?.Animated ?? false));
        }
        catch
        {
            files.Delete(id);
            throw;
        }
        return RedirectToPage(new { notice = "Uploaded as a draft. Publish it to serve it on the website." });
    }

    public IActionResult OnPostUpdate(Guid id, int version, string? alt, bool published, int p = 1)
    {
        if (library.Get(id) is not { } asset) return NotFound();
        alt = (alt ?? "").Trim();
        if (alt.Length > 250) return Show(p, "Keep the alternative text to 250 characters.");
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
                case "groups": return Show(p, "Choose at least one member group, or choose another audience.");
                default: return BadRequest();
            }
        }
        return library.Update(id, version, alt, audience, published) switch
        {
            MediaChange.Saved => RedirectToPage(new { p, notice = "Media saved." }),
            MediaChange.InUse => Show(p, "Still used by " + string.Join(", ", library.UsedBy(id).Take(8)) + ". Remove it there first."),
            MediaChange.Stale => StatusCode(StatusCodes.Status409Conflict, "The file changed. Reload before trying again."),
            _ => NotFound()
        };
    }

    public IActionResult OnPostDelete(Guid id, int version, int p = 1)
    {
        if (!User.CanPublish()) return StatusCode(StatusCodes.Status403Forbidden);
        switch (library.Delete(id, version))
        {
            case MediaChange.Saved:
                files.Delete(id);
                renditions.Forget(id);
                return RedirectToPage(new { p, notice = "Media deleted." });
            case MediaChange.InUse:
                return Show(p, "Still used by " + string.Join(", ", library.UsedBy(id).Take(8)) + ". Remove it there first.");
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

namespace Oakhaven.Core;

/// <summary>
/// A stored file. Only published assets are served, and only to visitors their audience allows. Width and height are
/// the displayed size of an image after its camera orientation, or null for documents and unmeasured files.
/// </summary>
public sealed record MediaAsset(Guid Id, string FileName, string ContentType, long Length, string Sha256, string Alt,
    PageAccess? Audience, bool Published, DateTimeOffset Created, int Version, int? Width = null, int? Height = null,
    bool Animated = false, string? Title = null, string? Description = null, string? OriginalName = null,
    string? CameraMake = null, string? CameraModel = null, string? Captured = null, string? CaptureOffset = null, Guid? FolderId = null, DateTimeOffset? TrashedAt = null, Guid? TrashedBy = null,
    Guid? SourceId = null, string? Conversion = null, MediaFocus? Focus = null)
{
    /// <summary>Resized copies are offered only at these widths, so requests cannot fill the cache with variants.</summary>
    public static readonly int[] RenditionWidths = [320, 640, 1280, 2048];

    public bool IsImage => ContentType.StartsWith("image/", StringComparison.Ordinal);
    public AccessRequirement Access => AccessRequirement.Public.And(Audience);
    public string Url => $"/media/{Id:D}/{FileName}";

    /// <summary>
    /// The smaller copies a still image can be served at. Animated GIF and WebP files are always served as uploaded,
    /// since a copy would keep only the first frame.
    /// </summary>
    public IReadOnlyList<int> Renditions =>
        ContentType is "image/jpeg" or "image/png" or "image/gif" or "image/webp" && !Animated && Width is { } width && Height is > 0
        ? RenditionWidths.Where(w => w < width).ToArray()
        : [];

    public string RenditionUrl(int width) => $"{Url}?w={width}";

    /// <summary>
    /// Still images of known size can have a focus point. In a template's named crop, other images fill the shape from
    /// the center, and animated ones keep their animation.
    /// </summary>
    public bool Croppable => ContentType is "image/jpeg" or "image/png" or "image/gif" or "image/webp" && !Animated &&
        Width is > 0 && Height is > 0;

    /// <summary>The height of the copy at a given width, rounded as the resizer rounds it.</summary>
    public int RenditionHeight(int width) =>
        Width is > 0 && Height is { } height ? Math.Max(1, (int)Math.Round((double)height * width / Width.Value)) : 0;

    /// <summary>Why a file has no resized copies, or which widths are skipped, for the staff inspector.</summary>
    public string? RenditionNote()
    {
        if (ContentType == "application/pdf") return "PDFs are always downloaded as uploaded, so they have no resized copies.";
        if (!IsImage) return "This file is served as uploaded, so it has no resized copies.";
        if (Animated) return "Animated images are always served as uploaded, since a resized copy would keep only the first frame.";
        if (ContentType is not ("image/jpeg" or "image/png" or "image/gif" or "image/webp"))
            return "This format is served as uploaded.";
        if (Width is not { } width || Height is not > 0) return "The size of this image is unknown, so it is served as uploaded.";
        var skipped = RenditionWidths.Where(w => w >= width).ToArray();
        if (skipped.Length == 0) return null;
        var list = string.Join(", ", skipped.Select(w => $"{w}"));
        return skipped.Length == RenditionWidths.Length
            ? $"The original is {width} px wide, no wider than the smallest copy, so browsers always get the original."
            : $"No {list} px {(skipped.Length == 1 ? "copy" : "copies")}: the original is {width} px wide and is served instead, since copies are never enlarged.";
    }

    /// <summary>
    /// The copy that best serves a requested width or height, or null when the original is the best fit. A height is
    /// turned into a width by the image's proportions, and when both are given the wider result wins so the image
    /// fills the box. The answer is the smallest offered width at least as large, so the browser never scales up;
    /// beyond the largest copy the original is wider still. Snapping to a few widths keeps the cache small.
    /// </summary>
    public int? NearestRendition(int? width, int? height)
    {
        if (Renditions is not { Count: > 0 } widths || Width is not { } shown || Height is not > 0) return null;
        // Worked in doubles, so an enormous height cannot overflow.
        var wanted = Math.Max(width ?? 0, height is { } h ? Math.Ceiling((double)h * shown / Height.Value) : 0);
        if (wanted <= 0) return null;
        foreach (var w in widths)
            if (w >= wanted) return w;
        return null;
    }
}

public enum MediaChange { Saved, Stale, InUse, NotFound, InvalidPlacement }

public sealed record MediaFilter(string? Search = null, string? Type = null, string? Status = null,
    string? Audience = null, string? Shape = null, string? Motion = null, bool MissingAlt = false,
    long? MinBytes = null, long? MaxBytes = null, int? MinWidth = null, int? MaxWidth = null,
    int? MinHeight = null, int? MaxHeight = null, DateOnly? UploadedFrom = null, DateOnly? UploadedTo = null,
    DateOnly? TakenFrom = null, DateOnly? TakenTo = null, string? Camera = null,
    string? Sort = null, bool Ascending = false, Guid? Folder = null, bool Recursive = false,
    string? Tags = null, string? TagMode = null, bool ImagesOnly = false, bool Trash = false, bool Converted = false);

public sealed record MediaFolder(Guid Id, Guid? ParentId, string Name, int Version);
/// <summary>Omitting details preserves both fields. Supplying a null field explicitly clears it.</summary>
public sealed record MediaDetails(string? Title, string? Description);
/// <summary>Null tags preserve the existing links. An empty string removes them.</summary>
public sealed record MediaPlacement(Guid? FolderId, string? Tags = null);
public sealed record FolderResult(Guid? Id, string? Error = null);

public sealed record MediaResults(IReadOnlyList<MediaAsset> Items, int Total);

/// <summary>An encoded copy of a source image. Settings records the encoder and options for traceability.</summary>
public sealed record MediaConversion(Guid Id, string FileName, string ContentType, long Length, string Sha256,
    int Width, int Height, string Settings);

/// <summary>Id is the new draft, or the earlier draft made from the same source and settings when Existing.</summary>
public sealed record MediaConversionResult(MediaChange Status, Guid? Id = null, bool Existing = false);

/// <summary>Publication check for media fields in pages, layouts, records and settings, cached per save.</summary>
public static class MediaFieldCheck
{
    public static Func<Guid, string?> For(IMediaLibrary? library)
    {
        var seen = new Dictionary<Guid, string?>();
        return id =>
        {
            if (!seen.TryGetValue(id, out var error))
                seen[id] = error = library?.Get(id) is { Published: true } ? null
                    : library?.GetTrashed(id) != null ? "This media file is in Media Trash. Restore and publish it first."
                    : "Publish this media file first.";
            return error;
        };
    }
}

public interface IMediaLibrary
{
    IReadOnlyList<MediaFolder> Folders();
    FolderResult SaveFolder(Guid? id, int version, Guid? parentId, string name);
    FolderResult DeleteFolder(Guid id, int version);
    IReadOnlyList<string> TagNames();
    IReadOnlyDictionary<Guid, string[]> TagsFor(Guid[] ids);
    MediaResults Browse(MediaFilter filter, int offset, int count);
    IReadOnlyList<MediaAsset> List(int offset, int count);
    MediaAsset? Get(Guid id);
    void Add(MediaAsset asset);
    /// <summary>Unpublishing is refused while published content still uses the asset.</summary>
    MediaChange Update(Guid id, int expected, string alt, PageAccess? audience, bool published, MediaDetails? details = null, MediaPlacement? placement = null);
    MediaAsset? GetTrashed(Guid id);
    /// <summary>
    /// Adds a converted copy as a draft. Folder, tags, title, description, alt text, audience, focus and photo fields are
    /// copied from the source inside the same transaction, after checking it still has the expected version. The
    /// source ID is recorded without a foreign key, so the source can later be trashed or deleted.
    /// </summary>
    MediaConversionResult AddConversion(Guid sourceId, int sourceVersion, MediaConversion output);
    /// <summary>A live draft or file already made from this source with the same settings.</summary>
    Guid? FindConversion(Guid sourceId, string settings);
    /// <summary>Sets or, with null, removes the focus point of a still image, as a new version.</summary>
    MediaChange SetFocus(Guid id, int expected, MediaFocus? focus);
    MediaChange Restore(Guid id, int expected);
    MediaChange Purge(Guid id, int expected);
    IReadOnlyList<Guid> PendingCleanup();
    void CleanupCompleted(Guid id);
    /// <summary>Move to Media Trash, retaining the original for recovery.</summary>
    MediaChange Delete(Guid id, int expected);
    /// <summary>Readable names of published pages, content items, records and settings that reference the asset.</summary>
    IReadOnlyList<string> UsedBy(Guid id);
}

/// <summary>Binary storage, kept outside the web root. The default host uses a private folder.</summary>
public interface IMediaFiles
{
    Task SaveAsync(Guid id, Stream content, CancellationToken cancellationToken);
    Stream? Open(Guid id);
    void Delete(Guid id);
}

public static class MediaTypes
{
    public const long MaxBytes = 10 * 1024 * 1024;

    /// <summary>
    /// Identifies an allowed type from the file's own bytes, never from the client's name or header. SVG and HTML are
    /// deliberately absent because browsers can run script in them.
    /// </summary>
    public static (string ContentType, string Extension)? Sniff(ReadOnlySpan<byte> head)
    {
        if (head.StartsWith((byte[])[0xFF, 0xD8, 0xFF])) return ("image/jpeg", ".jpg");
        if (head.StartsWith((byte[])[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return ("image/png", ".png");
        if (head.StartsWith("GIF87a"u8) || head.StartsWith("GIF89a"u8)) return ("image/gif", ".gif");
        if (head.Length >= 12 && head.StartsWith("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8)) return ("image/webp", ".webp");
        if (head.StartsWith("%PDF-"u8)) return ("application/pdf", ".pdf");
        return null;
    }

    /// <summary>A short, URL-safe file name with the extension that matches the sniffed type.</summary>
    public static string SafeName(string? name, string extension)
    {
        var stem = Path.GetFileNameWithoutExtension(Path.GetFileName(name ?? "")).ToLowerInvariant();
        var chars = stem.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        var clean = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > 80) clean = clean[..80].TrimEnd('-');
        return (clean.Length == 0 ? "file" : clean) + extension;
    }
}

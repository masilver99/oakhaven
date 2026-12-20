namespace Oakhaven.Core;

/// <summary>A stored file. Only published assets are served, and only to visitors their audience allows.</summary>
public sealed record MediaAsset(Guid Id, string FileName, string ContentType, long Length, string Sha256, string Alt,
    PageAccess? Audience, bool Published, DateTimeOffset Created, int Version)
{
    public bool IsImage => ContentType.StartsWith("image/", StringComparison.Ordinal);
    public AccessRequirement Access => AccessRequirement.Public.And(Audience);
    public string Url => $"/media/{Id:D}/{FileName}";
}

public enum MediaChange { Saved, Stale, InUse, NotFound }

public interface IMediaLibrary
{
    IReadOnlyList<MediaAsset> List(int offset, int count);
    MediaAsset? Get(Guid id);
    void Add(MediaAsset asset);
    /// <summary>Unpublishing is refused while published content still uses the asset.</summary>
    MediaChange Update(Guid id, int expected, string alt, PageAccess? audience, bool published);
    /// <summary>Refused while published content uses the asset. The caller removes the file afterwards.</summary>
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

using System.Globalization;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;

namespace Oakhaven.AspNetCore;

internal sealed record PhotoFields(string? Make = null, string? Model = null, string? Captured = null, string? Offset = null)
{
    public static PhotoFields Read(Stream stream)
    {
        try
        {
            var directories = ImageMetadataReader.ReadMetadata(stream);
            var camera = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
            var photo = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
            static string? Clean(string? value) =>
                value?.Trim('\0', ' ') is { Length: > 0 and <= 150 } text && !text.Any(char.IsControl) ? text : null;
            var taken = DateTime.TryParseExact(Clean(photo?.GetString(0x9003)), "yyyy:MM:dd HH:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                ? time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : null;
            var offset = Clean(photo?.GetString(0x9011));
            if (taken == null || offset is not { Length: 6 } || offset[0] is not ('+' or '-') ||
                !TimeSpan.TryParseExact(offset[1..], @"hh\:mm", CultureInfo.InvariantCulture, out var zone) ||
                zone > TimeSpan.FromHours(14)) offset = null;
            return new(Clean(camera?.GetString(0x010F)), Clean(camera?.GetString(0x0110)), taken, offset);
        }
        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException))
        {
            // Optional EXIF fields can be corrupt even when the image itself is readable.
            return new();
        }
    }
}

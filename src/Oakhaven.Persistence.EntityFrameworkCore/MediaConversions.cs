using System.Data;
using Microsoft.EntityFrameworkCore;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed partial class MediaLibrary
{
    public Guid? FindConversion(Guid sourceId, string settings) =>
        Rows.Where(m => m.SourceId == sourceId && m.Conversion == settings).Select(m => (Guid?)m.Id).FirstOrDefault();

    public MediaConversionResult AddConversion(Guid sourceId, int sourceVersion, MediaConversion output) =>
        WriteOrganization(() =>
        {
            using var transaction = db.Database.BeginTransaction(IsolationLevel.Serializable);
            // The query filter leaves trashed sources out, so a file trashed meanwhile is not converted.
            if (Rows.AsNoTracking().SingleOrDefault(m => m.Id == sourceId) is not { } source)
                return new MediaConversionResult(MediaChange.NotFound);
            if (source.Version != sourceVersion) return new MediaConversionResult(MediaChange.Stale);
            if (FindConversion(sourceId, output.Settings) is Guid earlier)
                return new MediaConversionResult(MediaChange.Saved, earlier, true);

            Rows.Add(new MediaRow
            {
                Id = output.Id, FileName = output.FileName, ContentType = output.ContentType, Length = output.Length,
                Sha256 = output.Sha256, Alt = source.Alt, Audience = source.Audience, Published = false,
                CreatedAt = clock.GetUtcNow().ToUnixTimeSeconds(), Version = 1, Width = output.Width, Height = output.Height,
                OriginalName = source.OriginalName, Title = source.Title, Description = source.Description,
                CameraMake = source.CameraMake, CameraModel = source.CameraModel, Captured = source.Captured,
                CaptureOffset = source.CaptureOffset, CameraText = source.CameraText, FolderId = source.FolderId,
                SearchText = Normalize(output.FileName, source.OriginalName, source.Title, source.Description, source.Alt,
                    source.CameraMake, source.CameraModel),
                SourceId = sourceId, Conversion = output.Settings,
                // Conversion keeps the oriented size, so the same fractions mark the same subject.
                FocusX = source.FocusX, FocusY = source.FocusY
            });
            foreach (var tag in Links.AsNoTracking().Where(l => l.AssetId == sourceId).Select(l => l.TagId).ToList())
                Links.Add(new AssetTag { AssetId = output.Id, TagId = tag });
            if (actor.Id != null)
                db.Audit(actor.Id, "Media converted to WebP", $"Media {output.Id} · {output.FileName} from {sourceId} · {output.Settings}");
            db.SaveChanges();
            transaction.Commit();
            return new MediaConversionResult(MediaChange.Saved, output.Id);
        }, new MediaConversionResult(MediaChange.Stale));
}

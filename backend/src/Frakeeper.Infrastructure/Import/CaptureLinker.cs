using System.Globalization;
using Frakeeper.Domain.Layout;
using Frakeeper.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.Infrastructure.Import;

internal static class CaptureLinker
{
    public static async Task LinkAsync(PhotoDbContext db, Receipt receipt, StoredFile file, CancellationToken ct)
    {
        var name = Path.GetFileName(receipt.Path);
        var key = ArchiveLayout.Key(ArchiveLayout.Family(name));
        Capture? capture = null;
        if (file.Id != 0 && file.Kind != MediaKind.Xmp)
        {
            capture = await db.Captures.Include(c => c.Assets).ThenInclude(a => a.File)
                .FirstOrDefaultAsync(c => c.Assets.Any(a => a.FileId == file.Id), ct);
        }

        if (capture == null && file.Kind != MediaKind.Video)
        {
            var siblings = db.Receipts.Where(r => r.FamilyKey == receipt.FamilyKey && r.SourceId == receipt.SourceId &&
                r.BatchId == receipt.BatchId && r.CaptureId != null && r.Kind != MediaKind.Xmp).Select(r => r.CaptureId);
            var local = await db.Captures.Include(c => c.Assets).ThenInclude(a => a.File)
                .Where(c => siblings.Contains(c.Id)).OrderBy(c => c.Id).Take(3).ToListAsync(ct);
            bool Compatible(Capture c) => !c.Assets.Any(a => a.File.Kind == MediaKind.Video) &&
                (file.Kind == MediaKind.Xmp || (!c.Assets.Any(a => a.File.Kind == file.Kind) &&
                 MediaFacts.Compatible(c.Facts, file.Facts)));

            if (local.Count == 1 && Compatible(local[0])) capture = local[0];
            if (capture == null && local.Count == 0 && file.Facts.Captured != null && file.Kind != MediaKind.Xmp)
            {
                // A cross-source match without a byte-identical companion requires camera, name and time.
                var day = file.Facts.Captured[..10];
                var candidates = await db.Captures.Where(c => c.StemKey == key && c.Day == day &&
                    c.Camera != null && c.Camera == file.Facts.Camera && c.Captured != null)
                    .Include(c => c.Assets).ThenInclude(a => a.File).OrderBy(c => c.Id).Take(20).ToListAsync(ct);
                var compatible = candidates.Where(Compatible).Take(2).ToList();
                if (candidates.Count < 20 && compatible.Count == 1) capture = compatible[0];
            }
            if (capture == null && local.Count == 0 && file.Kind == MediaKind.Xmp)
            {
                var history = db.Receipts.Where(r => r.SourceId == receipt.SourceId && r.FamilyKey == receipt.FamilyKey &&
                    r.CaptureId != null && r.Kind != MediaKind.Xmp).Select(r => r.CaptureId);
                var matches = await db.Captures.Where(c => history.Contains(c.Id))
                    .Include(c => c.Assets).ThenInclude(a => a.File).OrderBy(c => c.Id).Take(2).ToListAsync(ct);
                if (matches.Count == 1 && Compatible(matches[0])) capture = matches[0];
            }
        }
        if (capture == null)
        {
            if (file.Kind == MediaKind.Xmp) return; // Preserve the sidecar without inventing a photo.
            capture = new Capture { Name = name, StemKey = key };
            db.Captures.Add(capture);
        }
        receipt.Capture = capture;
        if (file.Id == 0 || !capture.Assets.Any(a => a.FileId == file.Id))
        {
            db.Assets.Add(new Asset { Capture = capture, File = file });
            if (capture.Id != 0) capture.Version++;
        }
        if (file.Kind == MediaKind.Xmp) return;
        var old = capture.Facts;
        var next = file.Facts;
        capture.Facts = old with
        {
            Captured = old.Captured ?? next.Captured,
            Offset = old.Offset ?? next.Offset,
            DateSource = old.DateSource ?? next.DateSource,
            Camera = old.Camera ?? next.Camera,
            Lens = old.Lens ?? next.Lens,
            CameraKey = old.CameraKey ?? next.CameraKey,
            Iso = old.Iso ?? next.Iso,
            Aperture = old.Aperture ?? next.Aperture,
            FocalLength = old.FocalLength ?? next.FocalLength,
            Shutter = old.Shutter ?? next.Shutter,
            Bias = old.Bias ?? next.Bias
        };
        capture.Captured = capture.Facts.Captured;
        capture.Day = capture.Captured?[..10];
        capture.CaptureTicks = capture.Captured != null
            ? DateTime.Parse(capture.Captured, CultureInfo.InvariantCulture, DateTimeStyles.None).Ticks : 0;
        capture.Camera = capture.Facts.Camera;
        capture.Lens = capture.Facts.Lens;
        capture.FocalLength = capture.Facts.FocalLength;

        // A sidecar may have arrived in an earlier, otherwise empty scan.
        var orphans = await db.Receipts.Where(r => r.SourceId == receipt.SourceId && r.FamilyKey == receipt.FamilyKey &&
                r.CaptureId == null && r.FileId != null && r.Kind == MediaKind.Xmp)
            .Include(r => r.File).OrderBy(r => r.Id).Take(2).ToListAsync(ct);
        if (orphans.Count != 1) return;
        var orphan = orphans[0];
        if (capture.Assets.All(a => a.FileId != orphan.FileId))
            db.Assets.Add(new Asset { Capture = capture, File = orphan.File! });
        orphan.Capture = capture;
    }
}

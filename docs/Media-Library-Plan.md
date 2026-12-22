# Oakhaven media library

**Feature plan · December 2026** · [Try the browser and crop previews](./media-browser.html) · [Current media architecture](./Architecture.md#media-library-and-protected-downloads)

An editor should be able to upload a match day's photos, organize the batch, find a particular shot, check how it will look on the site and recover from an accidental deletion without leaving **Media**.

### Agreed behavior

- Deleting one file or many moves them to recoverable **Media Trash**.
- Search includes selected embedded photo metadata such as capture date and camera model.
- One focus point belongs to the image and drives previews for the crops the site's templates actually use.
- **Convert to WebP** uses the same encoder library as Paint.NET and creates a separate draft. The editor chooses where to use it.

The remaining defaults below are proposals.

## The workspace

Keep `/admin/media` and replace the stack of per-file forms with a file browser. Start in **All files**, newest first, with small thumbnails.

| Area | What the editor can do |
| --- | --- |
| Left · Folders | Switch between All files, Unfiled, a nested folder and Media Trash. Create a folder in the current location. Use breadcrumbs, a Move dialog or drag and drop. |
| Center · Files | Search, filter, sort and switch between a compact list and a grid with adjustable thumbnails. List rows show the thumbnail or PDF icon, filename, optional title, type, dimensions, file size, uploaded date and publication state. Show folder and tags when space allows. |
| Right · Inspector | Select a row or use the keyboard to see the whole uncropped image fitted to the pane. Zoom to actual pixels or open the original through staff preview. PDFs offer a download. Show editable fields, file details, usage, variations and crop previews here. |
| Selection bar | Checkboxes select files for bulk actions independently of the preview. Show the selected count and actions for Move, Edit metadata, Add or remove tags, Convert to WebP and Move to Trash. |

Keep the list in place when opening a file, saving or returning from a full-size preview. Preserve folder, filters, sort, page and scroll position. Warn before abandoning unsaved edits. At narrow widths, collapse the folder tree and open details as a separate view with **Back to files**. Restore keyboard focus to the row on return.

### Inspect and edit

- **Details** holds optional title and description, tags, folder and alternative text. Keep alt text independent so a title never silently becomes the accessible description. Retain the existing publish and audience controls. Mark changes to published alt text or focus as affecting live uses.
- **File information** shows the safe filename, type, human-readable size and exact bytes, oriented pixel dimensions, animation, upload time, capture date, camera make and model, ID, version, checksum and published URL when available. Show unavailable photo fields as unknown. Keep the original upload basename for search on new files, without any client path.
- **Used by** lists published pages, content items, records and current settings that reference the asset. Show links only where the staff member has access. An inaccessible use still blocks removal without exposing its title. Explain that draft-only references can break on permanent deletion.
- **Variations** and **Focus point** are described below. Fetch expensive details only for the selected file. Avoid a usage query or disk scan for every result.

### Find files

Use one paged database query for the library and the page editor's image picker. The [current picker](../src/Oakhaven.AspNetCore/Pages/Admin.cshtml) filters only the first 200 assets. Resolve a saved selection by ID independently of the current results so an older selection survives an unrelated edit.

| Control | Proposed behavior |
| --- | --- |
| Search | Match filename, original basename, title, description, alt text, tag names, camera make and model. Trim and normalize case consistently. Search the selected folder with an **Include subfolders** toggle, or switch to All files. |
| Filters | Combine file type, animation, file size range, width and height ranges, orientation, uploaded and captured date ranges, camera, draft or published state, audience, missing alt text and tags. Offer **Any** or **All** for multiple tags and **Untagged**. |
| Sort | Name, title, upload date, capture date, size, width or height, in either direction. Put unknowns last and break ties by asset ID. |
| Results | Apply search, filters and ordering before paging. Show result count, removable filters, Clear all and distinct states for an empty folder and no matches. |

For example, an editor can open **Matches**, select **Landscape**, filter by the day the photos were taken, choose **Camera model**, and narrow the results to shots tagged **Final**. Sorting by file size then surfaces the largest originals even if they were uploaded the next week.

### Organize and work in bulk

1. **Upload.** Pick multiple files or drop them into a folder. Queue a small number of concurrent, individual uploads. Show progress, cancel and retry per file. Keep successes when a file fails. Preserve the current 10 MB per file, 50 megapixel image limit, content checks and JPEG, PNG, GIF, WebP and PDF support. Every upload starts as a draft. Never overwrite an existing file by name.
2. **Organize.** A file belongs to one logical folder or is unfiled. Moving or renaming a folder leaves IDs, disk files, public URLs, audience and page references unchanged. Reject folder cycles and duplicate sibling names. Delete empty folders only. Tags span folders, use autocomplete and preserve display spelling while preventing case-only duplicates.
3. **Select.** Select this page or keep explicit selections across pages in the same result set. Clear the selection when changing folder, search or filters. Show the count before applying anything. Send only selected IDs and expected versions, never a live query that could capture new uploads.
4. **Edit.** Default every field to **Leave unchanged**. Offer Set or Clear for title, description and alt text, plus Add or Remove for tags. Preview the affected count and allow per-file alt text. Exclude technical metadata, focus, publication and audience from shared edits.
5. **Report.** Check permissions and versions per asset. Return successes, conflicts, blocked uses and failures with reasons. Keep failed items selected for review. Record the actor, action and changed fields in the audit trail.

### Media Trash

Use the same operation for one file and a batch. Show a review such as **12 selected · 9 can move to Trash · 3 in use** with reasons. Confirm only the eligible files. Recheck references and versions at write time, including a concurrent publish. A stale or newly referenced file stays put.

| Action | Proposed behavior |
| --- | --- |
| Move to Trash | Publishers can remove eligible files. Record who and when, retain the original, ID, metadata, tags, audience and folder, and clear disposable copies. Exclude the file from ordinary lists, pickers, publishing, previews and direct delivery, including old crop URLs. |
| Restore | Publishers can restore one or many files with the same IDs. Restore as **draft** to avoid silently making an old URL live. Use Unfiled if the folder has gone. Show the retained audience before republishing. |
| Delete forever | Require the existing administrator purge permission, a separate confirmation and a fresh usage check. Remove original and derived files with retryable cleanup. No automatic expiry in the first release. |

Keep Media Trash separate from the page tree's Trash. Provide an authorized preview inside Media Trash for recovery. Backups must include trashed originals as well as active ones.

## Image variations and focus

### Convert to WebP

From an image's inspector or a bulk selection, choose **Convert to WebP**. For example, converting a published `harbor.jpg` adds a full-resolution `harbor.webp` draft beside it. The published JPEG, every existing page reference and all original URLs stay unchanged. The WebP has its own ID, file, checksum, metadata, usage list, publish action and backup entry. Clearing the cache cannot remove it.

1. **Compare.** Offer Photo with adjustable lossy quality and Lossless for artwork. Show the actual encoded size, difference from the source and a zoomable before-and-after preview. Flag larger outputs. A smaller WebP can reduce transfer size when used, but retaining both files increases library storage.
2. **Create draft.** Encode from the original at its oriented dimensions, preserving transparency. Copy the folder, title, description, alt text, tags, focus, staff-only photo fields and audience. Strip embedded EXIF and XMP from the output. Preserve color appearance with a tested color profile policy. Record the source ID and encoding settings for traceability without creating a required dependency on the source.
3. **Review.** Show a link to the new draft and offer **Show created drafts** after a batch. Recheck source version and audience before saving. Never overwrite a same-named asset. Skip already-WebP files, PDFs and animations with a reason. Report unsupported dimensions, oversized output and failed conversions individually. Clean up partial files and allow retry without duplicating successes.

**Encoder choice.** Paint.NET [bundles WebPFileType](https://blog.paint.net/2019/10/01/paint-net-4-2-5-is-now-available/). Its [v1.6.0 release](https://github.com/0xC0000054/pdn-webp/releases/tag/v1.6.0) uses Google's [libwebp](https://developers.google.com/speed/webp/docs/api). [Upstream Skia also calls libwebp](https://github.com/google/skia/blob/main/src/encode/SkWebpEncoderImpl.cpp), using the default preset. Oakhaven's current resize path requests WebP at quality 82.

Verify which libwebp controls the shipped SkiaSharp build exposes. Reuse it if it supports the required presets and lossless settings. Otherwise choose a maintained, version-pinned .NET binding to libwebp and verify native packaging on Windows, Linux and macOS. Keep SkiaSharp for decoding and orientation. Bound concurrent encodes and keep full-size conversion out of the public request path.

**Measured.** Phase 4 is built. [WebP-Benchmark.md](./WebP-Benchmark.md) records the results: Photo 90 is the JPEG default, Lossless is the default for PNG and GIF and is limited to 25 megapixels, and conversions run one at a time.

**Quality check.** Start with the [plug-in's v1.6.0 defaults](https://github.com/0xC0000054/pdn-webp/blob/v1.6.0/src/WebPFileType.cs#L197-L204) of Photo at quality 95. Compare against Photo at 85 and 90, lossless artwork and the existing SkiaSharp quality 82 encoding at identical dimensions. Record output bytes, encode time, peak memory and visual differences at 100% on photos, fine text, transparent logos and rotated images. Check color, halos and alpha edges. Choose defaults after measurement. Matching the underlying library alone does not guarantee identical results.

### Cached copies

Show each eligible variation's dimensions, format, crop name if any, cache status and actual bytes when cached. Distinguish **Cached** from **On demand**. Reading status must not render missing files. Previewing a variation can generate it. Offer **Clear** per copy and **Clear all cached copies** for this file, with a total byte count. Clearing keeps the original, metadata and URLs intact. A subsequent request, including a thumbnail, may recreate a copy.

**Built.** Phase 5 adds the inspector's Cached copies panel. Crop names arrive with Phase 6; until then every copy is the whole image.

Keep the existing proportional WebP widths of 320, 640, 1280 and 2048 pixels below the original width. Leave current `?w=` and `?h=` behavior intact, including when both are supplied. Explain why a small original may have no smaller copies. Animated GIF and WebP keep their animation and PDFs stay downloads. Neither gets still-image crop controls.

### One point, multiple templates

1. On the oriented, uncropped preview, click, tap or drag a marker. Arrow keys fine-tune it. **Reset to center** removes the override. Store the position as fractions of the displayed image width and height, excluding any letterboxing.
2. Show live crops for the site's registered image slots. For example, a square player card and a wide header can use the same source. The editor sets the subject once. A template opts into a named crop, while ordinary images keep their full composition.
3. For each ratio, fit the largest matching rectangle inside the source, center it on the point and clamp it to the image edges. Apply orientation before cropping and resize afterward. Never stretch, upscale or write to the original. A point near an edge stays visible even when it cannot be centered.
4. On save, update the asset version and invalidate only crops affected by the change. Use the same geometry for previews, delivered pixels and responsive candidates. Bound the cache to named presets and allowed sizes. Prevent a render started before a focus change from replacing a newer crop.

**Built, with a change.** Phase 6 crops in the browser rather than on the server. The server computes the rectangle from step 3 and turns it into `object-fit: cover` and `object-position`; the browser draws it from the existing proportional copies. Step 4's crop cache, invalidation and render race therefore do not exist: saving a focus is a new asset version that changes markup only. The cost is that a visitor downloads the whole image, including the part a crop hides. Server-made crops could be added later for a slot where that matters, using the same geometry.

## Delivery order and acceptance checks

| Phase | Work | Ready when |
| --- | --- | --- |
| 1 · Browse and inspect | Paged list, grid, inspector, title, description, file details, metadata extraction, search, filters and sort. Reuse staff preview and existing editing controls. | Find an older photo in a library of over 200 files by camera and capture date. Inspect a rotated image, a PDF and an animation on desktop and mobile. |
| 2 · Organize and choose | Nested folders, tags, move operations and the shared searchable image picker. | Move a published asset, find it by tag and choose it on a page. Its original URL and existing references still work. |
| 3 · Recover and batch | Implement Media Trash and restore first. Then add multi-upload, bulk metadata, tagging, moves and reviewed batch deletion. | A mixed batch reports invalid uploads, stale edits and in-use files independently. Restore a trashed file after a backup round trip and publish it under the same URL. |
| 4 · Convert to WebP | Validate libwebp packaging and quality, then add single and bulk conversion with a size comparison. | Convert a published restricted PNG. Its WebP draft retains transparency and audience, stays private, survives cache clearing and backups, and can be published independently. |
| 5 · Manage variations | Inspect and clear individual or all cached sizes through authorized actions. | Inspecting status creates no files. Clear one size, verify other sizes and the original remain, then request it again and verify regeneration. |
| 6 · Crop for templates | Focus editor, named presets, preview and delivery through the image helper. | Compare actual template output with previews for a rotated image and subjects near all four edges. Changing focus updates crops while proportional copies and original bytes stay unchanged. |

## Implementation notes

- Extend [MediaAsset and IMediaLibrary](../src/Oakhaven.Core/Media.cs) and [EF persistence](../src/Oakhaven.Persistence.EntityFrameworkCore/MediaLibrary.cs) with nullable descriptive, photo, focus, folder and Trash fields. Add folder, tag and explicit asset–tag rows with stable keys. Index common folder, date, status and tag queries. Keep original storage keyed by GUID. Test normalization, null ordering and root folder uniqueness across all four providers.
- Extract only capture time, offset if present, camera make and model at upload. Preserve local capture time when no offset exists. Missing or malformed optional fields should not reject an otherwise valid image. Do not index GPS, serial numbers or arbitrary EXIF. Keep extracted metadata staff-only. Re-encoded copies strip embedded metadata, but the original download can still contain it.
- Extend [the Razor handlers](../src/Oakhaven.AspNetCore/Pages/MediaLibrary.cshtml.cs) with protected writes and per-file outcomes. Retain staff access for browsing and editing, publisher checks for publication and Trash, and member-manager checks for audience changes. Propose staff access to clear an individual asset's cache. Check access on [every delivery path](../src/Oakhaven.AspNetCore/Pages/Media.cshtml.cs) before opening a cached file.
- Extend [MediaRenditions](../src/Oakhaven.AspNetCore/MediaImages.cs) for cache inspection, targeted eviction and cropping. Let [CmsImageAsync](../src/Oakhaven.AspNetCore/MediaFiles.cs) take an optional preset. Test old and new URLs for draft, restricted, trashed and restored files. Match cache keys to source, preset, size and focus revision, independent of unrelated metadata edits.
- Oakhaven currently [uses one alpha migration per provider](../README.md). Update the initial models and snapshots for SQLite, SQL Server, PostgreSQL and MySQL with each schema change. Verify against disposable data. Keep existing site data untouched. Carrying an older site forward requires an explicit import or upgrade plan. For an import, retain IDs and URLs, start existing files in Unfiled, and backfill photo fields from the originals in resumable batches.
- [SiteBackup](../src/Oakhaven.Persistence.EntityFrameworkCore/SiteBackup.cs) exports rows and enumerates media binaries separately. Include Trash in both binary export and restore validation even if normal queries filter it out. Verify nested folders, tags, metadata, focus and active and trashed originals round-trip across providers. Exclude generated copies.

## Try the concept

Open the [interactive concept](./media-browser.html) locally. It uses fictional files and sizes, with no connection to the CMS. **Reset demo** restores the examples.

- Search for **Canon**, select **harbor.jpg** and move the focus point between the sun and the lighthouse. Compare the card and header.
- Choose **Convert to WebP**. Check the new draft, then use **View original** to return to the published image. The simulation demonstrates the workflow only. Its example sizes are not encoder measurements.
- Reset the demo, check **harbor.jpg** and **home-kit.png**, and choose **Move to Trash**. The harbor image is in use. Confirm the eligible move, then recover the shirt from Media Trash.

The broader [CMS design](./CMS-Design.md#media--digital-asset-management) also covers replacement history, rights and additional media formats, which remain separate work.

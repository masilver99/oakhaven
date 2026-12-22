# WebP conversion benchmark

**December 2026** · Measured for [Convert to WebP](./Media-Library-Plan.md#convert-to-webp) before choosing its defaults.

## Encoder

Oakhaven calls Google's **libwebp 1.6.0** directly ([WebPEncoder](../src/Oakhaven.AspNetCore/WebPEncoder.cs)), using the MIT-licensed native builds in `Imazen.WebP.NativeRuntime.All` 1.6.1 for Windows, Linux and macOS on x64 and Arm64. The settings follow Paint.NET's WebP plug-in, [pdn-webp 1.6.0](https://github.com/0xC0000054/pdn-webp/blob/v1.6.0/src/WebP/WebP.cpp):

- `WebPConfigPreset` with the Photo preset at the chosen quality, then `method = 6` and `thread_level = 1`.
- Alpha is imported only when a pixel is not fully opaque (`WebPPictureImportRGBA`, otherwise `RGBX`).
- Lossless sets `lossless = 1`, ARGB input and the photo image hint.

SkiaSharp 4.159 also contains libwebp, but it does not export the libwebp API and its encoder exposes only lossy or lossless and a quality. It cannot select a preset or method, so it is used only for decoding and the existing resized copies.

Packaging notes:

- The Linux `libwebp.so` requires `libsharpyuv.so.0` but the package ships `libsharpyuv.so`, and its runpath points at the publisher's build machine. Loading the packaged `libsharpyuv` first lets the loader match it by soname. This was verified with a self-contained linux-x64 publish under WSL Ubuntu 22.04, which produced byte-identical output sizes to Windows.
- The packages target glibc. Alpine (musl) has no build. There, `WebPEncoder.Version` is null and the inspector explains that conversion is unavailable.
- macOS was not run.

## Method

The benchmark was run once per process on Windows x64 using a release build. Photos were Windows Spotlight and theme wallpapers at 3840 × 2400, which are mostly smooth gradients. Text and logo images were rendered with Skia. **Skia 82** is Oakhaven's existing resize encoding (SkiaSharp at quality 82) applied at the same dimensions. PSNR is over RGB weighted by alpha. Alpha PSNR 99 means alpha was preserved exactly. *Max* is the largest single channel error. Peak is the process working set.

| Image | Source | Setting | Output | Time | Peak | PSNR | Max |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: |
| Landscape photo, JPEG | 1.53 MB | Photo 95 (Paint.NET) | 447 KB | 1.35 s | 86 MB | 45.5 | 50 |
| | | **Photo 90** | **268 KB** | 1.23 s | 83 MB | 44.3 | 51 |
| | | Photo 85 | 208 KB | 1.00 s | 82 MB | 43.4 | 59 |
| | | Lossless | 2.93 MB | 6.07 s | 262 MB | exact | 0 |
| | | Skia 82 | 192 KB | 0.39 s | 116 MB | 43.1 | 62 |
| Scene photo, JPEG | 807 KB | Photo 95 | 216 KB | 0.76 s | 82 MB | 48.5 | 35 |
| | | **Photo 90** | **110 KB** | 0.69 s | 80 MB | 47.9 | 38 |
| | | Photo 85 | 71 KB | 0.71 s | 80 MB | 47.2 | 40 |
| | | Lossless | 1.61 MB | 3.60 s | 235 MB | exact | 0 |
| | | Skia 82 | 63 KB | 0.36 s | 114 MB | 47.1 | 39 |
| Fine text, PNG | 168 KB | Photo 95 | 241 KB | 0.24 s | 42 MB | 51.9 | 8 |
| | | Photo 90 | 210 KB | 0.26 s | 42 MB | 48.7 | 21 |
| | | **Lossless** | **4.7 KB** | 0.11 s | 58 MB | exact | 0 |
| | | Skia 82 | 185 KB | 0.08 s | 46 MB | 44.5 | 20 |
| Transparent logo, PNG | 57 KB | Photo 95 | 31 KB | 2.31 s | 55 MB | 50.1 | 20 |
| | | Photo 90 | 25 KB | 2.22 s | 56 MB | 48.5 | 28 |
| | | **Lossless** | **27 KB** | 0.32 s | 46 MB | exact | 0 |
| | | Skia 82 | 26 KB | 0.06 s | 46 MB | 47.1 | 39 |
| 50 MP photo, JPEG | 1.77 MB | Photo 90 | 896 KB | 4.37 s | 315 MB | 47.7 | 30 |
| | | Lossless | 8.32 MB | 14.6 s | 1.4 GB | exact | 0 |

All lossy settings stored alpha exactly, because libwebp's default alpha quality is 100.

At 100%, Photo 90 and Photo 95 were visually indistinguishable on both photos, including smooth gradients, edges and the sunset band. Photo 85 and Skia 82 showed faint blocking in flat sky. Text was legible at every setting, but every lossy result was *larger* than the PNG. Alpha edges and the blurred shadow looked clean in every mode.

## Decisions

- **Photo 90 is the default for JPEG.** It is about 40–50% smaller than Paint.NET's 95, with no visible difference here. The quality slider remains, and the inspector names Paint.NET's 95 for editors who prefer it.
- **Lossless is the default for PNG and GIF.** It is exact and was far smaller for text and slightly smaller than Photo 95 for the logo. "Best for each file" in bulk conversion uses the same rule.
- **Lossless is limited to 25 megapixels.** Its peak is about 28 bytes per pixel, so a 50 MP lossless encode needs 1.4 GB. Above the limit, editors choose Photo.
- **One full-size encode runs at a time.** Each compare and create waits its turn. Resized copies keep their own gate and are not blocked.
- **Larger output is flagged rather than refused.** For example, lossless on a JPEG photo was 2–4 times its source. Output above the 10 MB file limit is refused.
- **Colour.** Images are decoded to sRGB, converting any embedded profile, and written without a profile, which browsers treat as sRGB. A test checks a Display P3 PNG. Output never carries EXIF, XMP or ICC chunks.

**Limitations:** two photos is a small sample and neither has fine natural texture like grass or crowds. Recheck the default with real match-day photos before release. The benchmark harness was not committed; it decodes with `MediaImages.DecodeUpright` and calls `WebPEncoder.Encode` once per process.

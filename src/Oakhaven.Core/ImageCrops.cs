using System.Globalization;

namespace Oakhaven.Core;

/// <summary>
/// The subject of an image, in hundredths of a percent of its displayed width and height after camera orientation:
/// 0 is the left or top edge and 10000 the right or bottom edge. An image without one is centered.
/// </summary>
public readonly record struct MediaFocus(int X, int Y)
{
    public const int Scale = 10000;
    public static readonly MediaFocus Center = new(Scale / 2, Scale / 2);
    public bool IsValid => X is >= 0 and <= Scale && Y is >= 0 and <= Scale;
    public string Describe() => FormattableString.Invariant($"{X / 100d:0.##}% across, {Y / 100d:0.##}% down");
}

/// <summary>
/// A named shape a template shows images in, such as a square player card or a wide page header. Templates opt in by
/// name; ordinary images keep their full composition.
/// </summary>
public sealed record ImageCrop(string Key, string Label, int RatioWidth, int RatioHeight)
{
    public double Ratio => (double)RatioWidth / RatioHeight;
    public string CssClass => "crop-" + Key;
}

/// <summary>
/// One geometry for previews and delivery. The browser crops with <c>object-fit: cover</c>, which shows the largest
/// rectangle of the box's shape inside the image; <c>object-position</c> chooses where along the spare width or height
/// that rectangle sits. The server only decides the position, so focus changes never touch image files.
/// </summary>
public static class FocusCrop
{
    /// <summary>
    /// The largest rectangle of the ratio inside the image, centered on the focus and clamped to the edges, in pixels
    /// of the displayed image. A subject near an edge stays inside the rectangle even when it cannot be centered.
    /// </summary>
    public static (double Left, double Top, double Width, double Height) Rectangle(int width, int height, double ratio,
        MediaFocus focus)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (!(ratio > 0) || double.IsInfinity(ratio)) throw new ArgumentOutOfRangeException(nameof(ratio));
        double cropWidth = width, cropHeight = width / ratio;
        if (cropHeight > height) (cropWidth, cropHeight) = (height * ratio, height);
        var left = Math.Clamp((double)focus.X / MediaFocus.Scale * width - cropWidth / 2, 0, width - cropWidth);
        var top = Math.Clamp((double)focus.Y / MediaFocus.Scale * height - cropHeight / 2, 0, height - cropHeight);
        return (left, top, cropWidth, cropHeight);
    }

    /// <summary>
    /// The <c>object-position</c> percentages that show <see cref="Rectangle"/> under <c>object-fit: cover</c>. With
    /// cover, X% places the image so that X% of its spare width lies to the left of the box.
    /// </summary>
    public static (double X, double Y) Position(int width, int height, double ratio, MediaFocus focus)
    {
        var (left, top, cropWidth, cropHeight) = Rectangle(width, height, ratio, focus);
        // Under half a pixel spare means the shapes match, and the position along that axis does not matter.
        static double Percent(double offset, double spare) => spare < 0.5 ? 50 : Math.Clamp(offset / spare * 100, 0, 100);
        return (Percent(left, width - cropWidth), Percent(top, height - cropHeight));
    }

    /// <summary>
    /// How much wider than the box the image is drawn, so a template's <c>sizes</c> can ask for enough pixels. A square
    /// crop of a 2:1 image draws the image at twice the box width.
    /// </summary>
    public static double Overscan(int width, int height, double ratio) =>
        width / Rectangle(width, height, ratio, MediaFocus.Center).Width;

    /// <summary>
    /// Multiplies each length in a <c>sizes</c> attribute, keeping its media conditions and any <c>auto</c>, such as
    /// <c>(min-width: 800px) 400px, 100vw</c> into <c>(min-width: 800px) calc(400px * 2), calc(100vw * 2)</c>.
    /// </summary>
    public static string ScaleSizes(string sizes, double factor)
    {
        if (factor <= 1.0001) return sizes;
        var scale = factor.ToString("0.###", CultureInfo.InvariantCulture);
        var entries = new List<string>();
        var (depth, start) = (0, 0);
        for (var i = 0; i <= sizes.Length; i++)
        {
            if (i < sizes.Length)
            {
                if (sizes[i] == '(') depth++;
                else if (sizes[i] == ')') depth--;
                if (sizes[i] != ',' || depth != 0) continue;
            }
            var entry = sizes[start..i].Trim();
            start = i + 1;
            if (entry.Length == 0) continue;
            // "auto" lets the browser measure the laid-out box, which already accounts for the crop.
            if (entry.Equals("auto", StringComparison.OrdinalIgnoreCase)) { entries.Add(entry); continue; }
            // The length is the last token: a plain length such as 50vw, or a function such as calc(...) or min(...).
            var cut = entry.Length;
            if (entry.EndsWith(')'))
            {
                var level = 0;
                for (cut = entry.Length - 1; cut >= 0; cut--)
                {
                    if (entry[cut] == ')') level++;
                    else if (entry[cut] == '(' && --level == 0) break;
                }
                while (cut > 0 && char.IsLetter(entry[cut - 1])) cut--;
            }
            else cut = entry.LastIndexOf(' ') + 1;
            var condition = entry[..cut].TrimEnd();
            var length = entry[cut..];
            entries.Add((condition.Length > 0 ? condition + " " : "") + $"calc({length} * {scale})");
        }
        return string.Join(", ", entries);
    }
}

public sealed partial class PageDefinitionsBuilder
{
    private readonly List<ImageCrop> crops = [];

    /// <summary>Registers a named image shape that templates can show images in, such as 1:1 for a player card.</summary>
    public void ImageCrop(string key, string label, int ratioWidth, int ratioHeight)
    {
        // The key becomes a CSS class name, so it may not contain dots or other selector characters.
        if (string.IsNullOrEmpty(key) || !System.Text.RegularExpressions.Regex.IsMatch(key, @"\A[a-zA-Z][a-zA-Z0-9_-]{0,39}\z"))
            throw new ArgumentException($"Image crop key '{key}' must start with a letter and use only letters, digits, - and _.");
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (ratioWidth is < 1 or > 100 || ratioHeight is < 1 or > 100)
            throw new ArgumentException($"Image crop '{key}' needs a ratio between 1 and 100 on each side.");
        if (crops.Any(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Duplicate image crop '{key}'.");
        crops.Add(new(key, label, ratioWidth, ratioHeight));
    }
}

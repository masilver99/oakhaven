using Microsoft.AspNetCore.Mvc;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore.Pages;

/// <summary>
/// The focus point is a pair of fractions stored with the asset. Templates crop in the browser around it, so saving
/// changes no image file: the original, its cached copies and its URLs stay as they are.
/// </summary>
public sealed partial class MediaLibraryModel
{
    public IReadOnlyList<ImageCrop> Crops => definitions.ImageCrops;

    private const string NoFocus = "Only still images of known size can have a focus point.";

    // Number inputs always submit a dot as the decimal separator, whatever the server's culture.
    private static decimal? Percent(string? value) =>
        decimal.TryParse(value, System.Globalization.NumberStyles.AllowDecimalPoint | System.Globalization.NumberStyles.AllowLeadingWhite |
            System.Globalization.NumberStyles.AllowTrailingWhite, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            && parsed is >= 0 and <= 100 ? parsed : null;

    public IActionResult OnPostFocus(Guid id, int version, string? focusX, string? focusY, bool reset = false, int p = 1)
    {
        if (!ModelState.IsValid) return Show(p, "Reload the page and try again.", id);
        if (library.Get(id) is not { } asset) return NotFound();
        if (!asset.Croppable) return Show(p, NoFocus, id);
        MediaFocus? focus = null;
        if (!reset)
        {
            if (Percent(focusX) is not { } x || Percent(focusY) is not { } y)
                return Show(p, "Enter the focus point as percentages from 0 to 100.", id);
            focus = new MediaFocus((int)Math.Round(x * 100), (int)Math.Round(y * 100));
        }
        return library.SetFocus(id, version, focus) switch
        {
            MediaChange.Saved => LocalRedirect(Link(id, p, notice: focus is null
                ? "Focus reset to center. Crops follow the center of the image."
                : "Focus saved. Crops on pages using this file follow it now; the original and its copies are unchanged.") + "#focus"),
            MediaChange.Stale => Show(p, "This file changed since you opened it. Reload, then set the focus again.", id),
            MediaChange.InvalidPlacement => Show(p, NoFocus, id),
            _ => NotFound()
        };
    }
}

using System.Globalization;
using System.Text.RegularExpressions;

namespace Oakhaven.Core;

public sealed record FieldOption(string Key, string Label);

// A group controls presentation. Each owner stores its own values under the original field keys.
public sealed class PropertyGroup
{
    public IReadOnlyList<Field> Fields { get; }

    public PropertyGroup(string label, params Field[] fields)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (fields.Length == 0) throw new ArgumentException("A property group needs fields.");
        Fields = Array.AsReadOnly(fields.Select(f => f.Freeze(label)).ToArray());
    }
}

public sealed partial record Field(string Key, string Label, string Group = "", string Input = "text",
    bool Required = false, IReadOnlyList<FieldOption>? Options = null, string? Hint = null,
    decimal? Minimum = null, decimal? Maximum = null, int? Scale = null,
    IReadOnlyList<Field>? Children = null, string? TargetType = null, int? MaxRows = null)
{
    private sealed record Kind(string Editor, Func<string, bool> Valid, string Error);
    private static readonly IReadOnlyDictionary<string, Kind> Types = new Dictionary<string, Kind>
    {
        ["reference"] = new("reference", s => TryId(s, out _), "Choose a content item."),
        ["link"] = new("link", s => TryPage(s, out _) || IsWebAddress(s), "Choose a page or enter an HTTP or HTTPS address."),
        ["repeater"] = new("repeater", _ => true, ""),
        ["text"] = new("text", _ => true, ""),
        // Stores an asset ID. Publishing checks that the asset itself is published.
        ["media"] = new("media", s => Guid.TryParseExact(s, "D", out _), "Choose a media file."),
        ["textarea"] = new("textarea", _ => true, ""),
        // A strict HTML subset. See RichText for the format and how it renders.
        ["richtext"] = new("richtext", s => RichText.Error(s) == null, "Use only the formatting the editor provides."),
        ["date"] = new("date", s => DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out _), "Enter a valid date."),
        ["time"] = new("time", s => TimeOnly.TryParseExact(s, "HH:mm", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out _), "Enter a valid time in hours and minutes."),
        ["url"] = new("url", IsWebAddress,
            "Enter an absolute HTTP or HTTPS address."),
        ["integer"] = new("number", s => !s.Contains('\0') && long.TryParse(s, NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out _), "Enter a whole number."),
        // At most 28 digits, so parsing can never silently round the submitted value.
        ["decimal"] = new("number", s => Regex.IsMatch(s, @"\A-?[0-9]+(?:\.[0-9]+)?\z") &&
            s.Count(char.IsAsciiDigit) <= 28, "Enter a decimal with at most 28 digits."),
        ["boolean"] = new("select", _ => true, ""),
        ["choice"] = new("select", _ => true, "")
    };
    private static readonly IReadOnlyList<FieldOption> BooleanOptions =
        Array.AsReadOnly<FieldOption>([new("true", "Yes"), new("false", "No")]);

    public string Editor => Types[Input].Editor;
    public IReadOnlyList<FieldOption>? Choices => Input == "boolean" ? BooleanOptions : Options;

    internal Field Freeze(string group, int depth = 0)
    {
        if (!Types.ContainsKey(Input)) throw new ArgumentException($"Unsupported field input '{Input}' on '{Key}'.");
        if (Input == "choice")
        {
            if (Options is not { Count: > 0 } || Options.Any(o => string.IsNullOrWhiteSpace(o.Key) ||
                o.Key.Trim() != o.Key || string.IsNullOrWhiteSpace(o.Label)) ||
                Options.DistinctBy(o => o.Key, StringComparer.OrdinalIgnoreCase).Count() != Options.Count)
                throw new ArgumentException($"Provide unique option keys and labels for '{Key}'.");
        }
        else if (Options != null) throw new ArgumentException($"Only choice fields accept options on '{Key}'.");
        if (Minimum > Maximum || Scale is < 0 or > 28 || Scale != null && Input != "decimal" ||
            (Minimum != null || Maximum != null) && Editor != "number")
            throw new ArgumentException($"Invalid numeric constraints on '{Key}'.");
        if ((Input == "reference") != (TargetType != null) ||
            (Input == "repeater") != (Children != null) || (Input != "repeater" && MaxRows != null) ||
            Children is { Count: 0 } || MaxRows is < 1 or > 50 || depth > 3)
            throw new ArgumentException($"Invalid structured field '{Key}'.");
        return this with
        {
            Group = group,
            Options = Options == null ? null : Array.AsReadOnly(Options.ToArray()),
            Children = Children == null ? null : PageDefinitionsBuilder.ValidateFields(Key, Children, depth + 1)
        };
    }

    internal bool AcceptsPrevious(Field old) =>
        Key == old.Key && Input == old.Input && TargetType == old.TargetType &&
        (MaxRows ?? 50) >= (old.MaxRows ?? 50) &&
        (old.Children ?? []).All(c => Children?.Any(f => f.AcceptsPrevious(c)) == true) &&
        (Children ?? []).All(c => !c.Required || old.Children?.Any(f => f.Key == c.Key && f.Required) == true) &&
        (old.Options ?? []).All(o => Options?.Any(c => c.Key == o.Key) == true) &&
        (Minimum == null || Minimum <= old.Minimum) && (Maximum == null || Maximum >= old.Maximum) &&
        (Scale ?? 28) >= (old.Scale ?? 28);

    // Missing values are checked separately at publication.
    public string? ValueError(string value, bool publishing = false, Func<int, string?, bool>? available = null,
        Func<Guid, string?>? media = null)
    {
        if (value is null) return "Enter a value or leave this field empty.";
        if (string.IsNullOrWhiteSpace(value) && publishing && Required) return "A value is required.";
        if (value.Length == 0) return null;
        if (Children != null) return RowError(value, publishing, available, media);
        if (available != null && (Input == "reference" && TryId(value, out var id) || Input == "link" && TryPage(value, out id))
            && !available(id, TargetType)) return "Choose a published target of the correct type.";
        var kind = Types[Input];
        if (Input == "richtext")
        {
            if (RichText.Error(value) is string textError) return textError;
            if (available != null && RichText.PageLinks(value).Any(page => !available(page, null)))
                return "A link in the text points to a page that is not published.";
            return null;
        }
        if (!kind.Valid(value)) return kind.Error;
        if (media != null && Input == "media" && media(Guid.ParseExact(value, "D")) is string mediaError) return mediaError;
        if (Choices != null && !Choices.Any(o => o.Key == value)) return "Choose a listed option.";
        if (Editor == "number")
        {
            var number = decimal.Parse(value, CultureInfo.InvariantCulture);
            if (number < Minimum) return FormattableString.Invariant($"Enter at least {Minimum}.");
            if (number > Maximum) return FormattableString.Invariant($"Enter at most {Maximum}.");
            var dot = value.IndexOf('.');
            if (Scale is int scale && dot >= 0 && value.Length - dot - 1 > scale)
                return $"Use at most {scale} decimal places.";
        }
        return null;
    }

    public static string? FirstError(IEnumerable<Field> fields, IReadOnlyDictionary<string, string> values,
        bool publishing = false, Func<int, string?, bool>? available = null, Func<Guid, string?>? media = null)
    {
        foreach (var field in fields)
            if (field.ValueError(values.GetValueOrDefault(field.Key, ""), publishing, available, media) is string error)
                return (field.Group.Length == 0 ? "" : field.Group + " / ") + $"{field.Label} — {error}";
        return null;
    }
}

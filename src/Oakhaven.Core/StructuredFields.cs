using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Oakhaven.Core;

public sealed record FieldRow(Guid Id, IReadOnlyDictionary<string, string> Values)
{
    public string Value(string key) => Values.GetValueOrDefault(key, "");
}

public sealed partial record Field
{
    private static readonly JsonSerializerOptions RowOptions = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static bool TryId(string value, out int id) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id) &&
        id > 0 && value[0] != '0' && !value.Contains('\0');

    public static bool TryPage(string value, out int id)
    {
        id = 0;
        return value.StartsWith("page:", StringComparison.Ordinal) && TryId(value[5..], out id);
    }

    public static bool IsWebAddress(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" &&
        uri.IsWellFormedOriginalString() && uri.Host.Length > 0;

    public static IReadOnlyList<FieldRow> Rows(string value) => value == "" ? [] :
        JsonSerializer.Deserialize<FieldRow[]>(value, RowOptions) ?? throw new JsonException();

    private string? RowError(string value, bool publishing, Func<int, string?, bool>? available, Func<Guid, string?>? media)
    {
        if (value.Length > 10000) return "Keep the group under 10,000 characters.";
        IReadOnlyList<FieldRow> rows;
        try { rows = Rows(value); }
        catch (JsonException) { return "Invalid group data."; }
        if (rows.Count > (MaxRows ?? 50)) return $"Use at most {MaxRows ?? 50} rows.";
        if (publishing && Required && rows.Count == 0) return "Add at least one row.";
        var ids = new HashSet<Guid> { Guid.Empty };
        var keys = Children!.Select(f => f.Key).ToHashSet();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row == null || !ids.Add(row.Id) || row.Values == null || row.Values.Keys.Any(k => !keys.Contains(k)))
                return $"Invalid row {i + 1}.";
            if (FirstError(Children!, row.Values, publishing, available, media) is string error)
                return $"Row {i + 1} / {error}";
        }
        return null;
    }
}

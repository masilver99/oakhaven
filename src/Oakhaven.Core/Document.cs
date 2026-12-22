namespace Oakhaven.Core;

// Keep the original JSON property names and defaults readable across revisions.
public sealed record Document(
    IReadOnlyDictionary<string, string> Fields,
    IReadOnlyList<WidgetInstance> Body,
    string BannerMode = "inherit",
    string Banner = "",
    string? ItemName = null,
    IReadOnlyList<SectionInstance>? Sections = null,
    PageAccess? Access = null)
{
    /// <summary>Blocks in the page body, in order. Each is a registered widget the page type allows.</summary>
    public IReadOnlyList<WidgetInstance> Body { get; init; } = Body ?? [];

    public string Value(string key) => Fields.GetValueOrDefault(key, "");
    public string Title => ItemName ?? Value("title");
    public bool HasValidStructure() =>
        Body.Count <= 50 && BannerMode is "inherit" or "custom" or "hidden" && Access is null or { IsValid: true };
}

namespace Oakhaven.Core;

// Keep the original JSON property names and defaults readable across revisions.
public sealed record TextBlock(string Heading, string Body);

public sealed record Document(
    IReadOnlyDictionary<string, string> Fields,
    IReadOnlyList<TextBlock> Blocks,
    string BannerMode = "inherit",
    string Banner = "",
    string? ItemName = null,
    IReadOnlyList<SectionInstance>? Sections = null,
    PageAccess? Access = null)
{
    public string Value(string key) => Fields.GetValueOrDefault(key, "");
    public string Title => ItemName ?? Value("title");
    public bool HasValidStructure() =>
        Blocks.Count <= 50 && BannerMode is "inherit" or "custom" or "hidden" && Access is null or { IsValid: true };
}

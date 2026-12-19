namespace Oakhaven.Core;

public sealed record SeedPage(string Path, string Type, Document Content, string? ParentPath = null);

public interface ISiteInitializer
{
    // Apply provider migrations and insert the supplied pages only on an empty site.
    void Initialize(IReadOnlyList<SeedPage> pages);
}

namespace Oakhaven.Core;

public sealed record LayoutLayer(int PageId, int Revision, Document Content);
public sealed record ResolvedSection(SectionInstance Section, int PageId, int Revision, string Title, double Rank);
public sealed record ResolvedLayout(string Banner, IReadOnlyList<ResolvedSection> Sections);

public static class LayoutResolver
{
    // Apply only the changes that travel down the branch, then all local changes.
    public static ResolvedLayout Resolve(IEnumerable<LayoutLayer> ancestors, Document? local = null)
    {
        var sections = new Dictionary<Guid, ResolvedSection>();
        var banner = "";
        foreach (var layer in ancestors) Apply(layer, true);
        if (local != null) Apply(new(0, 0, local), false);
        return new(banner, sections.Values.OrderBy(s => s.Section.Position, StringComparer.Ordinal)
            .ThenBy(s => s.Rank).ThenBy(s => s.Section.Id).ToList());

        void Apply(LayoutLayer layer, bool ancestor)
        {
            var doc = layer.Content;
            if (doc.BannerMode != "inherit")
                banner = doc.BannerMode == "custom" ? doc.Banner : "";

            foreach (var section in doc.Sections ?? [])
            {
                if (ancestor && !section.Descendants) continue;
                if (section.Hidden)
                {
                    sections.Remove(section.Id);
                    continue;
                }

                var previous = sections.GetValueOrDefault(section.Id);
                var rank = section.Rank ?? previous?.Rank ??
                    (sections.Values.Select(s => s.Rank).DefaultIfEmpty().Max() + 1);
                sections[section.Id] = new(section, layer.PageId, layer.Revision, doc.Title, rank);
            }
        }
    }
}

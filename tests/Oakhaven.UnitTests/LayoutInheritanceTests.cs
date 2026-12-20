using Oakhaven.Core;

namespace Oakhaven.UnitTests;

public sealed class LayoutInheritanceTests
{
    private readonly SectionInstance root = new(Guid.NewGuid(), "panel", 1, "before", "Root", [], Descendants: true);

    private static Document Page(params SectionInstance[] items) =>
        new(new Dictionary<string, string> { ["title"] = "Page" }, [], Sections: items);

    [Theory]
    [InlineData(false, false, "Root")]
    [InlineData(false, true, "Root")]
    [InlineData(true, false, "Child")]
    [InlineData(true, true, null)]
    public void OverrideAndHideScopesAreIndependent(bool branch, bool hidden, string? expected)
    {
        var child = root with { Label = "Child", Override = true, Descendants = branch, Hidden = hidden };
        var first = new LayoutLayer(1, 4, Page(root));
        var second = new LayoutLayer(2, 7, Page(child));
        var current = LayoutResolver.Resolve([first], second.Content);
        Assert.Equal(hidden ? null : "Child", current.Sections.SingleOrDefault()?.Section.Label);
        var descendant = LayoutResolver.Resolve([first, second]);
        Assert.Equal(expected, descendant.Sections.SingleOrDefault()?.Section.Label);
        Assert.Equal(4, Assert.Single(LayoutResolver.Resolve([first]).Sections).Revision);
    }

    [Fact]
    public void StaleHidesAreIgnoredAndDetachedCustomizationsSurvive()
    {
        var customized = root with { Override = true };
        var hidden = customized with { Hidden = true };
        Assert.Empty(LayoutResolver.Resolve([], Page(hidden)).Sections);
        Assert.Single(LayoutResolver.Resolve([], Page(customized)).Sections);
        Assert.Single(LayoutResolver.Resolve([new(1, 2, Page(hidden))], Page(customized)).Sections);
    }

    [Fact]
    public void RankOrdersRepeatedTypesAndLegacySectionsStayLocal()
    {
        var other = root with { Id = Guid.NewGuid(), Rank = -1 };
        var local = new SectionInstance(Guid.NewGuid(), "panel", 1, "before", "Local", []);
        var inherited = LayoutResolver.Resolve([new(1, 1, Page(root, other, local))]);
        Assert.Equal([other.Id, root.Id], inherited.Sections.Select(s => s.Section.Id));
    }
}

using Oakhaven.Core;
using Oakhaven.Delivery;

namespace Oakhaven.UnitTests;

public sealed class DeliveryTests
{
    [Theory]
    [InlineData("inherit", "Root")]
    [InlineData("custom", "Working")]
    [InlineData("hidden", "")]
    public void PreviewResolvesNearestPublishedAncestorOrLocalOverride(string mode, string expected)
    {
        var store = new PublishedStore();
        var preview = new PageViewBuilder(store);
        var view = preview.Build("page", 2, Page("Draft", mode, "Working"));
        Assert.Equal(expected, view.Banner);
        Assert.Equal("Draft", view.Content.Title);
        Assert.Equal("Live", Assert.Single(view.Links).Title);
    }

    [Fact]
    public void VisitorLookupNormalizesPathsAndUsesOnlyPublishedPages()
    {
        var store = new PublishedStore();
        var pages = new PublishedPages(store, new PageViewBuilder(store));
        Assert.Null(pages.Get("/missing"));
        Assert.Equal("Live", pages.Get("NEWS/")?.Content.Title);
        Assert.Equal("Root", pages.Get("/news")?.Banner);
    }

    private static Document Page(string title, string mode = "inherit", string banner = "") =>
        new(new Dictionary<string, string> { ["title"] = title }, [], mode, banner);

    private sealed class PublishedStore : IPublishedPageStore
    {
        public PublishedPage? ByPath(string path) => path == "/news" ? new("page", 2, Page("Live")) : null;
        public PublishedPage? ById(int id) => id switch
        {
            1 => new("page", null, Page("Home", "custom", "Root")),
            2 => new("page", 1, Page("Parent")),
            _ => null
        };
        public IReadOnlyList<PageLink> Navigation() => [new("/news", "Live")];
    }
}

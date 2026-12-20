using Oakhaven.Core;
using Oakhaven.Delivery;

namespace Oakhaven.UnitTests;

public sealed class RedirectTests
{
    private static Document Page(string title) => new(new Dictionary<string, string> { ["title"] = title }, []);

    private sealed class Store(Dictionary<string, int> redirects, params PublishedDescendant[] pages) : IPublishedPageStore, IPublishedContent
    {
        public PublishedItem? Get(int id, string type) => null;
        public PublishedPage? ByPath(string path) => pages.SingleOrDefault(p => p.Path == path)?.Page;
        public PublishedPage? ById(int id) => pages.SingleOrDefault(p => p.Id == id)?.Page;
        public IReadOnlyList<PageLink> Navigation() => [];
        public IReadOnlyList<PublishedDescendant> Descendants(string path) => [];
        public IReadOnlyList<PublishedDescendant> Routed() => pages;
        public int? Redirect(string path) => redirects.TryGetValue(path, out var id) ? id : null;
    }

    private sealed class Records : IPublishedRecords
    {
        private readonly CollectionRecord sam = new(Guid.NewGuid(), "Sam", "sam", new Dictionary<string, string>(), 1, 1);
        public CollectionRecord? BySlug(string key, string slug) => slug == "sam" ? sam : null;
        public CollectionRecord? ById(string key, Guid id) => null;
        public IReadOnlyList<CollectionRecord> List(string key, int offset, int count) => [sam];
        public IReadOnlyList<CollectionRecord> Search(string key, IReadOnlyList<string> terms, int count) => [];
    }

    private static PublishedPages Pages(Dictionary<string, int> redirects)
    {
        var cms = new PageDefinitionsBuilder();
        cms.Page("page", "Page");
        cms.Collection("players", "Players", [], row => row.Name);
        cms.DynamicPage("roster", "Roster", "players", "/Pages/Shared/_Website.cshtml");
        var definitions = cms.Build();
        var store = new Store(redirects,
            new(1, "/", new("page", null, Page("Home"), 1, "/")),
            new(2, "/teams", new("page", 1, Page("Teams"), 1, "/teams")),
            new(3, "/teams/squad", new("roster", 2, Page("Squad"), 1, "/teams/squad")),
            new(4, "/teams/squad/notes", new("page", 3, Page("Notes"), 1, "/teams/squad/notes")));
        return new(store, new PageViewBuilder(store, definitions, store), definitions, new Records());
    }

    [Fact]
    public void DescendantsAndRecordsFollowTheLongestRedirectedPrefix()
    {
        // /players moved to /teams/squad, then /squad-notes moved to /teams/squad/notes.
        var pages = Pages(new() { ["/players"] = 3, ["/old-teams"] = 2, ["/squad-notes"] = 4 });
        Assert.Equal("/teams/squad", pages.Redirect("/players"));
        Assert.Equal("/teams/squad/sam", pages.Redirect("/PLAYERS/sam/"));
        Assert.Equal("/teams/squad/notes", pages.Redirect("/old-teams/squad/notes"));
        Assert.Equal("/teams/squad/notes", pages.Redirect("/squad-notes"));
        Assert.Null(pages.Redirect("/players/nobody"));
        Assert.Null(pages.Redirect("/elsewhere"));
        Assert.Null(pages.Redirect("/"));
    }

    [Fact]
    public void RedirectsSkipDeletedOrUnpublishedTargets()
    {
        // A redirect to a node that is gone resolves to nothing; another redirect still works.
        Assert.Equal("/teams/squad", Pages(new() { ["/a"] = 99, ["/b"] = 2 }).Redirect("/b/squad"));
        Assert.Null(Pages(new() { ["/a"] = 99 }).Redirect("/a"));
    }
}

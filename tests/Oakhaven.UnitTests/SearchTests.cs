using Oakhaven.Core;
using Oakhaven.Delivery;

namespace Oakhaven.UnitTests;

public sealed class SearchTests
{
    private static Document Page(string title, string body, PageAccess? access = null) =>
        new(new Dictionary<string, string> { ["title"] = title },
            [new(Guid.NewGuid(), "text", 1, new Dictionary<string, string> { ["body"] = $"<p><strong>{body}</strong></p>" })],
            Access: access);

    private sealed class Store(params PublishedDescendant[] pages) : IPublishedPageStore
    {
        public PublishedPage? ByPath(string path) => pages.SingleOrDefault(p => p.Path == path)?.Page;
        public PublishedPage? ById(int id) => pages.SingleOrDefault(p => p.Id == id)?.Page;
        public IReadOnlyList<PageLink> Navigation() => [];
        public IReadOnlyList<PublishedDescendant> Descendants(string path) => [];
        public IReadOnlyList<PublishedDescendant> Routed() => pages;
        public int? Redirect(string path) => null;
    }

    private sealed class Records : IPublishedRecords
    {
        private readonly CollectionRecord[] rows =
        [
            new(Guid.NewGuid(), "Sam Brooks", "sam-brooks", new Dictionary<string, string> { ["bio"] = "Left back" }, 1, 1),
            new(Guid.NewGuid(), "Alex Stone", "alex-stone", new Dictionary<string, string> { ["bio"] = "Keeper" }, 1, 1)
        ];
        public CollectionRecord? BySlug(string key, string slug) => null;
        public CollectionRecord? ById(string key, Guid id) => null;
        public IReadOnlyList<CollectionRecord> List(string key, int offset, int count) => rows;
        public IReadOnlyList<CollectionRecord> Search(string key, IReadOnlyList<string> terms, int count) =>
            rows.Where(r => terms.All(t => r.Name.Contains(t, StringComparison.OrdinalIgnoreCase))).Take(count).ToList();
    }

    private static SiteSearch Search()
    {
        var cms = new PageDefinitionsBuilder();
        cms.Page("page", "Page");
        cms.Widget("text", "Text", "TextView", [new("body", "Body", "Text", "richtext")]);
        cms.AllowBlocks("page", "text");
        cms.MemberGroup("coaches", "Coaches");
        cms.Collection("players", "Players", [new("bio", "Biography", "Profile", "textarea")], row => row.Name);
        cms.DynamicPage("roster", "Roster", "players", "/Pages/Shared/_Website.cshtml");
        var store = new Store(
            new(1, "/", new("page", null, Page("Home", "Welcome to the river club"))),
            new(2, "/club-room", new("page", 1, Page("Club room", "River rota for members", new([])))),
            new(3, "/club-room/coaches", new("page", 2, Page("Coaching", "River drills", new(["coaches"])))),
            new(4, "/players", new("roster", 1, Page("Players", "Our squad"))),
            new(5, "/club-room/squad", new("roster", 2, Page("Squad", "Private squad"))));
        return new(store, cms.Build(), new Records());
    }

    [Fact]
    public void ResultsOnlyIncludePagesTheVisitorCanOpen()
    {
        var search = Search();
        Assert.Equal(new SearchResult("Home", "/", "Welcome to the river club"), Assert.Single(search.Search("river", null).Items));
        Assert.Equal(["/", "/club-room"], search.Search("river", new HashSet<string>()).Items.Select(r => r.Path));
        Assert.Equal(["/", "/club-room", "/club-room/coaches"],
            search.Search("RIVER", new HashSet<string> { "coaches" }).Items.Select(r => r.Path));
    }

    [Fact]
    public void RecordsInheritTheirDirectoryAudience()
    {
        var search = Search();
        var anonymous = search.Search("sam", null).Items;
        Assert.Equal(new SearchResult("Sam Brooks", "/players/sam-brooks", "Left back"), Assert.Single(anonymous));
        Assert.Equal(["/club-room/squad/sam-brooks", "/players/sam-brooks"],
            search.Search("sam", new HashSet<string>()).Items.Select(r => r.Path));
    }

    [Fact]
    public void TitleMatchesRankFirstAndEveryTermMustMatch()
    {
        var search = Search();
        var results = search.Search("club", new HashSet<string>()).Items;
        Assert.Equal(["/club-room", "/"], results.Select(r => r.Path));
        Assert.Empty(search.Search("river nothing", null).Items);
        Assert.Empty(search.Search("r", null).Items);
        Assert.Empty(search.Search(new string('a', 101), null).Items);
        var limited = search.Search("river", new HashSet<string>(), 1);
        Assert.True(limited.More);
        Assert.Single(limited.Items);
    }
}

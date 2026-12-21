using Oakhaven.Authoring;
using Oakhaven.Core;

namespace Oakhaven.UnitTests;

public sealed class AuthoringTests
{
    private readonly Store store = new();
    private readonly IPageAuthoring authoring;

    public AuthoringTests()
    {
        var builder = new PageDefinitionsBuilder();
        builder.Page("article", "Article", new Field("byline", "Byline", "Author", Required: true));
        authoring = new PageAuthoring(store, builder.Build());
    }

    [Fact]
    public void TrashChecksHomeVersionAndReferencesBeforeMoving()
    {
        Assert.Equal(ChangeStatus.Invalid, authoring.MoveToTrash(1, 1).Status);
        Assert.Equal(ChangeStatus.Conflict, authoring.MoveToTrash(2, 7).Status);
        store.References = Enumerable.Range(1, 10).Select(i => $"Page {i}").ToArray();
        var blocked = authoring.MoveToTrash(2, 1);
        Assert.Equal(ChangeStatus.Invalid, blocked.Status);
        Assert.Contains("Page 8 and 2 more", blocked.Error);
        Assert.Equal(0, store.Trashes);
        store.References = [];
        Assert.Equal(new PageChange(ChangeStatus.Success, 1), authoring.MoveToTrash(2, 1));
        Assert.Equal(1, store.Trashes);
    }

    [Fact]
    public void MoveValidatesTheTargetBeforeRewritingPaths()
    {
        Assert.Equal(ChangeStatus.Invalid, authoring.Move(1, 1, 2).Status);
        Assert.Equal(ChangeStatus.Conflict, authoring.Move(2, 7, 1).Status);
        Assert.Contains("inside itself", authoring.Move(2, 1, 9).Error);
        Assert.Contains("valid URL segment", authoring.Move(2, 1, 3, "Bad Segment").Error);
        Assert.Null(store.Moved);
        Assert.Equal(new PageChange(ChangeStatus.Success, 2), authoring.Move(2, 1, 3, "news"));
        Assert.Equal((2, 3, "/news"), store.Moved);
        store.Outcome = MoveOutcome.PathTaken;
        Assert.Contains("already in use", authoring.Move(2, 1, 3, "news").Error);
        store.Outcome = MoveOutcome.Stale;
        Assert.Equal(ChangeStatus.Conflict, authoring.Move(2, 1, 3, "news").Status);
    }

    [Fact]
    public void RestoreRefusesPathsReservedSinceTheMove()
    {
        Assert.Equal(ChangeStatus.NotFound, authoring.Restore(5).Status);
        var result = authoring.Restore(4);
        Assert.Equal(ChangeStatus.Invalid, result.Status);
        Assert.Contains("/members/x is now reserved", result.Error);
    }

    [Fact]
    public void IncompletePageCanBeSavedButCannotBePublished()
    {
        var content = new Document(new Dictionary<string, string> { ["title"] = "News" }, []);
        Assert.Equal(ChangeStatus.Success, authoring.Save(2, 1, content, false).Status);
        var result = authoring.Save(2, 2, content, true);
        Assert.Equal(ChangeStatus.Invalid, result.Status);
        Assert.Contains("Author / Byline", result.Error);
        Assert.Equal(1, store.Writes);
    }

    [Fact]
    public void ParentAndAnnouncementMustBeReadyToPublish()
    {
        var content = new Document(new Dictionary<string, string> { ["title"] = "News", ["byline"] = "Editor" }, []);
        Assert.Equal("Publish the parent first.", authoring.Save(2, 1, content, true).Error);
        Assert.Equal(ChangeStatus.Invalid, authoring.Save(1, 1, content with { BannerMode = "custom" }, true).Status);
        Assert.Equal(0, store.Writes);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("members")]
    [InlineData("nested/path")]
    [InlineData("two--parts")]
    [InlineData("end\n")]
    public void InvalidSegmentsNeverReachTheStore(string segment)
    {
        Assert.Equal(ChangeStatus.Invalid, authoring.CreateDraft(1, "Title", segment, "article").Status);
    }

    [Fact]
    public void UnknownPageTypesAndFieldsAreRejected()
    {
        Assert.Equal(ChangeStatus.BadRequest, authoring.CreateDraft(1, "Page", "page", "unknown").Status);
        var content = new Document(new Dictionary<string, string> { ["title"] = "News", ["extra"] = "Value" }, []);
        Assert.Equal(ChangeStatus.BadRequest, authoring.Save(1, 1, content, false).Status);
        Assert.Equal(0, store.Writes);
    }

    private sealed class Store : IAuthoringStore
    {
        public int Writes { get; private set; }
        public PageInfo? Find(int id) => new(id, id == 1 ? null : 1, "/", "article", 1, null);
        public bool TryPublishLayout(int id, int expected, Document working) => throw new NotSupportedException();
        public bool TryAppend(int id, int expected, Document content, bool publish)
        {
            Writes++;
            return true;
        }

        public int? TryCreate(int parentId, string? path, string type, Document content) => throw new NotSupportedException();
        public PageDraft? GetDraft(int id) => throw new NotSupportedException();
        public IReadOnlyList<TreeEntry> Tree() => throw new NotSupportedException();
        public IReadOnlyList<string> References { get; set; } = [];
        public int Trashes { get; private set; }
        public IReadOnlyList<int> Branch(int id) => [id, 9];
        public IReadOnlyList<string> ReferencesTo(IReadOnlySet<int> branch) =>
            branch.SetEquals([2, 9]) ? References : throw new InvalidOperationException();
        public bool TryTrash(int id, int expected, IReadOnlyList<int> branch)
        {
            Trashes++;
            return true;
        }
        public IReadOnlyList<TrashEntry> Trashed() =>
            [new(new(4, 1, "/admin-news", "article", 2, 2), "Old", DateTimeOffset.UnixEpoch, ["/admin-news", "/members/x"], 2)];
        public bool TryRestore(int id) => false;
        public PurgeResult? TryPurge(int id) => throw new NotSupportedException();
        public (int Id, int Parent, string? Path)? Moved { get; private set; }
        public MoveOutcome Outcome { get; set; } = MoveOutcome.Moved;
        public bool TryUnpublish(int id, int expected, IReadOnlyList<int> branch) => throw new NotSupportedException();
        public MoveOutcome TryMove(int id, int expected, int parentId, string? path)
        {
            Moved = (id, parentId, path);
            return Outcome;
        }
    }
}

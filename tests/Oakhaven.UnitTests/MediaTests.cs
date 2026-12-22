using Oakhaven.Authoring;
using Oakhaven.Core;

namespace Oakhaven.UnitTests;

public sealed class MediaTests
{
    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "image/jpeg")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0 }, "image/png")]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, "image/gif")]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 1, 2, 3, 4, 0x57, 0x45, 0x42, 0x50 }, "image/webp")]
    [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31 }, "application/pdf")]
    public void SniffingUsesTheFileBytes(byte[] head, string type) => Assert.Equal(type, MediaTypes.Sniff(head)?.ContentType);

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>")]
    [InlineData("<!doctype html><script>alert(1)</script>")]
    [InlineData("RIFF....WAVE")]
    [InlineData("")]
    public void ScriptableAndUnknownFilesAreRefused(string text) =>
        Assert.Null(MediaTypes.Sniff(System.Text.Encoding.ASCII.GetBytes(text)));

    [Theory]
    [InlineData("Team Photo 2027.JPG", ".jpg", "team-photo-2027.jpg")]
    [InlineData("../../etc/passwd", ".png", "passwd.png")]
    [InlineData("<script>.html", ".pdf", "script.pdf")]
    [InlineData("", ".gif", "file.gif")]
    [InlineData("été ✓", ".webp", "t.webp")]
    public void NamesAreSafeAndMatchTheSniffedType(string name, string extension, string expected) =>
        Assert.Equal(expected, MediaTypes.SafeName(name, extension));

    private sealed class Library(MediaAsset? asset, MediaAsset? trashed = null) : IMediaLibrary
    {
        public IReadOnlyList<MediaFolder> Folders() => [];
        public FolderResult SaveFolder(Guid? id, int version, Guid? parentId, string name) => throw new NotSupportedException();
        public FolderResult DeleteFolder(Guid id, int version) => throw new NotSupportedException();
        public IReadOnlyList<string> TagNames() => [];
        public IReadOnlyDictionary<Guid, string[]> TagsFor(Guid[] ids) => new Dictionary<Guid, string[]>();
        public MediaResults Browse(MediaFilter filter, int offset, int count) => new([], 0);
        public IReadOnlyList<MediaAsset> List(int offset, int count) => [];
        public MediaAsset? Get(Guid id) => asset?.Id == id ? asset : null;
        public void Add(MediaAsset value) => throw new NotSupportedException();
        public MediaChange Update(Guid id, int expected, string alt, PageAccess? audience, bool published, MediaDetails? details = null, MediaPlacement? placement = null) => throw new NotSupportedException();
        public MediaAsset? GetTrashed(Guid id) => trashed?.Id == id ? trashed : null;
        public MediaConversionResult AddConversion(Guid sourceId, int sourceVersion, MediaConversion output) => throw new NotSupportedException();
        public Guid? FindConversion(Guid sourceId, string settings) => null;
        public MediaChange SetFocus(Guid id, int expected, MediaFocus? focus) => throw new NotSupportedException();
        public MediaChange Restore(Guid id, int expected) => throw new NotSupportedException();
        public MediaChange Purge(Guid id, int expected) => throw new NotSupportedException();
        public IReadOnlyList<Guid> PendingCleanup() => [];
        public void CleanupCompleted(Guid id) => throw new NotSupportedException();
        public MediaChange Delete(Guid id, int expected) => throw new NotSupportedException();
        public IReadOnlyList<string> UsedBy(Guid id) => [];
    }

    private sealed class Store : IAuthoringStore
    {
        public int Writes { get; private set; }
        public PageInfo? Find(int id) => new(id, id == 1 ? null : 1, id == 1 ? "/" : "/news", "page", 1, 1);
        public bool TryAppend(int id, int expected, Document content, bool publish) { Writes++; return true; }
        public PageDraft? GetDraft(int id) => throw new NotSupportedException();
        public IReadOnlyList<TreeEntry> Tree() => throw new NotSupportedException();
        public int? TryCreate(int parentId, string? path, string type, Document content) => throw new NotSupportedException();
        public bool TryPublishLayout(int id, int expected, Document working) => throw new NotSupportedException();
        public IReadOnlyList<int> Branch(int id) => throw new NotSupportedException();
        public IReadOnlyList<string> ReferencesTo(IReadOnlySet<int> branch) => throw new NotSupportedException();
        public bool TryTrash(int id, int expected, IReadOnlyList<int> branch) => throw new NotSupportedException();
        public IReadOnlyList<TrashEntry> Trashed() => throw new NotSupportedException();
        public bool TryRestore(int id) => throw new NotSupportedException();
        public PurgeResult? TryPurge(int id) => throw new NotSupportedException();
        public MoveOutcome TryMove(int id, int expected, int parentId, string? path) => throw new NotSupportedException();
        public bool TryUnpublish(int id, int expected, IReadOnlyList<int> branch) => throw new NotSupportedException();
    }

    [Fact]
    public void PublishingNeedsThePublishedAssetButDraftsDoNot()
    {
        var cms = new PageDefinitionsBuilder();
        cms.Page("page", "Page", new Field("image", "Image", "Media", "media"));
        var draft = new MediaAsset(Guid.NewGuid(), "a.png", "image/png", 1, "", "", null, false, DateTimeOffset.UnixEpoch, 1);
        Document Page(string image) => new(new Dictionary<string, string> { ["title"] = "News", ["image"] = image }, []);

        var store = new Store();
        var authoring = new PageAuthoring(store, cms.Build(), new Library(draft));
        Assert.Equal(ChangeStatus.Invalid, authoring.Save(2, 1, Page("not-a-guid"), false).Status);
        Assert.Equal(ChangeStatus.Success, authoring.Save(2, 1, Page(draft.Id.ToString()), false).Status);
        var refused = authoring.Save(2, 1, Page(draft.Id.ToString()), true);
        Assert.Equal("Media / Image — Publish this media file first.", refused.Error);
        Assert.Contains("media file", authoring.Save(2, 1, Page(Guid.NewGuid().ToString()), true).Error);

        var published = new PageAuthoring(store, cms.Build(), new Library(draft with { Published = true }));
        Assert.Equal(ChangeStatus.Success, published.Save(2, 1, Page(draft.Id.ToString()), true).Status);
        Assert.Equal(ChangeStatus.Success, published.Save(2, 1, Page(""), true).Status);
        Assert.Equal(3, store.Writes);
    }

    private sealed class Records : IRecordStore
    {
        public int Writes { get; private set; }
        public IReadOnlyList<CollectionRecord> Drafts(string key, string query, int offset, int count) => [];
        public CollectionRecord? Draft(string key, Guid id) => null;
        public RecordChange Write(string key, CollectionRecord record, bool publish) { Writes++; return new(ChangeStatus.Success, record.Id); }
    }

    [Fact]
    public void TrashedMediaCannotBePublishedFromRowsOrRecords()
    {
        var cms = new PageDefinitionsBuilder();
        var gallery = new Field("gallery", "Gallery", "Media", "repeater", Children: [new("photo", "Photo", Input: "media")]);
        cms.Page("page", "Page", gallery);
        cms.Collection("players", "Players", [new Field("portrait", "Portrait", "Profile", "media")], r => r);
        var definitions = cms.Build();
        var binned = new MediaAsset(Guid.NewGuid(), "b.png", "image/png", 1, "", "", null, false, DateTimeOffset.UnixEpoch, 2);
        var library = new Library(null, binned);
        var rows = $$$"""[{"Id":"{{{Guid.NewGuid()}}}","Values":{"photo":"{{{binned.Id}}}"}}]""";
        var page = new Document(new Dictionary<string, string> { ["title"] = "News", ["gallery"] = rows }, []);

        var store = new Store();
        var authoring = new PageAuthoring(store, definitions, library);
        Assert.Equal(ChangeStatus.Success, authoring.Save(2, 1, page, false).Status);
        var refused = authoring.Save(2, 1, page, true);
        Assert.Equal("Media / Gallery — Row 1 / Photo — This media file is in Media Trash. Restore and publish it first.", refused.Error);

        var records = new Records();
        var writer = new RecordAuthoring(definitions, records, store, library);
        var record = new CollectionRecord(Guid.Empty, "Sam", "sam",
            new Dictionary<string, string> { ["portrait"] = binned.Id.ToString() });
        Assert.Equal(ChangeStatus.Success, writer.Save("players", record, false).Status);
        Assert.Contains("Media Trash", writer.Save("players", record, true).Error);
        Assert.Equal(1, records.Writes);
    }
}

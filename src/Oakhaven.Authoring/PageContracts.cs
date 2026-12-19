using Oakhaven.Core;

namespace Oakhaven.Authoring;

public sealed record PageInfo(int Id, int? ParentId, string Path, string Type, int Draft, int? Published);
public sealed record PageDraft(PageInfo Page, Document Content);
public sealed record TreeEntry(PageInfo Page, string Title);

public enum ChangeStatus { Success, Invalid, BadRequest, NotFound, Conflict }
public sealed record PageChange(ChangeStatus Status, int? PageId = null, string? Error = null);

public interface IPageAuthoring
{
    PageDraft? GetDraft(int id);
    IReadOnlyList<TreeEntry> Tree();
    PageChange CreateDraft(int parentId, string title, string slug, string type);
    PageChange Save(int id, int expected, Document content, bool publish);
}

public interface IAuthoringStore
{
    PageInfo? Find(int id);
    PageDraft? GetDraft(int id);
    IReadOnlyList<TreeEntry> Tree();

    // Write the new identity and its first revision together. Null means the path is taken.
    int? TryCreate(int parentId, string path, string type, Document content);

    // Compare the expected revision and append atomically. False means a stale write.
    bool TryAppend(int id, int expected, Document content, bool publish);
}

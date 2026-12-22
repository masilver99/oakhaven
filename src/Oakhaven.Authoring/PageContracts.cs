using Oakhaven.Core;

namespace Oakhaven.Authoring;

public sealed record PageInfo(int Id, int? ParentId, string? Path, string Type, int Draft, int? Published);
public sealed record PageDraft(PageInfo Page, Document Content);
public sealed record TreeEntry(PageInfo Page, string Title);
public sealed record TrashEntry(PageInfo Page, string Title, DateTimeOffset TrashedAt, IReadOnlyList<string> Paths, int Count);

/// <summary>An old or alternative address that permanently redirects to a live routed page.</summary>
public sealed record RedirectEntry(string Path, int NodeId, string? Target, string Title, DateTimeOffset Created);

public sealed record PurgeResult(int Deleted, IReadOnlyList<string> Blocking);

public enum ChangeStatus { Success, Invalid, BadRequest, NotFound, Conflict }
public enum MoveOutcome { Moved, Stale, PathTaken, PathReserved, PathTooLong }
public sealed record PageChange(ChangeStatus Status, int? PageId = null, string? Error = null, bool LayoutError = false);

public interface IPageAuthoring
{
    PageDraft? GetDraft(int id);
    IReadOnlyList<TreeEntry> Tree();
    PageChange CreateDraft(int parentId, string title, string? slug, string type);
    PageChange PublishLayout(int id, int expected, Document content);
    PageChange Save(int id, int expected, Document content, bool publish);

    /// <summary>
    /// Moves a page or content item and all its descendants to Trash. Refused while published content, effective
    /// settings or published records outside the branch still reference it.
    /// </summary>
    PageChange MoveToTrash(int id, int expected);
    IReadOnlyList<TrashEntry> Trash();
    /// <summary>Returns a trashed branch to the tree with its previous drafts, publication state and access rules.</summary>
    PageChange Restore(int id);
    /// <summary>
    /// Permanently deletes a trashed branch with every revision and redirect. Staff scopes forget the deleted IDs, and
    /// IDs are never reused, so a stale link or grant cannot reach a different page later.
    /// </summary>
    PageChange DeleteForever(int id);

    /// <summary>
    /// Moves a node under another parent, optionally with a new URL segment. Descendants move with it, and the old
    /// address of a routed branch permanently redirects to the new one. Internal links use IDs and keep working.
    /// </summary>
    PageChange Move(int id, int expected, int parentId, string? segment = null);

    /// <summary>
    /// Takes a page or content item and its published descendants off the website and keeps every draft. Refused
    /// while published content, effective settings or published records outside the branch still reference it.
    /// </summary>
    PageChange Unpublish(int id, int expected);

    /// <summary>
    /// Copies a node's current draft into a new unpublished sibling named "… (copy)". A routed copy gets the first
    /// free URL segment of the form "segment-copy", "segment-copy-2" and so on. Descendants are not copied.
    /// </summary>
    PageChange Duplicate(int id);
}

public enum RedirectOutcome { Added, PathTaken, NotFound }

public interface IRedirectStore
{
    IReadOnlyList<RedirectEntry> List();
    /// <summary>Adds a redirect unless a page (live or trashed) or another redirect owns the path, in one transaction.</summary>
    RedirectOutcome TryAdd(string path, int nodeId);
    bool Remove(string path);
}

public interface IAuthoringStore
{
    PageInfo? Find(int id);
    PageDraft? GetDraft(int id);
    IReadOnlyList<TreeEntry> Tree();

    // Write the new identity and its first revision together. Null means the path is taken.
    int? TryCreate(int parentId, string? path, string type, Document content);

    // Compare the expected revision and append atomically. False means a stale write.
    bool TryPublishLayout(int id, int expected, Document working);
    bool TryAppend(int id, int expected, Document content, bool publish);

    /// <summary>IDs of the node and every live descendant.</summary>
    IReadOnlyList<int> Branch(int id);
    /// <summary>Readable names of published items, settings and records that would lose a reference to the branch.</summary>
    IReadOnlyList<string> ReferencesTo(IReadOnlySet<int> branch);
    bool TryTrash(int id, int expected, IReadOnlyList<int> branch);
    IReadOnlyList<TrashEntry> Trashed();
    bool TryRestore(int id);
    /// <summary>
    /// Deletes the trashed branch rooted at the node. Null when it is not a trash root. Refused, with the staff emails,
    /// while an account's scope covers nothing but the branch.
    /// </summary>
    PurgeResult? TryPurge(int id);
    /// <summary>Re-parents the node and rewrites branch paths, including trashed descendants, in one transaction.</summary>
    MoveOutcome TryMove(int id, int expected, int parentId, string? path);
    /// <summary>Clears the published revision of the branch, including descendants published meanwhile. False when stale.</summary>
    bool TryUnpublish(int id, int expected, IReadOnlyList<int> branch);
}

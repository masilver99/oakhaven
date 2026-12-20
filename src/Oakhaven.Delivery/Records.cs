using Oakhaven.Core;

namespace Oakhaven.Delivery;

public interface IPublishedRecords
{
    CollectionRecord? BySlug(string key, string slug);
    CollectionRecord? ById(string key, Guid id);
    IReadOnlyList<CollectionRecord> List(string key, int offset, int count);

    /// <summary>Published records whose name contains every term, ignoring case, in name order.</summary>
    IReadOnlyList<CollectionRecord> Search(string key, IReadOnlyList<string> terms, int count);
}

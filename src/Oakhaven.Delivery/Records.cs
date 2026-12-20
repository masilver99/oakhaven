using Oakhaven.Core;

namespace Oakhaven.Delivery;

public interface IPublishedRecords
{
    CollectionRecord? BySlug(string key, string slug);
    CollectionRecord? ById(string key, Guid id);
    IReadOnlyList<CollectionRecord> List(string key, int offset, int count);
}

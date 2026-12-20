using Microsoft.Extensions.DependencyInjection;
using Oakhaven.AspNetCore;
using Oakhaven.Core;
using Oakhaven.Delivery;

namespace Oakhaven.IntegrationTests;

public sealed class DeveloperApiTests
{
    private sealed record Card(string Title);

    private sealed class Cards : IOakhavenModule
    {
        public string Key => "sample.cards";
        public Version Version => new(1, 0);
        public IEnumerable<Type> RequiredServices => [typeof(PublishedCollection<Card>)];

        public void Register(PageDefinitionsBuilder cms, IServiceCollection services)
        {
            cms.Collection<Card>("cards", "Cards", [], row => new(row.Name));
            services.AddScoped(sp => sp.GetRequiredService<IPublishedCollections>().Open<Card>("cards"));
        }
    }

    private sealed class Records : IPublishedRecords
    {
        public CollectionRecord Row { get; } = new(Guid.NewGuid(), "Published", "current",
            new Dictionary<string, string>(), 4, 4);
        public CollectionRecord? BySlug(string key, string slug) =>
            key == "cards" && slug is "current" or "old" ? Row : null;
        public CollectionRecord? ById(string key, Guid id) => key == "cards" && id == Row.Id ? Row : null;
        public IReadOnlyList<CollectionRecord> List(string key, int offset, int count) =>
            key == "cards" && offset == 0 && count == 1 ? [Row] : [];
        public IReadOnlyList<CollectionRecord> Search(string key, IReadOnlyList<string> terms, int count) => [];
    }

    [Fact]
    public void ModuleCanExposeTypedReadsWithoutAPersistenceDependency()
    {
        var records = new Records();
        using var services = new ServiceCollection().AddOakhaven(cms => cms.Page("home", "Home"), new Cards())
            .AddSingleton<IPublishedRecords>(records).BuildServiceProvider(validateScopes: true);
        using var scope = services.CreateScope();
        var cards = scope.ServiceProvider.GetRequiredService<PublishedCollection<Card>>();
        var item = Assert.Single(cards.List(0, 1));
        Assert.Equal(new PublishedRecord<Card>(records.Row.Id, "current", 4, new("Published")), item);
        Assert.Equal(item, cards.ById(records.Row.Id));
        Assert.Equal(item, cards.BySlug("old"));
        Assert.Null(cards.BySlug("missing"));
        Assert.Null(cards.ById(Guid.Empty));
        Assert.Empty(cards.List(1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => cards.List(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => cards.List(0, 0));
        var collections = scope.ServiceProvider.GetRequiredService<IPublishedCollections>();
        Assert.Throws<InvalidOperationException>(() => collections.Open<string>("cards"));
        Assert.Throws<InvalidOperationException>(() => collections.Open<Card>("missing"));
        Assert.DoesNotContain(typeof(Card).FullName!, services.GetRequiredService<PageDefinitions>().Manifest);
    }

    [Fact]
    public void ModuleKeysAreUnique() =>
        Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddOakhaven(cms => cms.Page("home", "Home"), new Cards(), new Cards()));
}

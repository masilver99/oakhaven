using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.AspNetCore;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Delivery;
using Oakhaven.Persistence.EntityFrameworkCore;
using Oakhaven.Persistence.MySql;
using Oakhaven.Persistence.Postgres;
using Oakhaven.Persistence.SqlServer;

namespace Oakhaven.IntegrationTests;

public sealed class ProviderTests
{
    private sealed class ServerFactAttribute : FactAttribute
    {
        public ServerFactAttribute(string name)
        {
            if (Environment.GetEnvironmentVariable("OAKHAVEN_REQUIRE_SERVERS") != "1" &&
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OAKHAVEN_TEST_" + name)))
                Skip = $"Set OAKHAVEN_TEST_{name} to run this database trial.";
        }
    }

    [ServerFact("SQLSERVER")]
    public Task SqlServer() => ServerProvider("SqlServer");

    [ServerFact("POSTGRES")]
    public Task Postgres() => ServerProvider("Postgres");

    [ServerFact("MYSQL")]
    public Task MySql() => ServerProvider("MySql");

    private static async Task ServerProvider(string provider)
    {
        var template = Environment.GetEnvironmentVariable("OAKHAVEN_TEST_" + provider.ToUpperInvariant());
        Assert.False(string.IsNullOrWhiteSpace(template), $"Missing {provider} test connection");

        const string placeholder = "Database={database}";
        Assert.Contains(placeholder, template);
        var name = "oak_test_" + Guid.NewGuid().ToString("N");
        var connection = template.Replace(placeholder, "Database=" + name);
        var builder = new ServiceCollection().AddOakhaven(cms => cms.Page("page", "Page"));
        switch (provider)
        {
            case "SqlServer": builder.AddOakhavenSqlServer(connection); break;
            case "Postgres": builder.AddOakhavenPostgres(connection); break;
            case "MySql": builder.AddOakhavenMySql(connection); break;
        }

        using var services = builder.BuildServiceProvider(validateScopes: true);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SiteDb>();
        Assert.Equal(name, db.Database.GetDbConnection().Database);
        Assert.False(db.Database.CanConnect());
        try
        {
            db.GetService<IMigrator>().Migrate("Initial");
            var init = scope.ServiceProvider.GetRequiredService<ISiteInitializer>();
            init.Initialize([new("/", "page", Content("Home"))]);
            Assert.Empty(db.Database.GetPendingMigrations());
            Assert.False(db.Database.HasPendingModelChanges());
            var author = scope.ServiceProvider.GetRequiredService<IPageAuthoring>();
            var reader = scope.ServiceProvider.GetRequiredService<IPublishedPages>();
            var id = author.CreateDraft(1, "Café ⚽", "news", "page").PageId!.Value;
            Assert.Null(reader.Get("/news"));
            Assert.Equal(ChangeStatus.Invalid, author.CreateDraft(1, "Other", "news", "page").Status);
            Assert.Equal("Café ⚽", author.GetDraft(id)!.Content.Title);
            Assert.Equal(ChangeStatus.Success, author.Save(id, 1, Content("Live"), true).Status);
            Assert.Equal(ChangeStatus.Success, author.Save(id, 2, Content("Private"), false).Status);
            init.Initialize([]);
            Assert.Equal("Live", reader.Get("/NEWS")!.Content.Title);
            Assert.Equal("Live", reader.Get("/")!.Links.Last().Title);
            Assert.Equal("Private", author.GetDraft(id)!.Content.Title);
            Assert.Equal(ChangeStatus.Invalid, author.CreateDraft(1, "Too long", new string('x', 255), "page").Status);
            var child = author.CreateDraft(id, "Child", "child", "page").PageId!.Value;
            Assert.Equal(ChangeStatus.Success, author.Save(child, 1, Content("Child"), true).Status);
            Assert.Equal("Child", reader.Get("/news/child")!.Content.Title);
            Assert.DoesNotContain(reader.Get("/")!.Links, link => link.Path == "/news/child");
            Assert.Equal(["/", "/news", "/news/child"], author.Tree().Select(x => x.Page.Path));
            Task<PageChange> Publish(string title) => Task.Run(() =>
            {
                using var writer = services.CreateScope();
                return writer.ServiceProvider.GetRequiredService<IPageAuthoring>().Save(id, 3, Content(title), true);
            });
            var results = await Task.WhenAll(Publish("A"), Publish("B"));
            Assert.Single(results, r => r.Status == ChangeStatus.Success);
            Assert.Single(results, r => r.Status == ChangeStatus.Conflict);
            Assert.Equal(results[0].Status == ChangeStatus.Success ? "A" : "B", reader.Get("/news")!.Content.Title);

            Task<PageChange> Create() => Task.Run(() =>
            {
                using var writer = services.CreateScope();
                return writer.ServiceProvider.GetRequiredService<IPageAuthoring>().CreateDraft(1, "Race", "race", "page");
            });
            var creates = await Task.WhenAll(Create(), Create());
            Assert.Single(creates, r => r.Status == ChangeStatus.Success);
            Assert.Single(creates, r => r.Status == ChangeStatus.Invalid);
        }
        finally
        {
            db.Database.EnsureDeleted();
        }
    }

    private static Document Content(string title) => new(new Dictionary<string, string> { ["title"] = title }, []);
}

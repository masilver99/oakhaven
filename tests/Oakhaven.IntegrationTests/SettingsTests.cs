using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.AspNetCore;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Persistence.Sqlite;

namespace Oakhaven.IntegrationTests;

public sealed class SettingsTests
{
    [Fact]
    public async Task OverridesFollowDefaultsAndOnlyCommittedChangesNotify()
    {
        var directory = Directory.CreateTempSubdirectory();
        var changes = new List<string>();
        ServiceProvider Host(string name) => new ServiceCollection()
            .AddLogging()
            .AddOakhaven(cms =>
            {
                cms.Page("page", "Page");
                cms.Settings("identity", "Identity", "edit", [
                    new("name", "Name", "General", Required: true), new("extra", "Extra", "General")
                ], new Dictionary<string, string> { ["name"] = name, ["extra"] = "Fallback" },
                    v => v["name"] + "/" + v["extra"], changed: changes.Add);
            })
            .AddAuthorization(o => o.AddPolicy("edit", p => p.RequireClaim("edit")))
            .AddOakhavenSqlite(Path.Combine(directory.FullName, "settings.db"))
            .BuildServiceProvider();
        try
        {
            using (var host = Host("First"))
            using (var scope = host.CreateScope())
            {
                var sp = scope.ServiceProvider;
                var access = sp.GetRequiredService<SettingsAccess>();
                Assert.Empty(await access.AllowedAsync(new ClaimsPrincipal()));
                Assert.Single(await access.AllowedAsync(new ClaimsPrincipal(new ClaimsIdentity([new Claim("edit", "yes")]))));
                sp.GetRequiredService<ISiteInitializer>().Initialize([]);
                var settings = sp.GetRequiredService<SiteSettings>();
                Assert.Equal("First/Fallback", settings.Get<string>("identity"));
                Assert.Equal(ChangeStatus.Invalid, settings.Save("identity", 0,
                    new Dictionary<string, string> { ["name"] = "" }).Status);
                var data = new Dictionary<string, string> { ["extra"] = "" };
                Assert.Equal(ChangeStatus.Success, settings.Save("identity", 0, data).Status);
                Assert.Equal(ChangeStatus.Conflict, settings.Save("identity", 0, data).Status);
                Assert.Equal(["First/"], changes);
            }
            using var next = Host("Second");
            using var reader = next.CreateScope();
            var services = reader.ServiceProvider;
            services.GetRequiredService<ISiteInitializer>().Initialize([]);
            Assert.Equal("Second/", services.GetRequiredService<ISiteSettings>().Get<string>("identity"));
            Assert.Equal([1], services.GetRequiredService<ISettingsStore>().History("identity"));
        }
        finally
        {
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(directory.FullName, "settings.db")
            }.ToString());
            Microsoft.Data.Sqlite.SqliteConnection.ClearPool(connection);
            directory.Delete(true);
        }
    }
}

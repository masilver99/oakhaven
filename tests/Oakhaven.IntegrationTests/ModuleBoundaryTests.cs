using Oakhaven.AspNetCore;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Delivery;
using Oakhaven.Hosting;
using Oakhaven.Persistence.EntityFrameworkCore;
using Oakhaven.Persistence.Sqlite;
using Oakhaven.Persistence.SqlServer;
using Oakhaven.Persistence.MySql;
using Oakhaven.Persistence.Postgres;

namespace Oakhaven.IntegrationTests;

public sealed class ModuleBoundaryTests
{
    [Theory]
    [InlineData(typeof(Document))]
    [InlineData(typeof(IPageAuthoring))]
    [InlineData(typeof(IPublishedPages))]
    public void ApplicationCodeUsesOnlyCoreAndTheBaseClassLibrary(Type marker)
    {
        foreach (var reference in marker.Assembly.GetReferencedAssemblies())
        {
            Assert.True(reference.Name == "Oakhaven.Core" || reference.Name!.StartsWith("System.", StringComparison.Ordinal),
                $"{marker.Assembly.GetName().Name} depends on {reference.Name}");
        }
    }

    [Fact]
    public void RazorPagesHaveNoDatabaseDependencies()
    {
        var references = typeof(OakhavenRegistration).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(references, r => r.Name!.StartsWith("Oakhaven.Persistence", StringComparison.Ordinal)
            || r.Name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
            || r.Name.StartsWith("Microsoft.Data.Sqlite", StringComparison.Ordinal));
    }

    [Fact]
    public void PersistenceHasNoWebDependencyAndTheSharedModelHasNoProviderDependency()
    {
        var shared = typeof(SiteDb).Assembly.GetReferencedAssemblies();
        Type[] providers = [typeof(SqliteRegistration), typeof(SqlServerRegistration), typeof(MySqlRegistration), typeof(PostgresRegistration)];
        var references = providers.SelectMany(p => p.Assembly.GetReferencedAssemblies());
        string[] drivers = ["Sqlite", "SqlServer", "SqlClient", "Npgsql", "MySql"];
        Assert.DoesNotContain(shared, r => drivers.Any(d => r.Name!.Contains(d, StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(shared.Concat(references), r => r.Name!.Contains("AspNetCore", StringComparison.Ordinal)
            || r.Name is "Oakhaven.Web" or "Oakhaven.Hosting");
    }

    [Fact]
    public void HostingLeavesTheDatabaseProviderAndSiteContentToTheSite()
    {
        string[] allowed = ["Oakhaven.Core", "Oakhaven.AspNetCore", "Oakhaven.Authoring", "Oakhaven.Delivery",
            "Oakhaven.Persistence.EntityFrameworkCore"];
        Assert.All(typeof(HostingRegistration).Assembly.GetReferencedAssemblies()
            .Where(r => r.Name!.StartsWith("Oakhaven.", StringComparison.Ordinal)), r => Assert.Contains(r.Name, allowed));
    }
}

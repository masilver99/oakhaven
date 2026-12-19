using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Persistence.EntityFrameworkCore;

namespace Oakhaven.Persistence.SqlServer;

public static class SqlServerRegistration
{
    public static IServiceCollection AddOakhavenSqlServer(this IServiceCollection services, string connectionString) =>
        services.AddOakhavenEntityFramework(options => Configure(options, connectionString));

    internal static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseSqlServer(connectionString, provider => provider.MigrationsAssembly(typeof(SqlServerRegistration).Assembly));
}

public sealed class SqlServerDesignTimeFactory : IDesignTimeDbContextFactory<SiteDb>
{
    public SiteDb CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SiteDb>();
        SqlServerRegistration.Configure(options, "Server=localhost;Database=oakhaven_design");
        return new SiteDb(options.Options);
    }
}

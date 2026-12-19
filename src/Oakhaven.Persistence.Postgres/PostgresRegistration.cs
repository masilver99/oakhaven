using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Persistence.EntityFrameworkCore;

namespace Oakhaven.Persistence.Postgres;

public static class PostgresRegistration
{
    public static IServiceCollection AddOakhavenPostgres(this IServiceCollection services, string connectionString) =>
        services.AddOakhavenEntityFramework(options => Configure(options, connectionString));

    internal static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, provider => provider.MigrationsAssembly(typeof(PostgresRegistration).Assembly));
}

public sealed class PostgresDesignTimeFactory : IDesignTimeDbContextFactory<SiteDb>
{
    public SiteDb CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SiteDb>();
        PostgresRegistration.Configure(options, "Server=localhost;Database=oakhaven_design");
        return new SiteDb(options.Options);
    }
}

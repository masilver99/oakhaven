using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Persistence.EntityFrameworkCore;

namespace Oakhaven.Persistence.Postgres;

public static class PostgresRegistration
{
    public static IServiceCollection AddOakhavenPostgres(this IServiceCollection services, string connectionString) =>
        services.AddOakhavenEntityFramework("Postgres", (options, module) => Configure(options, connectionString, module));

    internal static void Configure(DbContextOptionsBuilder options, string connectionString, ModuleMigrations? module = null) =>
        options.UseNpgsql(connectionString, provider =>
        {
            provider.MigrationsAssembly(module?.Assembly ?? typeof(PostgresRegistration).Assembly);
            if (module != null) provider.MigrationsHistoryTable(module.HistoryTable);
        });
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

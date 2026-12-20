using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Persistence.EntityFrameworkCore;

namespace Oakhaven.Persistence.SqlServer;

public static class SqlServerRegistration
{
    public static IServiceCollection AddOakhavenSqlServer(this IServiceCollection services, string connectionString) =>
        services.AddOakhavenEntityFramework("SqlServer", (options, module) => Configure(options, connectionString, module));

    internal static void Configure(DbContextOptionsBuilder options, string connectionString, ModuleMigrations? module = null) =>
        options.UseSqlServer(connectionString, provider =>
        {
            provider.MigrationsAssembly(module?.Assembly ?? typeof(SqlServerRegistration).Assembly);
            if (module != null) provider.MigrationsHistoryTable(module.HistoryTable);
        });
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

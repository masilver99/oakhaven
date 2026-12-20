using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Persistence.EntityFrameworkCore;

namespace Oakhaven.Persistence.MySql;

public static class MySqlRegistration
{
    public static IServiceCollection AddOakhavenMySql(this IServiceCollection services, string connectionString) =>
        services.AddOakhavenEntityFramework("MySql", (options, module) => Configure(options, connectionString, module));

    internal static void Configure(DbContextOptionsBuilder options, string connectionString, ModuleMigrations? module = null) =>
        options.UseMySQL(connectionString, provider =>
        {
            provider.MigrationsAssembly(module?.Assembly ?? typeof(MySqlRegistration).Assembly);
            if (module != null) provider.MigrationsHistoryTable(module.HistoryTable);
        });
}

public sealed class MySqlDesignTimeFactory : IDesignTimeDbContextFactory<SiteDb>
{
    public SiteDb CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SiteDb>();
        MySqlRegistration.Configure(options, "Server=localhost;Database=oakhaven_design");
        return new SiteDb(options.Options);
    }
}

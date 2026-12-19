using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Persistence.EntityFrameworkCore;

namespace Oakhaven.Persistence.MySql;

public static class MySqlRegistration
{
    public static IServiceCollection AddOakhavenMySql(this IServiceCollection services, string connectionString) =>
        services.AddOakhavenEntityFramework(options => Configure(options, connectionString));

    internal static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseMySQL(connectionString, provider => provider.MigrationsAssembly(typeof(MySqlRegistration).Assembly));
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

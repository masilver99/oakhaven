using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Persistence.EntityFrameworkCore;

namespace Oakhaven.Persistence.Sqlite;

public static class SqliteRegistration
{
    public static IServiceCollection AddOakhavenSqlite(this IServiceCollection services, string filePath) =>
        services.AddOakhavenEntityFramework("Sqlite", (options, module) => Configure(options, filePath, module));

    internal static void Configure(DbContextOptionsBuilder options, string filePath, ModuleMigrations? module = null)
    {
        var connection = new SqliteConnectionStringBuilder { DataSource = filePath };
        options.UseSqlite(connection.ToString(), sqlite =>
        {
            sqlite.MigrationsAssembly(module?.Assembly ?? typeof(SqliteRegistration).Assembly);
            if (module != null) sqlite.MigrationsHistoryTable(module.HistoryTable);
        });
    }
}

// Scaffolding and comparing migrations must never start the website or seed its database.
public sealed class SqliteDesignTimeFactory : IDesignTimeDbContextFactory<SiteDb>
{
    public SiteDb CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SiteDb>();
        SqliteRegistration.Configure(options, ":memory:");
        return new SiteDb(options.Options);
    }
}

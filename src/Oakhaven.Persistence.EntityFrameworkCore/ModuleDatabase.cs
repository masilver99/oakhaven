using System.Reflection;
using Microsoft.EntityFrameworkCore;

namespace Oakhaven.Persistence.EntityFrameworkCore;

/// <summary>Where a module's migrations live and which history table records them.</summary>
public sealed record ModuleMigrations(Assembly Assembly, string HistoryTable);

/// <summary>
/// The installation's configured database, offered to trusted modules so each can keep its own context, tables and
/// migration history in the same store. Module tables are never exposed through the Database workspace.
/// </summary>
public sealed class ModuleDatabase(string provider, Action<DbContextOptionsBuilder, ModuleMigrations> configure)
{
    /// <summary>Sqlite, SqlServer, Postgres or MySql. A module ships one migration set per provider.</summary>
    public string Provider { get; } = provider;

    public void Configure(DbContextOptionsBuilder options, ModuleMigrations migrations) => configure(options, migrations);
}

/// <summary>A module schema the site initializer migrates after the CMS schema, inside the same startup check.</summary>
public interface IModuleSchema
{
    string Module { get; }
    void Migrate();

    /// <summary>The module's context, so backups include its tables. Null when the module stores nothing.</summary>
    DbContext? Data => null;
}

using System.IO.Compression;
using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

/// <summary>What a backup holds, as written to <c>backup.json</c> at the root of the archive.</summary>
public sealed record BackupManifest(int Format, DateTimeOffset Created, string Provider,
    IReadOnlyDictionary<string, string[]> Migrations, IReadOnlyDictionary<string, int> Tables, int Media);

/// <summary>
/// Writes every CMS and module table to a provider-neutral archive, and loads one into an empty database. Rows are
/// read and written through the EF model, so a backup taken on SQLite restores into Postgres, SQL Server or MySQL.
/// Both sides must run the same migrations: restore with the release that made the backup, then upgrade.
/// </summary>
public sealed class SiteBackup(SiteDb db, ModuleDatabase database, IEnumerable<IModuleSchema> modules,
    PageDefinitions definitions, TimeProvider clock, IMediaFiles? media = null)
{
    public const int Format = 1;
    public const string ManifestEntry = "backup.json";
    private const int Batch = 500;
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private IEnumerable<(string Name, DbContext Context)> Contexts()
    {
        yield return ("site", db);
        foreach (var module in modules)
            if (module.Data is { } data)
                yield return ("modules/" + module.Module, data);
    }

    /// <summary>Migration names without their timestamps, which differ between the provider projects.</summary>
    private static string[] Names(IEnumerable<string> ids) =>
        ids.Select(id => id[(id.IndexOf('_') + 1)..]).ToArray();

    public BackupManifest Write(ZipArchive zip)
    {
        var tables = new Dictionary<string, int>(StringComparer.Ordinal);
        var migrations = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (name, context) in Contexts())
        {
            if (context.Database.GetPendingMigrations().Any())
                throw new InvalidOperationException($"Migrate '{name}' before taking a backup.");
            migrations[name] = Names(context.Database.GetAppliedMigrations());
            foreach (var type in Ordered(context))
            {
                var entry = $"{name}/{type.GetTableName()}.json";
                using var stream = zip.CreateEntry(entry, CompressionLevel.Optimal).Open();
                tables[entry] = (int)Export.MakeGenericMethod(type.ClrType).Invoke(null, [context, type, stream])!;
            }
        }

        var count = 0;
        if (media != null)
            foreach (var id in db.Set<MediaRow>().IgnoreQueryFilters().AsNoTracking().OrderBy(m => m.Id).Select(m => m.Id).ToList())
            {
                using var source = media.Open(id)
                    ?? throw new InvalidOperationException($"Media file {id} is missing from storage.");
                using var target = zip.CreateEntry($"media/{id:N}", CompressionLevel.NoCompression).Open();
                source.CopyTo(target);
                count++;
            }

        var manifest = new BackupManifest(Format, clock.GetUtcNow(), database.Provider, migrations, tables, count);
        using (var stream = zip.CreateEntry(ManifestEntry).Open())
            JsonSerializer.Serialize(stream, manifest, Indented);
        return manifest;
    }

    public static BackupManifest ReadManifest(ZipArchive zip)
    {
        using var stream = (zip.GetEntry(ManifestEntry) ?? throw Invalid("it has no backup.json")).Open();
        var manifest = JsonSerializer.Deserialize<BackupManifest>(stream) ?? throw Invalid("backup.json is empty");
        if (manifest.Format != Format)
            throw Invalid($"format {manifest.Format} is not supported by this release");
        return manifest;
    }

    /// <summary>
    /// Migrates the empty database, loads every table in one transaction per context, checks the definitions still
    /// accept the stored content, then copies the media files. The caller runs the site initializer afterwards.
    /// </summary>
    public async Task<BackupManifest> RestoreAsync(ZipArchive zip, CancellationToken cancellationToken = default)
    {
        var manifest = ReadManifest(zip);
        db.Database.Migrate();
        foreach (var module in modules)
            module.Migrate();

        var contexts = Contexts().ToList();
        foreach (var name in manifest.Migrations.Keys.Except(contexts.Select(c => c.Name)))
            throw Invalid($"it holds data for '{name}', which this site does not run");
        foreach (var (name, context) in contexts)
        {
            if (!manifest.Migrations.TryGetValue(name, out var taken))
                continue; // A module added since the backup starts empty.
            // Providers can carry extra provider-only migrations, so compare the schema head, which every
            // provider names alike. Migrations are linear, so an unknown head is newer and a known one is older.
            var known = Names(context.Database.GetMigrations());
            if (taken.Length == 0 || !known.Contains(taken[^1]))
                throw Invalid($"'{name}' comes from a newer release. Upgrade Oakhaven before restoring it");
            if (taken[^1] != known[^1])
                throw Invalid($"'{name}' comes from an older release. Restore it with that release, then upgrade");
            foreach (var type in context.Model.GetEntityTypes())
                if ((bool)HasAny.MakeGenericMethod(type.ClrType).Invoke(null, [context])!)
                    throw new InvalidOperationException("Restore needs an empty database. Point Oakhaven at a new one.");
        }
        var expected = contexts.Where(c => manifest.Migrations.ContainsKey(c.Name))
            .SelectMany(c => c.Context.Model.GetEntityTypes().Select(t => $"{c.Name}/{t.GetTableName()}.json")).ToHashSet();
        if (!expected.SetEquals(manifest.Tables.Keys))
            throw Invalid("its table list does not match this release");
        var files = zip.Entries.Where(e => e.FullName.StartsWith("media/", StringComparison.Ordinal)).ToList();
        if (files.Count != manifest.Media || files.Count > 0 && media == null)
            throw Invalid("its media files do not match backup.json");

        foreach (var (name, context) in contexts)
        {
            if (!manifest.Migrations.ContainsKey(name))
                continue;
            context.Database.OpenConnection();
            try
            {
                using var transaction = context.Database.BeginTransaction();
                foreach (var type in Ordered(context))
                {
                    var entry = $"{name}/{type.GetTableName()}.json";
                    await using var stream = (zip.GetEntry(entry) ?? throw Invalid($"{entry} is missing")).Open();
                    var rows = Load(context, type, stream);
                    if (rows != manifest.Tables[entry])
                        throw Invalid($"{entry} holds {rows} rows, not {manifest.Tables[entry]}");
                }
                if (ReferenceEquals(context, db))
                    foreach (var stored in db.Set<DefinitionManifest>().AsNoTracking().ToList())
                        definitions.CheckCompatibility(stored.Json);
                transaction.Commit();
            }
            finally
            {
                context.ChangeTracker.Clear();
                context.Database.CloseConnection();
            }
        }

        var ids = db.Set<MediaRow>().IgnoreQueryFilters().AsNoTracking().Select(m => m.Id).ToHashSet();
        foreach (var file in files)
        {
            if (!Guid.TryParseExact(file.Name, "N", out var id) || !ids.Contains(id))
                throw Invalid($"{file.FullName} belongs to no media asset");
            await using var content = file.Open();
            await media!.SaveAsync(id, content, cancellationToken);
        }
        return manifest;
    }

    private static InvalidDataException Invalid(string reason) => new($"This backup cannot be restored: {reason}.");

    /// <summary>Entity types with principals before dependents, so inserts never break a foreign key.</summary>
    private static List<IEntityType> Ordered(DbContext context)
    {
        var pending = context.Model.GetEntityTypes().OrderBy(t => t.GetTableName(), StringComparer.Ordinal).ToList();
        var done = new List<IEntityType>();
        while (pending.Count > 0)
        {
            var ready = pending.FirstOrDefault(t => t.GetForeignKeys()
                .All(fk => fk.PrincipalEntityType == t || done.Contains(fk.PrincipalEntityType)))
                ?? throw new InvalidOperationException("Foreign keys form a cycle between tables.");
            done.Add(ready);
            pending.Remove(ready);
        }
        return done;
    }

    private static readonly System.Reflection.MethodInfo Export = typeof(SiteBackup).GetMethod(nameof(ExportRows),
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    private static readonly System.Reflection.MethodInfo HasAny = typeof(SiteBackup).GetMethod(nameof(HasRows),
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

    private static bool HasRows<T>(DbContext context) where T : class => context.Set<T>().IgnoreQueryFilters().Any();

    private static IReadOnlyList<IProperty> Columns(IEntityType type)
    {
        var columns = type.GetProperties().ToList();
        if (columns.FirstOrDefault(p => p.PropertyInfo == null) is { } shadow)
            throw new NotSupportedException($"{type.DisplayName()}.{shadow.Name} has no CLR property to back up.");
        return columns;
    }

    private static int ExportRows<T>(DbContext context, IEntityType type, Stream stream) where T : class
    {
        IQueryable<T> query = context.Set<T>().IgnoreQueryFilters().AsNoTracking();
        // Pending storage cleanup belongs to the source site's files, which the archive never holds.
        if (typeof(T) == typeof(MediaCleanup)) query = query.Where(_ => false);
        var first = true;
        foreach (var key in type.FindPrimaryKey()!.Properties)
        {
            var row = Expression.Parameter(typeof(T));
            var member = Expression.Property(row, key.PropertyInfo!);
            var order = typeof(Queryable).GetMethods().Single(m =>
                    m.Name == (first ? nameof(Queryable.OrderBy) : nameof(Queryable.ThenBy)) && m.GetParameters().Length == 2)
                .MakeGenericMethod(typeof(T), member.Type);
            query = (IQueryable<T>)order.Invoke(null, [query, Expression.Lambda(member, row)])!;
            first = false;
        }

        var columns = Columns(type);
        IEnumerable<T> rows = query.AsEnumerable();
        // A tree (Nodes) is written parents first: after a move a child can carry a lower id than its new parent.
        if (type.GetForeignKeys().SingleOrDefault(fk => fk.PrincipalEntityType == type) is { } tree)
            rows = Topological(rows.ToList(), type, tree);

        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartArray();
        var count = 0;
        foreach (var entity in rows)
        {
            writer.WriteStartObject();
            foreach (var column in columns)
            {
                writer.WritePropertyName(column.Name);
                var value = column.PropertyInfo!.GetValue(entity);
                if (value is DateTime time)
                    value = DateTime.SpecifyKind(time, DateTimeKind.Utc);
                JsonSerializer.Serialize(writer, value, column.ClrType);
            }
            writer.WriteEndObject();
            count++;
        }
        writer.WriteEndArray();
        return count;
    }

    private static List<T> Topological<T>(List<T> rows, IEntityType type, IForeignKey tree)
    {
        var key = type.FindPrimaryKey()!.Properties.Single().PropertyInfo!;
        var parent = tree.Properties.Single().PropertyInfo!;
        var written = new HashSet<object>();
        var ordered = new List<T>(rows.Count);
        while (ordered.Count < rows.Count)
        {
            var before = ordered.Count;
            foreach (var row in rows)
                if (!written.Contains(key.GetValue(row)!) &&
                    (parent.GetValue(row) is not { } owner || written.Contains(owner)))
                {
                    ordered.Add(row);
                    written.Add(key.GetValue(row)!);
                }
            if (ordered.Count == before)
                throw new InvalidOperationException($"{type.GetTableName()} has rows whose parent is missing.");
        }
        return ordered;
    }

    private int Load(DbContext context, IEntityType type, Stream stream)
    {
        var columns = Columns(type);
        var names = columns.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var identity = type.FindPrimaryKey()!.Properties is [{ ValueGenerated: ValueGenerated.OnAdd } id] &&
            id.ClrType is var clr && (clr == typeof(int) || clr == typeof(long)) ? id : null;
        var table = Quote(type.GetTableName()!, type.GetSchema());
        if (identity != null && database.Provider == "SqlServer")
        {
            var on = $"SET IDENTITY_INSERT {table} ON";
            context.Database.ExecuteSqlRaw(on);
        }

        using var document = JsonDocument.Parse(stream);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw Invalid($"{type.GetTableName()} is not a list of rows");
        var count = 0;
        foreach (var element in document.RootElement.EnumerateArray())
        {
            var entity = Activator.CreateInstance(type.ClrType, nonPublic: true)!;
            var seen = 0;
            foreach (var field in element.EnumerateObject())
            {
                if (!names.Contains(field.Name))
                    throw Invalid($"{type.GetTableName()} has an unknown column '{field.Name}'");
                var column = columns.First(c => c.Name == field.Name);
                var value = field.Value.Deserialize(column.ClrType);
                if (value is DateTime time)
                    value = DateTime.SpecifyKind(time, DateTimeKind.Utc);
                column.PropertyInfo!.SetValue(entity, value);
                seen++;
            }
            if (seen != columns.Count)
                throw Invalid($"a row in {type.GetTableName()} is missing columns");
            context.Add(entity);
            if (++count % Batch == 0)
            {
                context.SaveChanges();
                context.ChangeTracker.Clear();
            }
        }
        context.SaveChanges();
        context.ChangeTracker.Clear();

        if (identity != null && database.Provider == "SqlServer")
        {
            var off = $"SET IDENTITY_INSERT {table} OFF";
            context.Database.ExecuteSqlRaw(off);
        }
        if (identity != null && database.Provider == "Postgres" && count > 0)
        {
            var column = Quote(identity.GetColumnName(), null);
            var name = (type.GetSchema() is { } schema ? schema + "." : "") + Quote(type.GetTableName()!, null);
            // Explicit ids leave the identity sequence behind; move it past the restored rows.
            var sql = $"SELECT setval(pg_get_serial_sequence('{name.Replace("'", "''")}', " +
                $"'{identity.GetColumnName().Replace("'", "''")}'), (SELECT MAX({column}) FROM {table}))";
            context.Database.ExecuteSqlRaw(sql);
        }
        return count;
    }

    private string Quote(string name, string? schema)
    {
        string One(string part) => database.Provider switch
        {
            "SqlServer" => "[" + part.Replace("]", "]]") + "]",
            "MySql" => "`" + part.Replace("`", "``") + "`",
            _ => "\"" + part.Replace("\"", "\"\"") + "\""
        };
        return schema is null ? One(name) : One(schema) + "." + One(name);
    }
}

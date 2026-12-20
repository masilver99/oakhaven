using System.IO.Compression;
using Oakhaven.Core;
using Oakhaven.Persistence.EntityFrameworkCore;

namespace Oakhaven.Web;

/// <summary>
/// The <c>--backup</c> and <c>--restore</c> commands. An archive holds the database, media files and the Data
/// Protection keys that sign sessions and protect staff authenticator secrets, so it must be stored like a secret.
/// </summary>
internal static class SiteArchive
{
    private const string Keys = "keys/";

    internal static bool IsCommand(string argument) => argument is "--backup" or "--restore";

    internal static bool Valid(string[] args) =>
        args.Length == 2 && IsCommand(args[0]) && !string.IsNullOrWhiteSpace(args[1]) && !args[1].StartsWith("--");

    internal static int Backup(IServiceProvider services, string path, string keys)
    {
        FileStream file;
        try
        {
            file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Cannot create the backup file. Choose a new name in a writable folder.");
            return 2;
        }
        try
        {
            BackupManifest manifest;
            var count = 0;
            using (file)
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                manifest = services.GetRequiredService<SiteBackup>().Write(zip);
                foreach (var key in Directory.EnumerateFiles(keys, "*.xml").Order(StringComparer.Ordinal))
                {
                    zip.CreateEntryFromFile(key, Keys + Path.GetFileName(key));
                    count++;
                }
            }
            Console.WriteLine($"Backup written: {manifest.Tables.Values.Sum()} rows in {manifest.Tables.Count} tables, " +
                $"{manifest.Media} media files and {count} protection keys. Store it as a secret.");
            return 0;
        }
        catch
        {
            File.Delete(path); // Never leave a partial archive that looks like a backup.
            throw;
        }
    }

    internal static async Task<int> RestoreAsync(IServiceProvider services, string path, string keys,
        IReadOnlyList<SeedPage> seeds)
    {
        ZipArchive zip;
        try
        {
            zip = ZipFile.OpenRead(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Console.Error.WriteLine("Cannot read the backup archive. Check its path.");
            return 2;
        }
        using (zip)
        {
            BackupManifest manifest;
            try
            {
                manifest = await services.GetRequiredService<SiteBackup>().RestoreAsync(zip);
            }
            catch (Exception error) when (error is InvalidDataException or InvalidOperationException
                                              or System.Text.Json.JsonException)
            {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
            // The initializer applies the startup checks a normal launch would: reserved routes, settings and links.
            services.GetRequiredService<ISiteInitializer>().Initialize(seeds);

            var added = 0;
            foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith(Keys, StringComparison.Ordinal)))
            {
                if (entry.FullName.Length == Keys.Length || entry.Name != entry.FullName[Keys.Length..] ||
                    !entry.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                    continue;
                var target = Path.Combine(keys, entry.Name);
                if (File.Exists(target))
                    continue; // Keep the installation's own key ring; Data Protection reads every key in the folder.
                entry.ExtractToFile(target);
                added++;
            }
            Console.WriteLine($"Restored {manifest.Tables.Values.Sum()} rows from a {manifest.Provider} backup taken " +
                $"{manifest.Created:u}, with {manifest.Media} media files and {added} protection keys.");
            return 0;
        }
    }
}

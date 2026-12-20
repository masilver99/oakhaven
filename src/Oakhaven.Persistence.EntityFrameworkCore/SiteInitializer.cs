using Microsoft.EntityFrameworkCore;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class SiteInitializer(SiteDb db, PageDefinitions definitions, Oakhaven.Authoring.ISettingsStore settings,
    IEnumerable<IModuleSchema> modules) : ISiteInitializer
{
    public void Initialize(IReadOnlyList<SeedPage> pages)
    {
        db.Database.Migrate();
        foreach (var module in modules)
            module.Migrate();
        using var transaction = db.Database.BeginTransaction();
        var manifests = db.Set<DefinitionManifest>();
        var previous = manifests.SingleOrDefault();
        if (previous != null)
            definitions.CheckCompatibility(previous.Json);

        if (!db.Nodes.IgnoreQueryFilters().Any())
            Seed(pages);

        foreach (var type in db.Nodes.IgnoreQueryFilters().Select(n => n.Type).Distinct())
            definitions.Get(type);
        // Host endpoints and app mounts take precedence over the catch-all, so a page beneath them is unreachable.
        foreach (var path in db.Nodes.Where(n => n.Path != null).Select(n => n.Path!).ToList())
            if (definitions.IsReserved(path))
                throw new InvalidOperationException($"Page '{path}' conflicts with a reserved route. Move it before enabling the module.");

        var json = definitions.Manifest;
        if (previous?.Json != json)
        {
            ValidateStoredContent();
            if (previous is null)
                manifests.Add(new DefinitionManifest { Id = 1, Json = json });
            else
                previous.Json = json;
            db.SaveChanges();
        }
        foreach (var group in definitions.Settings)
        {
            var values = settings.Read(group.Key)?.Overrides ?? group.Defaults;
            if (group.Error(values, (id, type) => db.Nodes.Any(n => n.Id == id && n.Published != null &&
                (type == null ? n.Path != null : n.Type == type))) != null)
                throw new InvalidOperationException($"Invalid effective settings for '{group.Key}'.");
        }
        transaction.Commit();
    }

    private void ValidateStoredContent()
    {
        // Trashed revisions must stay valid too, so a restore never brings back content the definitions reject.
        var nodes = db.Nodes.IgnoreQueryFilters().AsNoTracking().ToDictionary(n => n.Id);
        foreach (var node in nodes.Values)
        {
            if ((node.Path == null) != (definitions.Get(node.Type).View == null))
                throw new InvalidOperationException($"Route mismatch for node {node.Id}.");
            if (node.ParentId is int parent && !definitions.Get(nodes[parent].Type).Allows(node.Type))
                throw new InvalidOperationException($"Child rule conflicts with node {node.Id}.");
        }

        foreach (var revision in db.Revisions.AsNoTracking())
        {
            var node = nodes[revision.NodeId];
            var schema = definitions.Get(node.Type);
            var document = revision.Read();
            if (!definitions.IsValidAccess(document.Access) || schema.View == null && document.Access != null)
                throw new InvalidOperationException($"Access rule on revision {node.Id}/{revision.Number} names an unregistered member group.");
            if (!definitions.Layout.Accepts(document, schema.View != null))
                throw new InvalidOperationException($"Layout conflicts with revision {node.Id}/{revision.Number}. Migrate the stored sections first.");
            if (Field.FirstError(schema.Fields, document.Fields, node.Published == revision.Number) != null ||
                definitions.Layout.FieldError(document, node.Published == revision.Number) != null ||
                document.Fields.Keys.Except(schema.Fields.Select(f => f.Key)).Any())
                throw new InvalidOperationException($"Definition '{node.Type}' conflicts with revision {node.Id}/{revision.Number}.");
        }
    }

    private void Seed(IReadOnlyList<SeedPage> pages)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var page in pages)
        {
            definitions.Get(page.Type);
            int? parent = page.ParentPath is null ? null : ids[page.ParentPath];
            ids.Add(page.Path, AuthoringStore.Insert(db, parent, page.Path, page.Type, page.Content, publish: true));
        }
    }
}

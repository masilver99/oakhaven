using Microsoft.EntityFrameworkCore;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class SiteInitializer(SiteDb db, PageDefinitions definitions) : ISiteInitializer
{
    public void Initialize(IReadOnlyList<SeedPage> pages)
    {
        db.Database.Migrate();
        using var transaction = db.Database.BeginTransaction();
        var manifests = db.Set<DefinitionManifest>();
        var previous = manifests.SingleOrDefault();
        if (previous != null)
            definitions.CheckCompatibility(previous.Json);

        if (!db.Nodes.Any())
            Seed(pages);

        foreach (var type in db.Nodes.Select(n => n.Type).Distinct())
            definitions.Get(type);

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
        transaction.Commit();
    }

    private void ValidateStoredContent()
    {
        var nodes = db.Nodes.AsNoTracking().ToDictionary(n => n.Id);
        foreach (var node in nodes.Values)
            if (node.ParentId is int parent && !definitions.Get(nodes[parent].Type).Allows(node.Type))
                throw new InvalidOperationException($"Child rule conflicts with node {node.Id}.");

        foreach (var revision in db.Revisions.AsNoTracking())
        {
            var node = nodes[revision.NodeId];
            var schema = definitions.Get(node.Type);
            var document = revision.Read();
            if (document.Fields.Keys.Except(schema.Fields.Select(f => f.Key)).Any() ||
                (node.Published == revision.Number && schema.Fields.Any(f =>
                    f.Required && string.IsNullOrWhiteSpace(document.Value(f.Key)))))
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

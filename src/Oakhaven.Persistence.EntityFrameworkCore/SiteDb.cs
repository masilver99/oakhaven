using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class Node
{
    public int Id { get; set; }
    public int? ParentId { get; set; }
    public required string Path { get; set; }
    public required string Type { get; set; }
    public int Draft { get; set; }
    public int? Published { get; set; }
}

internal sealed class Revision
{
    public int NodeId { get; set; }
    public int Number { get; set; }
    public required string Payload { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public Document Read() => JsonSerializer.Deserialize<Document>(Payload)
        ?? throw new InvalidDataException($"Empty revision {NodeId}/{Number}.");

    public static Revision Create(int id, int number, Document document) =>
        new() { NodeId = id, Number = number, Payload = JsonSerializer.Serialize(document) };
}

internal sealed class DefinitionManifest
{
    public int Id { get; set; }
    public required string Json { get; set; }
}

public sealed class SiteDb(DbContextOptions<SiteDb> options) : DbContext(options)
{
    internal DbSet<Node> Nodes => Set<Node>();
    internal DbSet<Revision> Revisions => Set<Revision>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var manifests = model.Entity<DefinitionManifest>();
        manifests.ToTable("DefinitionManifests");
        manifests.Property(x => x.Id).ValueGeneratedNever();

        var nodes = model.Entity<Node>();
        nodes.ToTable("Nodes");
        nodes.HasAlternateKey(n => n.Path);
        nodes.Property(n => n.Draft).IsConcurrencyToken();
        nodes.HasOne<Node>().WithMany().HasForeignKey(n => n.ParentId);
        nodes.HasIndex(n => n.ParentId);

        var revisions = model.Entity<Revision>();
        revisions.ToTable("Revisions");
        revisions.HasKey(r => new { r.NodeId, r.Number });
        revisions.HasOne<Node>().WithMany().HasForeignKey(r => r.NodeId);
    }
}

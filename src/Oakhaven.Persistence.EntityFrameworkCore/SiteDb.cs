using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class StaffEvent
{
    public long Id { get; set; }
    public long Time { get; set; }
    public Guid? Actor { get; set; }
    public required string Action { get; set; }
    public required string Target { get; set; }
}

internal sealed class InvitationRow
{
    public Guid Id { get; set; }
    public required string Email { get; set; }
    public string? ScopeJson { get; set; }
    public StaffRole Role { get; set; }
    public Guid Issuer { get; set; }
    public Guid IssuerStamp { get; set; }
    public long IssuedAt { get; set; }
    public long ExpiresAt { get; set; }
    public long? AcceptedAt { get; set; }
    public long? RevokedAt { get; set; }
}

internal sealed class Node
{
    public int Id { get; set; }
    public int? ParentId { get; set; }
    public required string? Path { get; set; }
    public required string Type { get; set; }
    public int Draft { get; set; }
    public int? Published { get; set; }
    /// <summary>Unix seconds when the node entered Trash. Trashed nodes keep their path reserved.</summary>
    public long? TrashedAt { get; set; }
    /// <summary>The node the editor moved to Trash. Its descendants share the value and restore with it.</summary>
    public int? TrashRoot { get; set; }
}

/// <summary>An address a routed branch used to have. Lookups match the longest prefix, so descendants follow.</summary>
internal sealed class PageRedirect
{
    public required string Path { get; set; }
    public int NodeId { get; set; }
    public long CreatedAt { get; set; }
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

internal sealed class SettingRevision
{
    public required string GroupKey { get; set; }
    public int Version { get; set; }
    public required string Overrides { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

internal sealed class DefinitionManifest
{
    public int Id { get; set; }
    public required string Json { get; set; }
}

internal sealed class RecordHead
{
    public Guid Id { get; set; }
    public required string Collection { get; set; }
    public int Draft { get; set; }
    public int? Published { get; set; }
}

internal sealed class RecordVersion
{
    public Guid RecordId { get; set; }
    public int Number { get; set; }
    public required string Name { get; set; }
    public required string Slug { get; set; }
    public required string Payload { get; set; }
}

internal sealed class RecordRoute
{
    public required string Collection { get; set; }
    public required string Slug { get; set; }
    public Guid RecordId { get; set; }
}

public sealed class SiteDb(DbContextOptions<SiteDb> options) : DbContext(options)
{
    internal DbSet<Node> Nodes => Set<Node>();
    internal DbSet<Revision> Revisions => Set<Revision>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var invites = model.Entity<InvitationRow>();
        invites.ToTable("StaffInvitations");
        model.Entity<StaffEvent>().ToTable("StaffHistory");
        invites.HasKey(i => i.Email);
        invites.Property(i => i.Email).HasMaxLength(254);
        invites.HasIndex(i => i.Id).IsUnique();
        invites.Property(i => i.Role).HasConversion<string>().HasMaxLength(32);

        AccountRow<StaffAccount>.Configure(model, "StaffAccounts");
        AccountRow<MemberAccount>.Configure(model, "MemberAccounts");
        GroupGrantRow.Configure(model);
        MediaRow.Configure(model);

        var records = model.Entity<RecordHead>();
        records.ToTable("CollectionRecords");
        records.Property(r => r.Collection).HasMaxLength(100);
        records.HasIndex(r => r.Collection);
        records.Property(r => r.Draft).IsConcurrencyToken();

        var versions = model.Entity<RecordVersion>();
        versions.ToTable("RecordVersions");
        versions.HasKey(r => new { r.RecordId, r.Number });
        versions.HasOne<RecordHead>().WithMany().HasForeignKey(r => r.RecordId);

        var routes = model.Entity<RecordRoute>();
        routes.ToTable("RecordRoutes");
        routes.HasKey(r => new { r.Collection, r.Slug });
        routes.Property(r => r.Collection).HasMaxLength(100);
        routes.Property(r => r.Slug).HasMaxLength(120);
        routes.HasOne<RecordHead>().WithMany().HasForeignKey(r => r.RecordId);

        var settings = model.Entity<SettingRevision>();
        settings.ToTable("SettingRevisions");
        settings.HasKey(x => new { x.GroupKey, x.Version });
        settings.Property(x => x.GroupKey).HasMaxLength(128);

        var manifests = model.Entity<DefinitionManifest>();
        manifests.ToTable("DefinitionManifests");
        manifests.Property(x => x.Id).ValueGeneratedNever();

        var nodes = model.Entity<Node>();
        nodes.ToTable("Nodes");
        nodes.HasIndex(n => n.Path).IsUnique();
        nodes.Property(n => n.Draft).IsConcurrencyToken();
        nodes.HasOne<Node>().WithMany().HasForeignKey(n => n.ParentId);
        nodes.HasIndex(n => n.ParentId);
        nodes.HasIndex(n => n.TrashRoot);
        // Every read path, public or editorial, skips Trash unless it opts out with IgnoreQueryFilters.
        nodes.HasQueryFilter(n => n.TrashedAt == null);

        var redirects = model.Entity<PageRedirect>();
        redirects.ToTable("PageRedirects");
        redirects.HasKey(r => r.Path);
        redirects.Property(r => r.Path).HasMaxLength(255);
        redirects.HasIndex(r => r.NodeId);

        var revisions = model.Entity<Revision>();
        revisions.ToTable("Revisions");
        revisions.HasKey(r => new { r.NodeId, r.Number });
        revisions.HasOne<Node>().WithMany().HasForeignKey(r => r.NodeId);
    }
}

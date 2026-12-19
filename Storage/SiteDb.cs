using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Text.Json;

namespace Oakhaven;

public class Node
{
    public int Id { get; set; }
    public int? ParentId { get; set; }
    public required string Path { get; set; }
    public required string Type { get; set; }
    public int Draft { get; set; }
    public int? Published { get; set; }
}

public class Revision
{
    public int NodeId { get; set; }
    public int Number { get; set; }
    public required string Payload { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public Document Read() => JsonSerializer.Deserialize<Document>(Payload)!;
}

public class SiteDb(DbContextOptions<SiteDb> options) : DbContext(options)
{
    public DbSet<Node> Nodes => Set<Node>();
    public DbSet<Revision> Revisions => Set<Revision>();
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Node>().HasIndex(n => n.Path).IsUnique();
        model.Entity<Node>().Property(n => n.Draft).IsConcurrencyToken();
        model.Entity<Node>().HasOne<Node>().WithMany().HasForeignKey(n => n.ParentId);
        model.Entity<Revision>().HasKey(r => new { r.NodeId, r.Number });
        model.Entity<Revision>().HasOne<Node>().WithMany().HasForeignKey(r => r.NodeId);
    }
}

[DbContext(typeof(SiteDb)), Migration("20261219000000_Initial")]
public class Initial : Migration
{
    protected override void Up(MigrationBuilder b) => b.Sql("""
        CREATE TABLE Nodes (
          Id INTEGER PRIMARY KEY AUTOINCREMENT, ParentId INTEGER REFERENCES Nodes(Id),
          Path TEXT NOT NULL UNIQUE, Type TEXT NOT NULL, Draft INTEGER NOT NULL, Published INTEGER
        );
        CREATE TABLE Revisions (
          NodeId INTEGER NOT NULL REFERENCES Nodes(Id) ON DELETE CASCADE,
          Number INTEGER NOT NULL, Payload TEXT NOT NULL, CreatedUtc TEXT NOT NULL,
          PRIMARY KEY(NodeId, Number)
        );
        """);
    protected override void Down(MigrationBuilder b) => b.Sql("DROP TABLE Revisions; DROP TABLE Nodes;");
}

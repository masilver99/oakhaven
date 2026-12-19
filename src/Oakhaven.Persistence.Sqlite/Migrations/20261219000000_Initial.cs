using Microsoft.EntityFrameworkCore.Migrations;

namespace Oakhaven.Persistence.Sqlite.Migrations;

public partial class Initial : Migration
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

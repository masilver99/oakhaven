using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oakhaven.Persistence.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class Trash : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TrashRoot",
                table: "Nodes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "TrashedAt",
                table: "Nodes",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Nodes_TrashRoot",
                table: "Nodes",
                column: "TrashRoot");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Nodes_TrashRoot",
                table: "Nodes");

            migrationBuilder.DropColumn(
                name: "TrashRoot",
                table: "Nodes");

            migrationBuilder.DropColumn(
                name: "TrashedAt",
                table: "Nodes");
        }
    }
}

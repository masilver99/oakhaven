using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Oakhaven.Persistence.MySql.Migrations
{
    /// <inheritdoc />
    public partial class StaffSecurity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Factor",
                table: "StaffAccounts",
                type: "longtext",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FactorVersion",
                table: "StaffAccounts",
                type: "char(36)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StaffHistory",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    Time = table.Column<long>(type: "bigint", nullable: false),
                    Actor = table.Column<Guid>(type: "char(36)", nullable: true),
                    Action = table.Column<string>(type: "longtext", nullable: false),
                    Target = table.Column<string>(type: "longtext", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffHistory", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StaffHistory");

            migrationBuilder.DropColumn(
                name: "Factor",
                table: "StaffAccounts");

            migrationBuilder.DropColumn(
                name: "FactorVersion",
                table: "StaffAccounts");
        }
    }
}

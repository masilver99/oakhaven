using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oakhaven.Persistence.MySql.Migrations
{
    /// <inheritdoc />
    public partial class StaffInvitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Role",
                table: "StaffAccounts",
                type: "varchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Editor");

            // Preserve the access of staff provisioned before roles existed.
            migrationBuilder.Sql("""UPDATE `StaffAccounts` SET `Role` = 'Administrator'""");

            migrationBuilder.CreateTable(
                name: "StaffInvitations",
                columns: table => new
                {
                    Email = table.Column<string>(type: "varchar(254)", maxLength: 254, nullable: false),
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Role = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    Issuer = table.Column<Guid>(type: "char(36)", nullable: false),
                    IssuerStamp = table.Column<Guid>(type: "char(36)", nullable: false),
                    IssuedAt = table.Column<long>(type: "bigint", nullable: false),
                    ExpiresAt = table.Column<long>(type: "bigint", nullable: false),
                    AcceptedAt = table.Column<long>(type: "bigint", nullable: true),
                    RevokedAt = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffInvitations", x => x.Email);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_StaffInvitations_Id",
                table: "StaffInvitations",
                column: "Id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StaffInvitations");

            migrationBuilder.DropColumn(
                name: "Role",
                table: "StaffAccounts");
        }
    }
}

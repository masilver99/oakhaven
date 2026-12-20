using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oakhaven.Persistence.Sqlite.Migrations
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
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "Editor");

            // Preserve the access of staff provisioned before roles existed.
            migrationBuilder.Sql("""UPDATE [StaffAccounts] SET [Role] = 'Administrator'""");

            migrationBuilder.CreateTable(
                name: "StaffInvitations",
                columns: table => new
                {
                    Email = table.Column<string>(type: "TEXT", maxLength: 254, nullable: false),
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Role = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Issuer = table.Column<Guid>(type: "TEXT", nullable: false),
                    IssuerStamp = table.Column<Guid>(type: "TEXT", nullable: false),
                    IssuedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    ExpiresAt = table.Column<long>(type: "INTEGER", nullable: false),
                    AcceptedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    RevokedAt = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffInvitations", x => x.Email);
                });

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

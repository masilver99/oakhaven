using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oakhaven.Persistence.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class StaffScopes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ScopeJson",
                table: "StaffInvitations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScopeJson",
                table: "StaffAccounts",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ScopeJson",
                table: "StaffInvitations");

            migrationBuilder.DropColumn(
                name: "ScopeJson",
                table: "StaffAccounts");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oakhaven.Persistence.MySql.Migrations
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
                type: "longtext",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScopeJson",
                table: "StaffAccounts",
                type: "longtext",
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

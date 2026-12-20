using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oakhaven.Persistence.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class MemberVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "VerificationRequestedAt",
                table: "MemberAccounts",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VerificationRequestedAt",
                table: "MemberAccounts");
        }
    }
}

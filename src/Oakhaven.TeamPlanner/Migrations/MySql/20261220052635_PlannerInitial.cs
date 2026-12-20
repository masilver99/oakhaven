using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oakhaven.TeamPlanner.Migrations.MySql
{
    /// <inheritdoc />
    public partial class PlannerInitial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "PlannerTeams",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Name = table.Column<string>(type: "varchar(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlannerTeams", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "PlannerCoaches",
                columns: table => new
                {
                    TeamId = table.Column<Guid>(type: "char(36)", nullable: false),
                    MemberId = table.Column<Guid>(type: "char(36)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlannerCoaches", x => new { x.TeamId, x.MemberId });
                    table.ForeignKey(
                        name: "FK_PlannerCoaches_PlannerTeams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "PlannerTeams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "PlannerPractices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    TeamId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Date = table.Column<string>(type: "varchar(10)", maxLength: 10, nullable: false),
                    Time = table.Column<string>(type: "varchar(5)", maxLength: 5, nullable: true),
                    Focus = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false),
                    CreatedBy = table.Column<Guid>(type: "char(36)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlannerPractices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlannerPractices_PlannerTeams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "PlannerTeams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "PlannerSquads",
                columns: table => new
                {
                    TeamId = table.Column<Guid>(type: "char(36)", nullable: false),
                    PlayerId = table.Column<Guid>(type: "char(36)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlannerSquads", x => new { x.TeamId, x.PlayerId });
                    table.ForeignKey(
                        name: "FK_PlannerSquads_PlannerTeams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "PlannerTeams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "PlannerAttendance",
                columns: table => new
                {
                    PracticeId = table.Column<Guid>(type: "char(36)", nullable: false),
                    PlayerId = table.Column<Guid>(type: "char(36)", nullable: false),
                    State = table.Column<string>(type: "varchar(8)", maxLength: 8, nullable: false),
                    ChangedBy = table.Column<Guid>(type: "char(36)", nullable: false),
                    ChangedAt = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlannerAttendance", x => new { x.PracticeId, x.PlayerId });
                    table.ForeignKey(
                        name: "FK_PlannerAttendance_PlannerPractices_PracticeId",
                        column: x => x.PracticeId,
                        principalTable: "PlannerPractices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_PlannerCoaches_MemberId",
                table: "PlannerCoaches",
                column: "MemberId");

            migrationBuilder.CreateIndex(
                name: "IX_PlannerPractices_TeamId_Date",
                table: "PlannerPractices",
                columns: new[] { "TeamId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_PlannerTeams_Name",
                table: "PlannerTeams",
                column: "Name",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlannerAttendance");

            migrationBuilder.DropTable(
                name: "PlannerCoaches");

            migrationBuilder.DropTable(
                name: "PlannerSquads");

            migrationBuilder.DropTable(
                name: "PlannerPractices");

            migrationBuilder.DropTable(
                name: "PlannerTeams");
        }
    }
}

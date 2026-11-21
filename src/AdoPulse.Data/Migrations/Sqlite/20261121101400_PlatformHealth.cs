using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class PlatformHealth : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PendingProjects",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    ProjectId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    State = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    LastUpdateTime = table.Column<long>(type: "INTEGER", nullable: true),
                    SeenAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PendingProjects", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlatformChecks",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    CheckedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    Outcome = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    DurationMilliseconds = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformChecks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlatformMinutes",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Minute = table.Column<long>(type: "INTEGER", nullable: false),
                    Area = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Successes = table.Column<int>(type: "INTEGER", nullable: false),
                    ClientErrors = table.Column<int>(type: "INTEGER", nullable: false),
                    Throttled = table.Column<int>(type: "INTEGER", nullable: false),
                    ServerErrors = table.Column<int>(type: "INTEGER", nullable: false),
                    Timeouts = table.Column<int>(type: "INTEGER", nullable: false),
                    NetworkErrors = table.Column<int>(type: "INTEGER", nullable: false),
                    CircuitOpen = table.Column<int>(type: "INTEGER", nullable: false),
                    TotalMilliseconds = table.Column<long>(type: "INTEGER", nullable: false),
                    MaxMilliseconds = table.Column<long>(type: "INTEGER", nullable: false),
                    Latency = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformMinutes", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PendingProjects_ProfileId_Collection_ProjectId",
                table: "PendingProjects",
                columns: new[] { "ProfileId", "Collection", "ProjectId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlatformChecks_CheckedAt",
                table: "PlatformChecks",
                column: "CheckedAt");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformChecks_ProfileId_CheckedAt",
                table: "PlatformChecks",
                columns: new[] { "ProfileId", "CheckedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformMinutes_Minute",
                table: "PlatformMinutes",
                column: "Minute");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformMinutes_ProfileId_Minute_Area",
                table: "PlatformMinutes",
                columns: new[] { "ProfileId", "Minute", "Area" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PendingProjects");

            migrationBuilder.DropTable(
                name: "PlatformChecks");

            migrationBuilder.DropTable(
                name: "PlatformMinutes");
        }
    }
}

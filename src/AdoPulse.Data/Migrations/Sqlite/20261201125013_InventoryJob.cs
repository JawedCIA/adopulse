using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class InventoryJob : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InventoryProjects",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    ProjectId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    BuildPipelines = table.Column<int>(type: "INTEGER", nullable: true),
                    ReleasePipelines = table.Column<int>(type: "INTEGER", nullable: true),
                    Repositories = table.Column<int>(type: "INTEGER", nullable: true),
                    HadRun = table.Column<bool>(type: "INTEGER", nullable: false),
                    HadWorkItemChange = table.Column<bool>(type: "INTEGER", nullable: false),
                    RecentCommits = table.Column<int>(type: "INTEGER", nullable: false),
                    CommitsCap = table.Column<int>(type: "INTEGER", nullable: false),
                    TestCaseType = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    ScannedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryProjects", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InventoryScans",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    PassStartedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    LastProject = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    CompletedAt = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryScans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InventorySettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    ActiveCommitThreshold = table.Column<int>(type: "INTEGER", nullable: false),
                    Version = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventorySettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryProjects_ProfileId_Collection_ProjectId",
                table: "InventoryProjects",
                columns: new[] { "ProfileId", "Collection", "ProjectId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InventoryScans_ProfileId_Collection",
                table: "InventoryScans",
                columns: new[] { "ProfileId", "Collection" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InventoryProjects");

            migrationBuilder.DropTable(
                name: "InventoryScans");

            migrationBuilder.DropTable(
                name: "InventorySettings");
        }
    }
}

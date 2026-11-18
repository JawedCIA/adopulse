using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class RunningAndCompletedBuilds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BuildsCaptures",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    CapturedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    Running = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BuildsCaptures", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CompletedBuilds",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    ProjectName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    BuildId = table.Column<int>(type: "INTEGER", nullable: false),
                    DefinitionId = table.Column<int>(type: "INTEGER", nullable: false),
                    DefinitionName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    BuildNumber = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    QueueTime = table.Column<long>(type: "INTEGER", nullable: true),
                    StartTime = table.Column<long>(type: "INTEGER", nullable: true),
                    FinishTime = table.Column<long>(type: "INTEGER", nullable: false),
                    Result = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompletedBuilds", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RunningBuilds",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    ProjectName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    BuildId = table.Column<int>(type: "INTEGER", nullable: false),
                    DefinitionId = table.Column<int>(type: "INTEGER", nullable: false),
                    DefinitionName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    BuildNumber = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    StartTime = table.Column<long>(type: "INTEGER", nullable: true),
                    CapturedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    Stages = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RunningBuilds", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BuildsCaptures_CapturedAt",
                table: "BuildsCaptures",
                column: "CapturedAt");

            migrationBuilder.CreateIndex(
                name: "IX_BuildsCaptures_ProfileId_Collection_CapturedAt",
                table: "BuildsCaptures",
                columns: new[] { "ProfileId", "Collection", "CapturedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CompletedBuilds_FinishTime",
                table: "CompletedBuilds",
                column: "FinishTime");

            migrationBuilder.CreateIndex(
                name: "IX_CompletedBuilds_ProfileId_Collection_BuildId",
                table: "CompletedBuilds",
                columns: new[] { "ProfileId", "Collection", "BuildId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompletedBuilds_ProfileId_Collection_DefinitionId_FinishTime",
                table: "CompletedBuilds",
                columns: new[] { "ProfileId", "Collection", "DefinitionId", "FinishTime" });

            migrationBuilder.CreateIndex(
                name: "IX_CompletedBuilds_ProfileId_Collection_ProjectName_FinishTime",
                table: "CompletedBuilds",
                columns: new[] { "ProfileId", "Collection", "ProjectName", "FinishTime" });

            migrationBuilder.CreateIndex(
                name: "IX_RunningBuilds_CapturedAt",
                table: "RunningBuilds",
                column: "CapturedAt");

            migrationBuilder.CreateIndex(
                name: "IX_RunningBuilds_ProfileId_Collection_CapturedAt",
                table: "RunningBuilds",
                columns: new[] { "ProfileId", "Collection", "CapturedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BuildsCaptures");

            migrationBuilder.DropTable(
                name: "CompletedBuilds");

            migrationBuilder.DropTable(
                name: "RunningBuilds");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class TestRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FlakyTests",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    WindowDays = table.Column<int>(type: "INTEGER", nullable: false),
                    PipelineName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    TestName = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    ContainerName = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    Passed = table.Column<int>(type: "INTEGER", nullable: false),
                    Failed = table.Column<int>(type: "INTEGER", nullable: false),
                    FlakyMarked = table.Column<int>(type: "INTEGER", nullable: false),
                    ComputedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FlakyTests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TestRunRecords",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    RunId = table.Column<int>(type: "INTEGER", nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    DefinitionId = table.Column<int>(type: "INTEGER", nullable: false),
                    PipelineName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    BuildId = table.Column<int>(type: "INTEGER", nullable: false),
                    State = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Total = table.Column<int>(type: "INTEGER", nullable: false),
                    Passed = table.Column<int>(type: "INTEGER", nullable: false),
                    Failed = table.Column<int>(type: "INTEGER", nullable: false),
                    NotApplicable = table.Column<int>(type: "INTEGER", nullable: false),
                    Incomplete = table.Column<int>(type: "INTEGER", nullable: false),
                    CompletedDate = table.Column<long>(type: "INTEGER", nullable: false),
                    DurationSeconds = table.Column<double>(type: "REAL", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TestRunRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TestsScans",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    UpdatedSince = table.Column<long>(type: "INTEGER", nullable: false),
                    FlakyRefreshedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    ReadThroughAt = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TestsScans", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FlakyTests_ProfileId_Collection_Project_WindowDays",
                table: "FlakyTests",
                columns: new[] { "ProfileId", "Collection", "Project", "WindowDays" });

            migrationBuilder.CreateIndex(
                name: "IX_TestRunRecords_CompletedDate",
                table: "TestRunRecords",
                column: "CompletedDate");

            migrationBuilder.CreateIndex(
                name: "IX_TestRunRecords_ProfileId_Collection_CompletedDate",
                table: "TestRunRecords",
                columns: new[] { "ProfileId", "Collection", "CompletedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_TestRunRecords_ProfileId_Collection_RunId",
                table: "TestRunRecords",
                columns: new[] { "ProfileId", "Collection", "RunId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TestsScans_ProfileId_Collection_Project",
                table: "TestsScans",
                columns: new[] { "ProfileId", "Collection", "Project" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FlakyTests");

            migrationBuilder.DropTable(
                name: "TestRunRecords");

            migrationBuilder.DropTable(
                name: "TestsScans");
        }
    }
}

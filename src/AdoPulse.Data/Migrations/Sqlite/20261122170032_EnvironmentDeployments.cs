using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class EnvironmentDeployments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EnvironmentDeployments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    EnvironmentId = table.Column<int>(type: "INTEGER", nullable: false),
                    Environment = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    RecordId = table.Column<long>(type: "INTEGER", nullable: false),
                    PipelineId = table.Column<int>(type: "INTEGER", nullable: true),
                    Pipeline = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    StageName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    Result = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    QueueTime = table.Column<long>(type: "INTEGER", nullable: true),
                    StartTime = table.Column<long>(type: "INTEGER", nullable: true),
                    FinishTime = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnvironmentDeployments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EnvironmentScans",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    EnvironmentId = table.Column<int>(type: "INTEGER", nullable: false),
                    Environment = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Rank = table.Column<int>(type: "INTEGER", nullable: true),
                    ReleasePipelineId = table.Column<int>(type: "INTEGER", nullable: true),
                    ReleasePipeline = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    BacklogOpen = table.Column<bool>(type: "INTEGER", nullable: false),
                    ReadAt = table.Column<long>(type: "INTEGER", nullable: true),
                    SeenAt = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnvironmentScans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ReleaseScans",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    ReadFrom = table.Column<long>(type: "INTEGER", nullable: false),
                    ReadAt = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReleaseScans", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EnvironmentDeployments_FinishTime",
                table: "EnvironmentDeployments",
                column: "FinishTime");

            migrationBuilder.CreateIndex(
                name: "IX_EnvironmentDeployments_ProfileId_Collection_Kind_EnvironmentId_RecordId",
                table: "EnvironmentDeployments",
                columns: new[] { "ProfileId", "Collection", "Kind", "EnvironmentId", "RecordId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EnvironmentDeployments_ProfileId_FinishTime",
                table: "EnvironmentDeployments",
                columns: new[] { "ProfileId", "FinishTime" });

            migrationBuilder.CreateIndex(
                name: "IX_EnvironmentScans_ProfileId_Collection_Kind_EnvironmentId",
                table: "EnvironmentScans",
                columns: new[] { "ProfileId", "Collection", "Kind", "EnvironmentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseScans_ProfileId_Collection_Project",
                table: "ReleaseScans",
                columns: new[] { "ProfileId", "Collection", "Project" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EnvironmentDeployments");

            migrationBuilder.DropTable(
                name: "EnvironmentScans");

            migrationBuilder.DropTable(
                name: "ReleaseScans");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class ActiveDeployments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ActiveDeployments",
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
                    ReleaseName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    State = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    OperationStatus = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    QueueTime = table.Column<long>(type: "INTEGER", nullable: true),
                    StartTime = table.Column<long>(type: "INTEGER", nullable: true),
                    CapturedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActiveDeployments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ActiveDeploymentScans",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    TriedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    ReadAt = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActiveDeploymentScans", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ActiveDeployments_CapturedAt",
                table: "ActiveDeployments",
                column: "CapturedAt");

            migrationBuilder.CreateIndex(
                name: "IX_ActiveDeployments_ProfileId_Collection_Project",
                table: "ActiveDeployments",
                columns: new[] { "ProfileId", "Collection", "Project" });

            migrationBuilder.CreateIndex(
                name: "IX_ActiveDeploymentScans_ProfileId_Collection_Project",
                table: "ActiveDeploymentScans",
                columns: new[] { "ProfileId", "Collection", "Project" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ActiveDeploymentScans_TriedAt",
                table: "ActiveDeploymentScans",
                column: "TriedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ActiveDeployments");

            migrationBuilder.DropTable(
                name: "ActiveDeploymentScans");
        }
    }
}

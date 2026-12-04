using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class TaskUsage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TaskUsageReads",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    DefinitionId = table.Column<int>(type: "INTEGER", nullable: false),
                    BuildId = table.Column<int>(type: "INTEGER", nullable: false),
                    FinishTime = table.Column<long>(type: "INTEGER", nullable: false),
                    ReadAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaskUsageReads", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TaskUsages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    DefinitionId = table.Column<int>(type: "INTEGER", nullable: false),
                    DefinitionName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    TaskId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaskName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    TaskVersion = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    BuildId = table.Column<int>(type: "INTEGER", nullable: false),
                    BuildNumber = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    FinishTime = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaskUsages", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TaskUsageReads_FinishTime",
                table: "TaskUsageReads",
                column: "FinishTime");

            migrationBuilder.CreateIndex(
                name: "IX_TaskUsageReads_ProfileId_Collection_Project_DefinitionId",
                table: "TaskUsageReads",
                columns: new[] { "ProfileId", "Collection", "Project", "DefinitionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TaskUsages_FinishTime",
                table: "TaskUsages",
                column: "FinishTime");

            migrationBuilder.CreateIndex(
                name: "IX_TaskUsages_ProfileId_Collection_Project_DefinitionId_TaskId_TaskVersion",
                table: "TaskUsages",
                columns: new[] { "ProfileId", "Collection", "Project", "DefinitionId", "TaskId", "TaskVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TaskUsages_ProfileId_TaskId",
                table: "TaskUsages",
                columns: new[] { "ProfileId", "TaskId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TaskUsageReads");

            migrationBuilder.DropTable(
                name: "TaskUsages");
        }
    }
}

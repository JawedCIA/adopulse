using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class WorkItemCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WorkItemCounts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Type = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    State = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Count = table.Column<int>(type: "INTEGER", nullable: false),
                    ComputedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkItemCounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkItemRecords",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    ItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Type = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    State = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    ChangedDate = table.Column<long>(type: "INTEGER", nullable: false),
                    SeenInPass = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkItemRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkItemScans",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    PassId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PassStartedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    PassPosition = table.Column<int>(type: "INTEGER", nullable: false),
                    PassScanned = table.Column<int>(type: "INTEGER", nullable: false),
                    FirstPassCompleted = table.Column<bool>(type: "INTEGER", nullable: false),
                    LastPassCompletedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    ChangedSince = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkItemScans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkItemStateCategories",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Type = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    State = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkItemStateCategories", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkItemCounts_ProfileId_Collection_Project",
                table: "WorkItemCounts",
                columns: new[] { "ProfileId", "Collection", "Project" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkItemRecords_ProfileId_Collection_ItemId",
                table: "WorkItemRecords",
                columns: new[] { "ProfileId", "Collection", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkItemRecords_ProfileId_Collection_Project_SeenInPass",
                table: "WorkItemRecords",
                columns: new[] { "ProfileId", "Collection", "Project", "SeenInPass" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkItemScans_ProfileId_Collection_Project",
                table: "WorkItemScans",
                columns: new[] { "ProfileId", "Collection", "Project" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkItemStateCategories_ProfileId_Collection_Project_Type_State",
                table: "WorkItemStateCategories",
                columns: new[] { "ProfileId", "Collection", "Project", "Type", "State" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WorkItemCounts");

            migrationBuilder.DropTable(
                name: "WorkItemRecords");

            migrationBuilder.DropTable(
                name: "WorkItemScans");

            migrationBuilder.DropTable(
                name: "WorkItemStateCategories");
        }
    }
}

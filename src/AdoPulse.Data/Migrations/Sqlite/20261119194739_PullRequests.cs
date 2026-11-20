using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class PullRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PullRequestRecords",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    PullRequestId = table.Column<int>(type: "INTEGER", nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Repository = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    TargetBranch = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    IsDraft = table.Column<bool>(type: "INTEGER", nullable: false),
                    MergeStatus = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    CreatedDate = table.Column<long>(type: "INTEGER", nullable: false),
                    ClosedDate = table.Column<long>(type: "INTEGER", nullable: true),
                    Approvals = table.Column<int>(type: "INTEGER", nullable: false),
                    Rejections = table.Column<int>(type: "INTEGER", nullable: false),
                    WaitingForAuthor = table.Column<int>(type: "INTEGER", nullable: false),
                    RequiredWithoutVote = table.Column<int>(type: "INTEGER", nullable: false),
                    SeenAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PullRequestRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PullRequestScans",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Project = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    ClosedReadThrough = table.Column<long>(type: "INTEGER", nullable: false),
                    CompletedBacklogSkip = table.Column<int>(type: "INTEGER", nullable: true),
                    AbandonedBacklogSkip = table.Column<int>(type: "INTEGER", nullable: true),
                    ReadAt = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PullRequestScans", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PullRequestRecords_ClosedDate",
                table: "PullRequestRecords",
                column: "ClosedDate");

            migrationBuilder.CreateIndex(
                name: "IX_PullRequestRecords_ProfileId_Collection_PullRequestId",
                table: "PullRequestRecords",
                columns: new[] { "ProfileId", "Collection", "PullRequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PullRequestRecords_ProfileId_Collection_Status",
                table: "PullRequestRecords",
                columns: new[] { "ProfileId", "Collection", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PullRequestScans_ProfileId_Collection_Project",
                table: "PullRequestScans",
                columns: new[] { "ProfileId", "Collection", "Project" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PullRequestRecords");

            migrationBuilder.DropTable(
                name: "PullRequestScans");
        }
    }
}

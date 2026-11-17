using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class QueueAndWaits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JobWaits",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    PoolId = table.Column<int>(type: "INTEGER", nullable: false),
                    RequestId = table.Column<long>(type: "INTEGER", nullable: false),
                    QueuedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    AssignedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    WaitSeconds = table.Column<double>(type: "REAL", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobWaits", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "QueueSnapshots",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Collection = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    PoolId = table.Column<int>(type: "INTEGER", nullable: false),
                    PoolName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Queued = table.Column<int>(type: "INTEGER", nullable: false),
                    Running = table.Column<int>(type: "INTEGER", nullable: false),
                    OldestQueuedAt = table.Column<long>(type: "INTEGER", nullable: true),
                    CapturedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QueueSnapshots", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_JobWaits_AssignedAt",
                table: "JobWaits",
                column: "AssignedAt");

            migrationBuilder.CreateIndex(
                name: "IX_JobWaits_ProfileId_Collection_AssignedAt",
                table: "JobWaits",
                columns: new[] { "ProfileId", "Collection", "AssignedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_JobWaits_ProfileId_Collection_PoolId_RequestId",
                table: "JobWaits",
                columns: new[] { "ProfileId", "Collection", "PoolId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QueueSnapshots_CapturedAt",
                table: "QueueSnapshots",
                column: "CapturedAt");

            migrationBuilder.CreateIndex(
                name: "IX_QueueSnapshots_ProfileId_Collection_CapturedAt",
                table: "QueueSnapshots",
                columns: new[] { "ProfileId", "Collection", "CapturedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JobWaits");

            migrationBuilder.DropTable(
                name: "QueueSnapshots");
        }
    }
}

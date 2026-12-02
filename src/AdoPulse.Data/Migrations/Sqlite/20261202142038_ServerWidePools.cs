using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class ServerWidePools : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // F-081: pools belong to the server, so the same pool was stored once per collection. Hand-written
            // data steps (before the generated schema changes): keep each pool's fullest series, one wait per
            // job request, and one open pool alert per pool, keyed by the pool alone.
            migrationBuilder.Sql(ServerWidePoolsData.KeepFullestAgentSeries);
            migrationBuilder.Sql(ServerWidePoolsData.KeepFullestQueueSeries);
            migrationBuilder.Sql(ServerWidePoolsData.KeepOneWaitPerRequest);
            migrationBuilder.Sql(ServerWidePoolsData.ResolveDuplicatePoolAlerts);
            migrationBuilder.Sql(ServerWidePoolsData.RekeyPoolAlerts);

            migrationBuilder.DropIndex(
                name: "IX_QueueSnapshots_ProfileId_Collection_CapturedAt",
                table: "QueueSnapshots");

            migrationBuilder.DropIndex(
                name: "IX_JobWaits_ProfileId_Collection_AssignedAt",
                table: "JobWaits");

            migrationBuilder.DropIndex(
                name: "IX_JobWaits_ProfileId_Collection_PoolId_RequestId",
                table: "JobWaits");

            migrationBuilder.DropIndex(
                name: "IX_AgentSnapshots_ProfileId_Collection_PoolId_CapturedAt",
                table: "AgentSnapshots");

            migrationBuilder.DropColumn(
                name: "Collection",
                table: "QueueSnapshots");

            migrationBuilder.DropColumn(
                name: "Collection",
                table: "JobWaits");

            migrationBuilder.DropColumn(
                name: "Collection",
                table: "AgentSnapshots");

            migrationBuilder.CreateIndex(
                name: "IX_QueueSnapshots_ProfileId_CapturedAt",
                table: "QueueSnapshots",
                columns: new[] { "ProfileId", "CapturedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_JobWaits_ProfileId_AssignedAt",
                table: "JobWaits",
                columns: new[] { "ProfileId", "AssignedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_JobWaits_ProfileId_PoolId_RequestId",
                table: "JobWaits",
                columns: new[] { "ProfileId", "PoolId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgentSnapshots_ProfileId_CapturedAt",
                table: "AgentSnapshots",
                columns: new[] { "ProfileId", "CapturedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentSnapshots_ProfileId_PoolId_CapturedAt",
                table: "AgentSnapshots",
                columns: new[] { "ProfileId", "PoolId", "CapturedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_QueueSnapshots_ProfileId_CapturedAt",
                table: "QueueSnapshots");

            migrationBuilder.DropIndex(
                name: "IX_JobWaits_ProfileId_AssignedAt",
                table: "JobWaits");

            migrationBuilder.DropIndex(
                name: "IX_JobWaits_ProfileId_PoolId_RequestId",
                table: "JobWaits");

            migrationBuilder.DropIndex(
                name: "IX_AgentSnapshots_ProfileId_CapturedAt",
                table: "AgentSnapshots");

            migrationBuilder.DropIndex(
                name: "IX_AgentSnapshots_ProfileId_PoolId_CapturedAt",
                table: "AgentSnapshots");

            migrationBuilder.AddColumn<string>(
                name: "Collection",
                table: "QueueSnapshots",
                type: "TEXT",
                maxLength: 256,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Collection",
                table: "JobWaits",
                type: "TEXT",
                maxLength: 256,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Collection",
                table: "AgentSnapshots",
                type: "TEXT",
                maxLength: 256,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_QueueSnapshots_ProfileId_Collection_CapturedAt",
                table: "QueueSnapshots",
                columns: new[] { "ProfileId", "Collection", "CapturedAt" });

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
                name: "IX_AgentSnapshots_ProfileId_Collection_PoolId_CapturedAt",
                table: "AgentSnapshots",
                columns: new[] { "ProfileId", "Collection", "PoolId", "CapturedAt" });
        }
    }
}

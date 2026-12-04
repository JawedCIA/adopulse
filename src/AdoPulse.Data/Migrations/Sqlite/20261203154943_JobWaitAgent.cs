using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class JobWaitAgent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AgentId",
                table: "JobWaits",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AgentName",
                table: "JobWaits",
                type: "TEXT",
                maxLength: 256,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobWaits_ProfileId_PoolId_AssignedAt",
                table: "JobWaits",
                columns: new[] { "ProfileId", "PoolId", "AssignedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_JobWaits_ProfileId_PoolId_AssignedAt",
                table: "JobWaits");

            migrationBuilder.DropColumn(
                name: "AgentId",
                table: "JobWaits");

            migrationBuilder.DropColumn(
                name: "AgentName",
                table: "JobWaits");
        }
    }
}

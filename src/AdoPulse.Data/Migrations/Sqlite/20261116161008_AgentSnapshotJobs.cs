using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class AgentSnapshotJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CurrentJobName",
                table: "AgentSnapshots",
                type: "TEXT",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "CurrentJobStartedAt",
                table: "AgentSnapshots",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CurrentRunName",
                table: "AgentSnapshots",
                type: "TEXT",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "LastJobFinishedAt",
                table: "AgentSnapshots",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastJobResult",
                table: "AgentSnapshots",
                type: "TEXT",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "StatusChangedAt",
                table: "AgentSnapshots",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CurrentJobName",
                table: "AgentSnapshots");

            migrationBuilder.DropColumn(
                name: "CurrentJobStartedAt",
                table: "AgentSnapshots");

            migrationBuilder.DropColumn(
                name: "CurrentRunName",
                table: "AgentSnapshots");

            migrationBuilder.DropColumn(
                name: "LastJobFinishedAt",
                table: "AgentSnapshots");

            migrationBuilder.DropColumn(
                name: "LastJobResult",
                table: "AgentSnapshots");

            migrationBuilder.DropColumn(
                name: "StatusChangedAt",
                table: "AgentSnapshots");
        }
    }
}

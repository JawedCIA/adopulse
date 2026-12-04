using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class AgentHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AgentHours",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PoolId = table.Column<int>(type: "INTEGER", nullable: false),
                    PoolName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    AgentId = table.Column<int>(type: "INTEGER", nullable: false),
                    AgentName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Hour = table.Column<long>(type: "INTEGER", nullable: false),
                    Captures = table.Column<int>(type: "INTEGER", nullable: false),
                    Busy = table.Column<int>(type: "INTEGER", nullable: false),
                    Idle = table.Column<int>(type: "INTEGER", nullable: false),
                    Offline = table.Column<int>(type: "INTEGER", nullable: false),
                    Disabled = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentHours", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AgentHours_Hour",
                table: "AgentHours",
                column: "Hour");

            migrationBuilder.CreateIndex(
                name: "IX_AgentHours_ProfileId_Hour",
                table: "AgentHours",
                columns: new[] { "ProfileId", "Hour" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentHours_ProfileId_PoolId_AgentId_Hour",
                table: "AgentHours",
                columns: new[] { "ProfileId", "PoolId", "AgentId", "Hour" },
                unique: true);

            // F-084: sum the snapshots already stored, so the 24-hour and 7-day views keep the history from before the upgrade.
            migrationBuilder.Sql(AgentHoursData.FillFromSnapshots);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AgentHours");
        }
    }
}

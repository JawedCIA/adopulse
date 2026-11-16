using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class ConnectionAuthAndProbe : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProbeAreas",
                table: "ConnectionProfiles",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProbeSummary",
                table: "ConnectionProfiles",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ProbedAt",
                table: "ConnectionProfiles",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Username",
                table: "ConnectionProfiles",
                type: "TEXT",
                maxLength: 256,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ProbeAreas",
                table: "ConnectionProfiles");

            migrationBuilder.DropColumn(
                name: "ProbeSummary",
                table: "ConnectionProfiles");

            migrationBuilder.DropColumn(
                name: "ProbedAt",
                table: "ConnectionProfiles");

            migrationBuilder.DropColumn(
                name: "Username",
                table: "ConnectionProfiles");
        }
    }
}

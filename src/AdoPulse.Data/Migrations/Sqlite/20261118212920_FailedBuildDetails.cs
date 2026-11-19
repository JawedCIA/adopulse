using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class FailedBuildDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FailedJob",
                table: "CompletedBuilds",
                type: "TEXT",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FailedStage",
                table: "CompletedBuilds",
                type: "TEXT",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FailedTask",
                table: "CompletedBuilds",
                type: "TEXT",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FailureDetails",
                table: "CompletedBuilds",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FailureMessage",
                table: "CompletedBuilds",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompletedBuilds_ProfileId_Collection_FinishTime_ProjectName_DefinitionId_Result_DefinitionName",
                table: "CompletedBuilds",
                columns: new[] { "ProfileId", "Collection", "FinishTime", "ProjectName", "DefinitionId", "Result", "DefinitionName" });

            migrationBuilder.CreateIndex(
                name: "IX_CompletedBuilds_ProfileId_Collection_Result_FinishTime",
                table: "CompletedBuilds",
                columns: new[] { "ProfileId", "Collection", "Result", "FinishTime" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CompletedBuilds_ProfileId_Collection_FinishTime_ProjectName_DefinitionId_Result_DefinitionName",
                table: "CompletedBuilds");

            migrationBuilder.DropIndex(
                name: "IX_CompletedBuilds_ProfileId_Collection_Result_FinishTime",
                table: "CompletedBuilds");

            migrationBuilder.DropColumn(
                name: "FailedJob",
                table: "CompletedBuilds");

            migrationBuilder.DropColumn(
                name: "FailedStage",
                table: "CompletedBuilds");

            migrationBuilder.DropColumn(
                name: "FailedTask",
                table: "CompletedBuilds");

            migrationBuilder.DropColumn(
                name: "FailureDetails",
                table: "CompletedBuilds");

            migrationBuilder.DropColumn(
                name: "FailureMessage",
                table: "CompletedBuilds");
        }
    }
}

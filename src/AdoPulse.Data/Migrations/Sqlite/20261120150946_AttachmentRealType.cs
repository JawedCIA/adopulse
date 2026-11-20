using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdoPulse.Data.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class AttachmentRealType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "NameMismatch",
                table: "AttachmentRecords",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "RealType",
                table: "AttachmentRecords",
                type: "TEXT",
                maxLength: 32,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NameMismatch",
                table: "AttachmentRecords");

            migrationBuilder.DropColumn(
                name: "RealType",
                table: "AttachmentRecords");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class M3Lifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CreateIdempotencyKey",
                table: "Videos",
                type: "TEXT",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "CleanedAtUnixMs",
                table: "UploadAttempts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "CleanedAtUnixMs",
                table: "ProcessingAttempts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Videos_CreateIdempotencyKey",
                table: "Videos",
                column: "CreateIdempotencyKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Videos_CreateIdempotencyKey",
                table: "Videos");

            migrationBuilder.DropColumn(
                name: "CreateIdempotencyKey",
                table: "Videos");

            migrationBuilder.DropColumn(
                name: "CleanedAtUnixMs",
                table: "UploadAttempts");

            migrationBuilder.DropColumn(
                name: "CleanedAtUnixMs",
                table: "ProcessingAttempts");
        }
    }
}

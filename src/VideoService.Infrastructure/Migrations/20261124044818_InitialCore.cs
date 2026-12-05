using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VideoService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProcessingAttempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    JobId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AttemptNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    PipelineVersion = table.Column<string>(type: "TEXT", nullable: false),
                    SettingsSnapshotJson = table.Column<string>(type: "TEXT", nullable: false),
                    OutputPrefix = table.Column<string>(type: "TEXT", nullable: false),
                    MasterPlaylistKey = table.Column<string>(type: "TEXT", nullable: true),
                    StartedAtUnixMs = table.Column<long>(type: "INTEGER", nullable: false),
                    CompletedAtUnixMs = table.Column<long>(type: "INTEGER", nullable: true),
                    MetricsJson = table.Column<string>(type: "TEXT", nullable: true),
                    ErrorCode = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessingAttempts", x => x.Id);
                    table.CheckConstraint("CK_Attempt_Number", "AttemptNumber > 0");
                });

            migrationBuilder.CreateTable(
                name: "VideoRenditions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AttemptId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Width = table.Column<int>(type: "INTEGER", nullable: false),
                    Height = table.Column<int>(type: "INTEGER", nullable: false),
                    VideoBitrateTarget = table.Column<int>(type: "INTEGER", nullable: false),
                    AudioPresent = table.Column<bool>(type: "INTEGER", nullable: false),
                    PlaylistKey = table.Column<string>(type: "TEXT", nullable: false),
                    OutputBytes = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VideoRenditions", x => x.Id);
                    table.CheckConstraint("CK_Rendition_Dimensions", "Width > 0 AND Height > 0 AND Width % 2 = 0 AND Height % 2 = 0 AND OutputBytes >= 0 AND VideoBitrateTarget > 0");
                    table.ForeignKey(
                        name: "FK_VideoRenditions_ProcessingAttempts_AttemptId",
                        column: x => x.AttemptId,
                        principalTable: "ProcessingAttempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Videos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    State = table.Column<string>(type: "TEXT", nullable: false),
                    Stage = table.Column<string>(type: "TEXT", nullable: true),
                    SourceStorageKey = table.Column<string>(type: "TEXT", nullable: true),
                    SourceByteCount = table.Column<long>(type: "INTEGER", nullable: true),
                    SourceSha256 = table.Column<string>(type: "TEXT", nullable: true),
                    SourceInfoJson = table.Column<string>(type: "TEXT", nullable: true),
                    PublishedAttemptId = table.Column<Guid>(type: "TEXT", nullable: true),
                    CreatedAtUnixMs = table.Column<long>(type: "INTEGER", nullable: false),
                    UpdatedAtUnixMs = table.Column<long>(type: "INTEGER", nullable: false),
                    Revision = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Videos", x => x.Id);
                    table.CheckConstraint("CK_Video_Bytes", "SourceByteCount IS NULL OR SourceByteCount >= 0");
                    table.CheckConstraint("CK_Video_ReadyPointer", "State <> 'Ready' OR PublishedAttemptId IS NOT NULL");
                    table.CheckConstraint("CK_Video_State", "State IN ('Created','Uploading','Queued','Processing','Ready','Failed','Deleting','Deleted')");
                    table.ForeignKey(
                        name: "FK_Videos_ProcessingAttempts_PublishedAttemptId",
                        column: x => x.PublishedAttemptId,
                        principalTable: "ProcessingAttempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProcessingJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    VideoId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    AvailableAtUnixMs = table.Column<long>(type: "INTEGER", nullable: false),
                    AttemptCount = table.Column<int>(type: "INTEGER", nullable: false),
                    MaxAttempts = table.Column<int>(type: "INTEGER", nullable: false),
                    LeaseToken = table.Column<Guid>(type: "TEXT", nullable: true),
                    LeaseExpiresAtUnixMs = table.Column<long>(type: "INTEGER", nullable: true),
                    ErrorCode = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessingJobs", x => x.Id);
                    table.CheckConstraint("CK_Job_Attempts", "AttemptCount >= 0 AND MaxAttempts > 0 AND AttemptCount <= MaxAttempts");
                    table.CheckConstraint("CK_Job_Kind", "Kind IN ('Transcode','Cleanup')");
                    table.CheckConstraint("CK_Job_Lease", "Status <> 'Running' OR (LeaseToken IS NOT NULL AND LeaseExpiresAtUnixMs IS NOT NULL)");
                    table.CheckConstraint("CK_Job_Status", "Status IN ('Pending','Running','Succeeded','Failed')");
                    table.ForeignKey(
                        name: "FK_ProcessingJobs_Videos_VideoId",
                        column: x => x.VideoId,
                        principalTable: "Videos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UploadAttempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    VideoId = table.Column<Guid>(type: "TEXT", nullable: false),
                    State = table.Column<string>(type: "TEXT", nullable: false),
                    TemporaryKey = table.Column<string>(type: "TEXT", nullable: false),
                    FinalSourceKey = table.Column<string>(type: "TEXT", nullable: false),
                    StartedAtUnixMs = table.Column<long>(type: "INTEGER", nullable: false),
                    LeaseExpiresAtUnixMs = table.Column<long>(type: "INTEGER", nullable: false),
                    BytesReceived = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UploadAttempts", x => x.Id);
                    table.CheckConstraint("CK_Upload_Bytes", "BytesReceived >= 0");
                    table.CheckConstraint("CK_Upload_State", "State IN ('Receiving','Finalized','Abandoned')");
                    table.ForeignKey(
                        name: "FK_UploadAttempts_Videos_VideoId",
                        column: x => x.VideoId,
                        principalTable: "Videos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProcessingAttempts_JobId_AttemptNumber",
                table: "ProcessingAttempts",
                columns: new[] { "JobId", "AttemptNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProcessingAttempts_OutputPrefix",
                table: "ProcessingAttempts",
                column: "OutputPrefix",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProcessingJobs_Status_AvailableAtUnixMs",
                table: "ProcessingJobs",
                columns: new[] { "Status", "AvailableAtUnixMs" });

            migrationBuilder.CreateIndex(
                name: "IX_ProcessingJobs_VideoId_Kind",
                table: "ProcessingJobs",
                columns: new[] { "VideoId", "Kind" },
                unique: true,
                filter: "Status IN ('Pending','Running')");

            migrationBuilder.CreateIndex(
                name: "IX_UploadAttempts_VideoId",
                table: "UploadAttempts",
                column: "VideoId",
                unique: true,
                filter: "State = 'Receiving'");

            migrationBuilder.CreateIndex(
                name: "IX_VideoRenditions_AttemptId_Width_Height",
                table: "VideoRenditions",
                columns: new[] { "AttemptId", "Width", "Height" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Videos_CreatedAtUnixMs_Id",
                table: "Videos",
                columns: new[] { "CreatedAtUnixMs", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Videos_PublishedAttemptId",
                table: "Videos",
                column: "PublishedAttemptId");

            migrationBuilder.AddForeignKey(
                name: "FK_ProcessingAttempts_ProcessingJobs_JobId",
                table: "ProcessingAttempts",
                column: "JobId",
                principalTable: "ProcessingJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ProcessingAttempts_ProcessingJobs_JobId",
                table: "ProcessingAttempts");

            migrationBuilder.DropTable(
                name: "UploadAttempts");

            migrationBuilder.DropTable(
                name: "VideoRenditions");

            migrationBuilder.DropTable(
                name: "ProcessingJobs");

            migrationBuilder.DropTable(
                name: "Videos");

            migrationBuilder.DropTable(
                name: "ProcessingAttempts");
        }
    }
}
